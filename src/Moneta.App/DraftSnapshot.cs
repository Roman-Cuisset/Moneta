using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Moneta.Core;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public sealed record QuickEntryDraftState(
    string? DateText,
    string? Payee,
    string? Category,
    string? Subcategory,
    string? Method,
    string? Amount,
    string? Details,
    bool IsIncome,
    Guid? AccountId,
    QuickEntryDraftState[]? OtherAccounts = null);

public sealed record DraftSelectionState(
    Guid? SelectedAccountId,
    Guid? SelectedTransactionId,
    int PageOffset);

/// <summary>
/// Versioned, non-WPF representation of unvalidated modal form edits captured on lock
/// and restored (never auto-submitted) after unlock when document identity matches.
/// Must never contain authentication secrets or passwords.
/// </summary>
public sealed record ModalDraftState(
    string Kind,
    Guid? TargetId,
    Dictionary<string, string?> Fields,
    Guid[]? Ids = null)
{
    public const string TransactionKind = "transaction";
    public const string TransferKind = "transfer";
    public const string ReconciliationKind = "reconciliation";
    public const string BudgetKind = "budget";
    public const string ScheduleKind = "schedule";
    public const string RulesKind = "rules";
    public const string LoanKind = "loan";
    public const string InvestmentsKind = "investments";
    public const string NotesKind = "notes";
}

public sealed record SerializedAttachmentEdit(
    Guid Id,
    StagedAttachmentKind Kind,
    Guid TransactionId,
    string? Name = null,
    Guid? DestinationTransactionId = null,
    string? ContentBase64 = null,
    int? ContentByteLength = null)
{
    public static SerializedAttachmentEdit From(StagedAttachmentEdit edit) => new(
        edit.Id,
        edit.Kind,
        edit.TransactionId,
        edit.Name,
        edit.DestinationTransactionId,
        ContentBase64: null,
        ContentByteLength: edit.Content?.Length);

    public static SerializedAttachmentEdit FromLegacyV1(StagedAttachmentEdit edit) => new(
        edit.Id,
        edit.Kind,
        edit.TransactionId,
        edit.Name,
        edit.DestinationTransactionId,
        edit.Content is null ? null : Convert.ToBase64String(edit.Content));

    public StagedAttachmentEdit ToEdit() => new(
        Id,
        Kind,
        TransactionId,
        Name,
        DestinationTransactionId,
        ContentBase64 is null ? null : Convert.FromBase64String(ContentBase64));

    internal StagedAttachmentEdit ToEditWithContent(byte[]? content) => new(
        Id,
        Kind,
        TransactionId,
        Name,
        DestinationTransactionId,
        content);
}

/// <summary>
/// Versioned in-memory representation of unsaved WPF edits sealed by <see cref="ProtectedSession.StageDraft"/>
/// in RAM using AES-256-GCM. Never written to disk in clear text. Subject to the 64 MiB M42 ceiling.
///
/// Format v2 (<c>MONETADR</c>):
///   [0..7]   ASCII magic "MONETADR"
///   [8..11]  int32 LE version = 2
///   [12..15] int32 LE metadata UTF-8 JSON byte length (1..MaxDraftBytes)
///   [...]    UTF-8 JSON metadata (no Base64 attachment payloads; includes ContentByteLength descriptors)
///   [+4]     int32 LE raw blob count (0..MaxAttachments)
///   For each blob:
///     [16]   Guid attachment id (Guid.TryWriteBytes order)
///     [4]    int32 LE raw byte length (1..MaxAttachmentBytes)
///     [len]  raw attachment bytes (0% Base64 overhead)
///
/// Legacy format v1 (raw JSON with Base64 blobs) remains accepted by <see cref="Deserialize"/>.
/// </summary>
public sealed record DraftSnapshot(
    int Version,
    Guid DocumentId,
    FinancialDocument Document,
    TransactionChange[] PendingChanges,
    ReconciliationBatch PendingReconciliations,
    TransferChange[] PendingTransfers,
    SerializedAttachmentEdit[] PendingAttachments,
    QuickEntryDraftState? QuickEntry,
    DraftSelectionState Selection,
    string? HistoryJson = null,
    ModalDraftState[]? Modals = null)
{
    public const int LegacyJsonVersion = 1;
    public const int CurrentVersion = 2;
    public const int MaxDraftBytes = 64 * 1024 * 1024;
    private const int HeaderSize = 16;
    private static ReadOnlySpan<byte> Magic => "MONETADR"u8;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    /// <summary>
    /// Serializes a draft in compact binary v2 format (no Base64 inflation).
    /// Throws <see cref="DocumentError.SizeLimit"/> before allocating the full output buffer if the draft exceeds 64 MiB.
    /// </summary>
    public static byte[] Serialize(DraftSnapshot snapshot, IReadOnlyDictionary<Guid, byte[]>? rawAttachments = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var blobs = new List<(Guid Id, byte[] Data)>(snapshot.PendingAttachments.Length);
        var metadataEdits = new SerializedAttachmentEdit[snapshot.PendingAttachments.Length];
        long blobTableBytes = 4; // blob count int32

        for (int i = 0; i < snapshot.PendingAttachments.Length; i++)
        {
            var edit = snapshot.PendingAttachments[i];
            byte[]? content = null;
            if (rawAttachments is not null && rawAttachments.TryGetValue(edit.Id, out var provided))
            {
                content = provided;
            }
            else if (edit.ContentBase64 is not null)
            {
                content = Convert.FromBase64String(edit.ContentBase64);
            }

            if (content is not null)
            {
                if (content.Length is < 1 or > MonetaFile.MaxAttachmentBytes)
                    throw new DocumentException(DocumentError.SizeLimit, L.Get("Security.Size"));
                blobs.Add((edit.Id, content));
                blobTableBytes += 20L + content.Length;
                metadataEdits[i] = new SerializedAttachmentEdit(
                    edit.Id, edit.Kind, edit.TransactionId, edit.Name, edit.DestinationTransactionId,
                    ContentBase64: null, ContentByteLength: content.Length);
            }
            else
            {
                metadataEdits[i] = new SerializedAttachmentEdit(
                    edit.Id, edit.Kind, edit.TransactionId, edit.Name, edit.DestinationTransactionId,
                    ContentBase64: null, ContentByteLength: null);
            }
        }

        if (blobs.Count > MonetaFile.MaxAttachments)
            throw new DocumentException(DocumentError.SizeLimit, L.Get("Security.Size"));

        var metadata = snapshot with
        {
            Version = CurrentVersion,
            PendingAttachments = metadataEdits
        };

        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(metadata, JsonOptions);
        try
        {
            var totalLength = HeaderSize + (long)jsonBytes.Length + blobTableBytes;
            if (jsonBytes.Length is 0 or > MaxDraftBytes || totalLength > MaxDraftBytes)
                throw new DocumentException(DocumentError.SizeLimit, L.Get("Security.Size"));

            var output = new byte[(int)totalLength];
            try
            {
                Magic.CopyTo(output.AsSpan(0, 8));
                BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(8, 4), CurrentVersion);
                BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(12, 4), jsonBytes.Length);
                jsonBytes.CopyTo(output.AsSpan(HeaderSize, jsonBytes.Length));

                var pos = HeaderSize + jsonBytes.Length;
                BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(pos, 4), blobs.Count);
                pos += 4;
                foreach (var (id, data) in blobs)
                {
                    if (!id.TryWriteBytes(output.AsSpan(pos, 16)))
                        throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));
                    pos += 16;
                    BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(pos, 4), data.Length);
                    pos += 4;
                    data.CopyTo(output.AsSpan(pos, data.Length));
                    pos += data.Length;
                }
                return output;
            }
            catch
            {
                CryptographicOperations.ZeroMemory(output);
                throw;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(jsonBytes);
        }
    }

    /// <summary>
    /// Computes the exact binary v2 draft size without copying attachment payloads.
    /// Useful to reject oversized pending edits before admitting them to the workspace draft.
    /// </summary>
    public static long MeasureBinarySize(DraftSnapshot snapshot, IReadOnlyCollection<StagedAttachmentEdit> pendingAttachments)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(pendingAttachments);
        long blobTableBytes = 4;
        var metadataEdits = new List<SerializedAttachmentEdit>(pendingAttachments.Count);
        foreach (var edit in pendingAttachments)
        {
            var len = edit.Content?.Length;
            if (len is not null)
                blobTableBytes += 20L + len.Value;
            metadataEdits.Add(new SerializedAttachmentEdit(
                edit.Id, edit.Kind, edit.TransactionId, edit.Name, edit.DestinationTransactionId,
                ContentBase64: null, ContentByteLength: len));
        }
        var metadata = snapshot with { Version = CurrentVersion, PendingAttachments = metadataEdits.ToArray() };
        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(metadata, JsonOptions);
        try
        {
            return HeaderSize + (long)jsonBytes.Length + blobTableBytes;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(jsonBytes);
        }
    }

    public static DraftSnapshot Deserialize(ReadOnlySpan<byte> payload)
    {
        if (payload.Length is 0 or > MaxDraftBytes)
            throw new DocumentException(DocumentError.SizeLimit, L.Get("Security.Size"));

        if (payload.Length >= Magic.Length && payload[..Magic.Length].SequenceEqual(Magic))
        {
            if (payload.Length < HeaderSize)
                throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));
            return DeserializeBinaryV2(payload);
        }

        return DeserializeLegacyJsonV1(payload);
    }

    private static DraftSnapshot DeserializeBinaryV2(ReadOnlySpan<byte> payload)
    {
        var version = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(8, 4));
        if (version != CurrentVersion)
            throw new DocumentException(DocumentError.UnsupportedVersion, L.Get("Security.Authentication"));

        var jsonLen = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(12, 4));
        if (jsonLen <= 0 || HeaderSize + (long)jsonLen + 4 > payload.Length)
            throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));

        var jsonSpan = payload.Slice(HeaderSize, jsonLen);
        DraftSnapshot snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<DraftSnapshot>(jsonSpan, JsonOptions)
                ?? throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));
        }
        catch (JsonException)
        {
            throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));
        }
        if (snapshot.Version != CurrentVersion || snapshot.Document is null || snapshot.Document.Id != snapshot.DocumentId)
            throw new DocumentException(DocumentError.UnsupportedVersion, L.Get("Security.Authentication"));

        var pos = HeaderSize + jsonLen;
        var blobCount = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(pos, 4));
        pos += 4;
        if (blobCount < 0 || blobCount > MonetaFile.MaxAttachments)
            throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));

        var blobs = new Dictionary<Guid, byte[]>(blobCount);
        try
        {
            for (int i = 0; i < blobCount; i++)
            {
                if (pos + 20 > payload.Length)
                    throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));
                var id = new Guid(payload.Slice(pos, 16));
                pos += 16;
                var len = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(pos, 4));
                pos += 4;
                if (len is < 1 or > MonetaFile.MaxAttachmentBytes || pos + (long)len > payload.Length)
                    throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));
                if (blobs.ContainsKey(id))
                    throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));
                blobs[id] = payload.Slice(pos, len).ToArray();
                pos += len;
            }

            if (pos != payload.Length)
                throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));

            // Verify strict 1-to-1 correspondence between declared attachment descriptors and binary blobs.
            var expectedBlobIds = new HashSet<Guid>();
            var hydrated = new SerializedAttachmentEdit[snapshot.PendingAttachments.Length];
            for (int i = 0; i < snapshot.PendingAttachments.Length; i++)
            {
                var desc = snapshot.PendingAttachments[i];
                if (desc.ContentBase64 is not null)
                    throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));
                if (desc.ContentByteLength is { } expectedLen)
                {
                    if (!blobs.TryGetValue(desc.Id, out var raw) || raw.Length != expectedLen)
                        throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));
                    if (!expectedBlobIds.Add(desc.Id))
                        throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));
                    hydrated[i] = desc;
                }
                else
                {
                    hydrated[i] = desc;
                }
            }
            if (expectedBlobIds.Count != blobs.Count)
                throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));

            // Stash hydrated raw bytes in a dictionary via deserialize overload; for callers of Deserialize(span),
            // preserve legacy Compatibility through ExtractRawAttachments helper or Base64 fallback.
            return snapshot with
            {
                PendingAttachments = hydrated,
                _rawBlobs = blobs
            };
        }
        catch
        {
            foreach (var b in blobs.Values) CryptographicOperations.ZeroMemory(b);
            throw;
        }
    }

    private static DraftSnapshot DeserializeLegacyJsonV1(ReadOnlySpan<byte> utf8)
    {
        DraftSnapshot snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<DraftSnapshot>(utf8, JsonOptions)
                ?? throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));
        }
        catch (JsonException)
        {
            throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));
        }
        if (snapshot.Version != LegacyJsonVersion || snapshot.Document is null || snapshot.Document.Id != snapshot.DocumentId)
            throw new DocumentException(DocumentError.UnsupportedVersion, L.Get("Security.Authentication"));
        return snapshot;
    }

    [JsonIgnore]
    private Dictionary<Guid, byte[]>? _rawBlobs;

    public StagedAttachmentEdit MaterializeAttachmentEdit(SerializedAttachmentEdit edit)
    {
        if (_rawBlobs is not null && _rawBlobs.TryGetValue(edit.Id, out var raw))
        {
            _rawBlobs.Remove(edit.Id);
            return edit.ToEditWithContent(raw);
        }
        return edit.ToEdit();
    }

    public IReadOnlyDictionary<Guid, byte[]>? RawAttachmentBlobs => _rawBlobs;

    public void ZeroRawBlobs()
    {
        if (_rawBlobs is null) return;
        foreach (var buf in _rawBlobs.Values)
            CryptographicOperations.ZeroMemory(buf);
        _rawBlobs.Clear();
        _rawBlobs = null;
    }
}
