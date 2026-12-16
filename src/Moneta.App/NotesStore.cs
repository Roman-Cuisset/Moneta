using System.IO;
using System.Text;

namespace Moneta.App;

/// <summary>
/// Local notebook independent of financial documents: plain UTF-8 text under the
/// user's local Moneta folder, written atomically. It is never sent to any service.
/// </summary>
public sealed class NotesStore
{
    public const int MaximumLength = 1_000_000;
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public NotesStore(string? filePath = null)
    {
        FilePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Moneta", "notes.txt");
    }

    public string FilePath { get; }

    public string Load()
    {
        if (!File.Exists(FilePath)) return string.Empty;
        using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = new StreamReader(stream, Utf8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[MaximumLength + 1];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = reader.Read(buffer, length, buffer.Length - length);
            if (read <= 0) break;
            length += read;
        }
        if (length > MaximumLength)
            throw new InvalidOperationException(L.Get("Notes.TooLong"));
        return new string(buffer, 0, length);
    }

    public void Save(string? text)
    {
        var value = text ?? string.Empty;
        if (value.Length > MaximumLength || value.Contains('\0'))
            throw new InvalidOperationException(L.Get("Notes.TooLong"));
        var fullPath = Path.GetFullPath(FilePath);
        var directory = Path.GetDirectoryName(fullPath) ?? throw new IOException(L.Get("Notes.Unavailable"));
        Directory.CreateDirectory(directory);
        string? temporary = null;
        try
        {
            temporary = Path.Combine(directory, $".notes-{Guid.NewGuid():N}.tmp");
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                var bytes = Utf8.GetBytes(value);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, fullPath, overwrite: true);
            temporary = null;
        }
        finally
        {
            if (temporary is not null)
            {
                try { File.Delete(temporary); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
