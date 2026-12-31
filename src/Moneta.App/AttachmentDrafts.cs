using System.IO;
using System.Security.Cryptography;
using Moneta.Core;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public enum StagedAttachmentKind { Add, Remove, Move, Rename }

/// <summary>
/// Pending attachment mutation held in memory until Save commits it atomically
/// alongside the financial transaction. Sealed inside ProtectedSession draft when locked.
/// </summary>
public sealed record StagedAttachmentEdit(
    Guid Id,
    StagedAttachmentKind Kind,
    Guid TransactionId,
    string? Name = null,
    Guid? DestinationTransactionId = null,
    byte[]? Content = null)
{
    public long ByteLength => Content?.LongLength ?? 0;

    public string Sha256 => Content is null ? string.Empty : Convert.ToHexString(SHA256.HashData(Content));

    public void ZeroContent()
    {
        if (Content is not null) CryptographicOperations.ZeroMemory(Content);
    }

    public AttachmentEdit ToStorageEdit() => Kind switch
    {
        StagedAttachmentKind.Add => new AttachmentEdit.Add(Id, TransactionId, Name!, Content!.LongLength, new MemoryStream(Content, writable: false)),
        StagedAttachmentKind.Remove => new AttachmentEdit.Remove(Id, TransactionId),
        StagedAttachmentKind.Move => new AttachmentEdit.Move(Id, TransactionId, DestinationTransactionId!.Value, Name),
        StagedAttachmentKind.Rename => new AttachmentEdit.Rename(Id, TransactionId, Name!),
        _ => throw new DocumentException(DocumentError.InvalidAttachment, L.Get("Security.Attachment"))
    };
}

public sealed record AttachmentViewItem(
    Guid Id,
    Guid TransactionId,
    string Name,
    long Length,
    string Sha256,
    bool IsStagedAdd,
    bool IsStagedRename,
    bool IsStagedRemove)
{
    public string Extension => Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();
    public string SizeLabel => AttachmentCapacity.FormatBytes(Length);
}

public sealed record AttachmentCapacitySnapshot(
    long CommittedFileBytes,
    long MaxFileBytes,
    int TotalCount,
    int MaxCount,
    long TotalAttachmentBytes,
    long MaxAttachmentBytes,
    long PendingDeltaBytes,
    bool IsProtected)
{
    public long EstimatedFileBytes => Math.Max(0, CommittedFileBytes + PendingDeltaBytes);
    public long RemainingAttachmentBytes => Math.Max(0, MaxAttachmentBytes - TotalAttachmentBytes);
    public long RemainingFileBytes => Math.Max(0, MaxFileBytes - EstimatedFileBytes);
    public bool NearLimit =>
        TotalCount >= MaxCount * 0.85 ||
        TotalAttachmentBytes >= MaxAttachmentBytes * 0.85 ||
        (IsProtected && EstimatedFileBytes >= MaxFileBytes * 0.85);
    public bool OverLimit =>
        TotalCount > MaxCount ||
        TotalAttachmentBytes > MaxAttachmentBytes ||
        (IsProtected && EstimatedFileBytes > MaxFileBytes);
}

public static class AttachmentCapacity
{
    public static AttachmentCapacitySnapshot Compute(StorageUsage usage, IReadOnlyCollection<StagedAttachmentEdit> pending,
        IReadOnlyDictionary<Guid, AttachmentInfo>? committed = null)
    {
        int deltaCount = 0;
        long deltaBytes = 0;
        foreach (var edit in pending)
        {
            switch (edit.Kind)
            {
                case StagedAttachmentKind.Add:
                    deltaCount++;
                    deltaBytes += edit.ByteLength;
                    break;
                case StagedAttachmentKind.Remove:
                    deltaCount--;
                    if (committed is not null && committed.TryGetValue(edit.Id, out var removed))
                        deltaBytes -= removed.Length;
                    break;
            }
        }
        return new AttachmentCapacitySnapshot(
            usage.FileBytes,
            usage.MaxFileBytes,
            Math.Max(0, usage.AttachmentCount + deltaCount),
            usage.MaxAttachmentCount,
            Math.Max(0, usage.AttachmentBytes + deltaBytes),
            usage.MaxAttachmentBytes,
            deltaBytes,
            usage.IsProtected);
    }

    public static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => string.Format(L.FormatCulture, "{0} B", bytes),
        < 1024 * 1024 => string.Format(L.FormatCulture, "{0:0.0} KiB", bytes / 1024d),
        _ => string.Format(L.FormatCulture, "{0:0.0} MiB", bytes / (1024d * 1024d))
    };

    public static string SafeFileName(string raw)
    {
        var name = Path.GetFileName(raw).Normalize();
        MonetaFile.ValidateAttachmentName(name);
        return name;
    }

    public static byte[] ReadBoundedFile(string path)
    {
        var full = Path.GetFullPath(path);
        var info = new FileInfo(full);
        if (!info.Exists) throw new FileNotFoundException(L.Get("Security.Attachment"), full);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new DocumentException(DocumentError.InvalidAttachment, L.Get("Security.Attachment"));
        if (info.Length is < 1 or > MonetaFile.MaxAttachmentBytes)
            throw new DocumentException(DocumentError.SizeLimit, L.Get("Security.Size"));
        using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
        var buffer = new byte[(int)info.Length];
        try
        {
            stream.ReadExactly(buffer);
            if (stream.ReadByte() != -1)
                throw new DocumentException(DocumentError.InvalidAttachment, L.Get("Security.Attachment"));
            return buffer;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(buffer);
            throw;
        }
    }
}

/// <summary>
/// Manages short-lived, private, random-named temporary files created solely upon explicit
/// user request to open an attachment in an external application. Cleans up owned files on
/// lock/exit and on next startup. Does not guarantee physical erasure on NTFS/SSD.
/// </summary>
public sealed class AttachmentTempManager : IDisposable
{
    private readonly object _sync = new();
    private readonly string _root;
    private readonly HashSet<string> _owned = new(StringComparer.OrdinalIgnoreCase);

    public AttachmentTempManager(string? root = null)
    {
        _root = root ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Moneta", "temp-attachments");
    }

    public string RootDirectory => _root;

    public string StageForExternalOpen(string safeName, Action<Stream> writeContent)
    {
        MonetaFile.ValidateAttachmentName(safeName);
        var ext = Path.GetExtension(safeName).ToLowerInvariant();
        if (ext is not (".pdf" or ".png" or ".jpg" or ".jpeg" or ".webp"))
            throw new DocumentException(DocumentError.InvalidAttachment, L.Get("Security.Attachment"));
        Directory.CreateDirectory(_root);
        var dirAttr = File.GetAttributes(_root);
        if ((dirAttr & FileAttributes.ReparsePoint) != 0)
            throw new DocumentException(DocumentError.AccessDenied, L.Get("Security.Attachment"));
        TrySetNotContentIndexed(_root);

        var filePath = Path.Combine(_root, $"{Guid.NewGuid():N}{ext}");
        try
        {
            using (var stream = new FileStream(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                writeContent(stream);
                stream.Flush(flushToDisk: true);
            }
            TrySetNotContentIndexed(filePath);
            TryWriteMarkOfTheWeb(filePath);
            lock (_sync) _owned.Add(filePath);
            return filePath;
        }
        catch
        {
            TryDelete(filePath);
            throw;
        }
    }

    public void CleanupOwned()
    {
        string[] paths;
        lock (_sync) paths = _owned.ToArray();
        List<string>? retained = null;
        foreach (var path in paths)
        {
            if (!TryDelete(path))
            {
                retained ??= [];
                retained.Add(path);
            }
        }
        lock (_sync)
        {
            foreach (var path in paths) _owned.Remove(path);
            if (retained is not null)
                foreach (var path in retained) _owned.Add(path);
        }
    }

    public void SweepStale()
    {
        try
        {
            if (!Directory.Exists(_root)) return;
            if ((File.GetAttributes(_root) & FileAttributes.ReparsePoint) != 0) return;
            foreach (var file in Directory.EnumerateFiles(_root))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (name.Length == 32 && Guid.TryParseExact(name, "N", out _))
                    _ = TryDelete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TrySetNotContentIndexed(string path)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.NotContentIndexed) == 0)
                File.SetAttributes(path, attrs | FileAttributes.NotContentIndexed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { }
    }

    private static void TryWriteMarkOfTheWeb(string path)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            if (!File.Exists(path)) return true;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return true;
            File.Delete(path);
            return !File.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public void Dispose() => CleanupOwned();
}
