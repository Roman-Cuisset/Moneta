using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public enum MonetaFormat { Invalid, Sqlite, Protected, ProtectedBackup, FutureProtected }

internal sealed class ProtectionKey : IDisposable
{
    internal const int Iterations = 1_200_000;
    private readonly byte[] root = GC.AllocateArray<byte>(32, pinned: true);
    internal byte[] Salt { get; }
    private bool disposed;

    private ProtectionKey(byte[] salt) => Salt = salt;

    internal static void ValidatePassword(ReadOnlySpan<char> password)
    {
        if (password.Length is < 15 or > 512 || password.Trim().IsEmpty) throw InvalidPassword();
        int characters = 0;
        foreach (var _ in password.EnumerateRunes()) characters++;
        if (characters is < 15 or > 256) throw InvalidPassword();
    }

    internal static ProtectionKey Derive(ReadOnlySpan<char> password, byte[]? salt = null)
    {
        ValidatePassword(password);
        Span<byte> utf8 = stackalloc byte[1024];
        var key = new ProtectionKey(salt ?? RandomNumberGenerator.GetBytes(32));
        try
        {
            var count = new UTF8Encoding(false, true).GetBytes(password, utf8);
            Rfc2898DeriveBytes.Pbkdf2(utf8[..count], key.Salt, key.root, Iterations, HashAlgorithmName.SHA256);
            return key;
        }
        catch (EncoderFallbackException) { key.Dispose(); throw InvalidPassword(); }
        catch { key.Dispose(); throw; }
        finally { CryptographicOperations.ZeroMemory(utf8); }
    }

    private static DocumentException InvalidPassword() => new(DocumentError.InvalidPassword, L.Get("Security.Password"));

    internal bool Matches(ProtectionKey other)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ObjectDisposedException.ThrowIf(other.disposed, other);
        return CryptographicOperations.FixedTimeEquals(root, other.root) &&
               CryptographicOperations.FixedTimeEquals(Salt, other.Salt);
    }

    internal ProtectionKey Clone()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var copy = new ProtectionKey(Salt.ToArray());
        root.CopyTo(copy.root, 0);
        return copy;
    }

    internal AesGcm Cipher(ReadOnlySpan<byte> random, ReadOnlySpan<byte> purpose)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        Span<byte> key = stackalloc byte[32];
        try
        {
            HKDF.DeriveKey(HashAlgorithmName.SHA256, root, key, random, purpose);
            return new AesGcm(key, 16);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(root);
        disposed = true;
    }
}

internal readonly record struct EnvelopeHeader(
    MonetaFormat Format,
    long Length,
    byte[] Salt,
    Guid Generation,
    DateTimeOffset CreatedUtc,
    BackupKind Kind);

internal sealed class ProtectedEnvelope
{
    internal const int Maximum = 256 * 1024 * 1024;
    internal const int HeaderSize = 120;
    internal const int Offset = HeaderSize + 16;
    private static ReadOnlySpan<byte> Magic => "MONETASE"u8;
    private string? _fingerprint;
    internal byte[] Bytes { get; }
    private Span<byte> Header => Bytes.AsSpan(0, HeaderSize);
    internal byte[] Salt => Header[16..48].ToArray();
    internal Guid Generation => new(Header[92..108]);
    internal DateTimeOffset Created => DateTimeOffset.FromUnixTimeMilliseconds(BinaryPrimitives.ReadInt64LittleEndian(Header[108..]));
    internal BackupKind Kind => (BackupKind)Header[11];
    internal bool IsBackup => Header[9] == 1;
    internal string Fingerprint => _fingerprint ??= Convert.ToHexString(SHA256.HashData(Bytes));
    private ProtectedEnvelope(int length) => Bytes = new byte[length];
    internal static DocumentException Failure() => new(DocumentError.AuthenticationFailed, L.Get("Security.Authentication"));
    internal static DocumentException TooLarge() => new(DocumentError.SizeLimit, L.Get("Security.Size"));

    internal static MonetaFormat Inspect(ReadOnlySpan<byte> header, long length)
    {
        if (header.StartsWith("SQLite format 3\0"u8) && header.Length >= 100 && length >= 512 &&
            BinaryPrimitives.ReadInt32BigEndian(header[68..]) == MonetaFile.ApplicationId)
            return MonetaFormat.Sqlite;
        if (header.Length < 9 || !header.StartsWith(Magic)) return MonetaFormat.Invalid;
        if (header[8] > 1) return MonetaFormat.FutureProtected;
        if (header.Length < HeaderSize || header[8] != 1 || header[9] > 1 || header[10] != 1 ||
            BinaryPrimitives.ReadInt32LittleEndian(header[12..]) != ProtectionKey.Iterations ||
            length < Offset + 512 || length > Offset + Maximum || (length - Offset) % 512 != 0 ||
            header[116..120].IndexOfAnyExcept((byte)0) >= 0) return MonetaFormat.Invalid;
        if (header[9] == 0) return header[11] == 0 && header[92..116].IndexOfAnyExcept((byte)0) < 0
            ? MonetaFormat.Protected : MonetaFormat.Invalid;
        return header[11] <= (int)BackupKind.Manual && new Guid(header[92..108]) != Guid.Empty &&
            BinaryPrimitives.ReadInt64LittleEndian(header[108..]) is >= 0 and <= 253402300799999
            ? MonetaFormat.ProtectedBackup : MonetaFormat.Invalid;
    }

    internal static EnvelopeHeader ReadHeader(string path, bool backup = false)
    {
        using var stream = File.OpenRead(path);
        var length = stream.Length;
        Span<byte> header = stackalloc byte[HeaderSize];
        var count = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        var format = Inspect(header[..count], length);
        if (format == MonetaFormat.FutureProtected)
            throw new DocumentException(DocumentError.UnsupportedVersion, L.Get("MonetaFile.VersionOfTheFileUnknownOrMoreRecent"));
        if (format != (backup ? MonetaFormat.ProtectedBackup : MonetaFormat.Protected)) throw Failure();
        return new EnvelopeHeader(
            format,
            length,
            header[16..48].ToArray(),
            new Guid(header[92..108]),
            DateTimeOffset.FromUnixTimeMilliseconds(BinaryPrimitives.ReadInt64LittleEndian(header[108..])),
            (BackupKind)header[11]);
    }

    internal static ProtectedEnvelope Read(string path, bool backup = false)
    {
        using var stream = File.OpenRead(path);
        var length = stream.Length;
        Span<byte> header = stackalloc byte[HeaderSize];
        var count = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        var format = Inspect(header[..count], length);
        if (format == MonetaFormat.FutureProtected)
            throw new DocumentException(DocumentError.UnsupportedVersion, L.Get("MonetaFile.VersionOfTheFileUnknownOrMoreRecent"));
        if (format != (backup ? MonetaFormat.ProtectedBackup : MonetaFormat.Protected)) throw Failure();
        var result = new ProtectedEnvelope(checked((int)length));
        header.CopyTo(result.Header);
        stream.ReadExactly(result.Bytes.AsSpan(HeaderSize));
        if (stream.ReadByte() != -1) throw Failure();
        return result;
    }

    internal static ProtectedEnvelope Seal(ProtectionKey key, ReadOnlySpan<byte> image, BackupKind? kind = null, DateTimeOffset? now = null)
    {
        if (image.Length > Maximum) throw TooLarge();
        var result = new ProtectedEnvelope(image.Length + Offset);
        var header = result.Header;
        Magic.CopyTo(header);
        header[8] = header[10] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(header[12..], ProtectionKey.Iterations);
        key.Salt.CopyTo(header[16..48]);
        RandomNumberGenerator.Fill(header[48..92]);
        if (kind.HasValue)
        {
            header[9] = 1;
            header[11] = checked((byte)kind.Value);
            Guid.NewGuid().TryWriteBytes(header[92..108]);
            BinaryPrimitives.WriteInt64LittleEndian(header[108..], (now ?? DateTimeOffset.UtcNow).ToUnixTimeMilliseconds());
        }
        using var cipher = key.Cipher(header[48..80], "Moneta/image/v1"u8);
        cipher.Encrypt(header[80..92], image, result.Bytes.AsSpan(Offset), result.Bytes.AsSpan(HeaderSize, 16), header);
        return result;
    }

    internal byte[] Open(ProtectionKey key)
    {
        if (!Header[16..48].SequenceEqual(key.Salt)) throw Failure();
        using var cipher = key.Cipher(Header[48..80], "Moneta/image/v1"u8);
        var image = new byte[Bytes.Length - Offset];
        try
        {
            cipher.Decrypt(Header[80..92], Bytes.AsSpan(Offset), Bytes.AsSpan(HeaderSize, 16), image, Header);
            return image;
        }
        catch (CryptographicException) { CryptographicOperations.ZeroMemory(image); throw Failure(); }
    }
}
