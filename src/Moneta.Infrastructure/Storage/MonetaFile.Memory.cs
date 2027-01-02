using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Moneta.Core;
using SQLitePCL;

namespace Moneta.Infrastructure.Storage;

internal sealed class DocumentReadLease(SqliteConnection connection, Action release) : IDisposable
{
    private Action? _release = release;
    internal SqliteConnection Connection { get; } = connection;
    public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
}

/// <summary>Explicit access to committed data. A path alone never unlocks a protected file.</summary>
public sealed class DocumentReader
{
    private readonly Func<DocumentReadLease> acquire;
    internal DocumentReader(Func<DocumentReadLease> acquire) => this.acquire = acquire;
    internal DocumentReadLease Acquire() => acquire();
    public static implicit operator DocumentReader(string path) =>
        new(() =>
        {
            var connection = MonetaFile.OpenConnection(MonetaFile.ValidatePath(path, true), true);
            return new DocumentReadLease(connection, connection.Dispose);
        });
}

public sealed partial class MonetaFile
{
    public DocumentReader Reader => IsProtected ? new DocumentReader(AcquireCommittedReadLease) : FilePath;

    private DocumentReadLease AcquireCommittedReadLease()
    {
        Monitor.Enter(protectedWriter);
        try
        {
            ObjectDisposedException.ThrowIf(closed, this);
            var connection = Connection;
            Execute(connection, "PRAGMA query_only=ON;");
            return new DocumentReadLease(connection, () =>
            {
                try { if (!closed) Execute(connection, "PRAGMA query_only=OFF;"); }
                catch (ObjectDisposedException) { }
                finally { Monitor.Exit(protectedWriter); }
            });
        }
        catch
        {
            Monitor.Exit(protectedWriter);
            throw;
        }
    }

    private static SqliteConnection MemoryDatabase(byte[]? image = null)
    {
        if (image is null) return OpenMemoryDatabaseCore(IntPtr.Zero, 0, transferOwnershipToSqlite: false, readOnly: false);
        if (!image.AsSpan().StartsWith("SQLite format 3\0"u8) || image[18] != 1 || image[19] != 1)
            throw ProtectedEnvelope.Failure();
        var buffer = raw.sqlite3_malloc(image.Length);
        if (buffer == IntPtr.Zero) throw new OutOfMemoryException();
        try { Marshal.Copy(image, 0, buffer, image.Length); }
        catch { ZeroNativeMemory(buffer, image.Length); raw.sqlite3_free(buffer); throw; }
        return OpenMemoryDatabaseCore(buffer, image.Length, transferOwnershipToSqlite: true, readOnly: false);
    }

    private static SqliteConnection OpenMemoryDatabaseCore(IntPtr buffer, int length, bool transferOwnershipToSqlite, bool readOnly)
    {
        var db = new SqliteConnection("Data Source=:memory:;Pooling=False;Cache=Private");
        try
        {
            db.Open();
            db.EnableExtensions(false);
            if (buffer != IntPtr.Zero)
            {
                // FREEONCLOSE transfers ownership to SQLite, including on a failed call.
                const int freeOnClose = 1, resizable = 2;
                var flags = transferOwnershipToSqlite ? (freeOnClose | resizable) : 0;
                if (raw.sqlite3_deserialize(db.Handle!, "main", buffer, length, length, flags) != 0)
                    throw ProtectedEnvelope.Failure();
            }
            Execute(db, "PRAGMA trusted_schema=OFF; PRAGMA foreign_keys=ON; PRAGMA temp_store=MEMORY;" +
                "PRAGMA journal_mode=MEMORY; PRAGMA secure_delete=ON; PRAGMA cache_spill=OFF;" +
                (readOnly ? " PRAGMA query_only=ON;" : ""));
            if (Integer(db, "PRAGMA trusted_schema") != 0 || Integer(db, "PRAGMA foreign_keys") != 1 ||
                Integer(db, "PRAGMA temp_store") != 2 || Scalar(db, "PRAGMA journal_mode")?.ToString() != "memory" ||
                !Version.TryParse(db.ServerVersion, out var version) || version < new Version(3, 51, 3))
                throw ProtectedEnvelope.Failure();
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    internal static SqliteConnection OpenDecryptedConnection(
        string path,
        ProtectionKey key,
        bool backup,
        string? expectedFingerprint,
        out EnvelopeHeader header,
        out string fingerprint,
        bool readOnly = false)
    {
        var buffer = ProtectedEnvelope.OpenNative(path, key, backup, expectedFingerprint, out var length, out header, out fingerprint);
        // transferOwnershipToSqlite: true hands `buffer` to SQLite (including on deserialize error).
        return OpenMemoryDatabaseCore(buffer, length, transferOwnershipToSqlite: true, readOnly: readOnly);
    }

    internal static T WithDecryptedReadOnly<T>(
        string path,
        ProtectionKey key,
        bool backup,
        string? expectedFingerprint,
        Func<SqliteConnection, EnvelopeHeader, string, T> action)
    {
        var buffer = ProtectedEnvelope.OpenNative(path, key, backup, expectedFingerprint, out var length, out var header, out var fingerprint);
        try
        {
            using var db = OpenMemoryDatabaseCore(buffer, length, transferOwnershipToSqlite: false, readOnly: true);
            return action(db, header, fingerprint);
        }
        finally
        {
            ZeroNativeMemory(buffer, length);
            raw.sqlite3_free(buffer);
        }
    }

    private static SqliteConnection Decrypt(ProtectedEnvelope envelope, ProtectionKey key)
    {
        var image = envelope.Open(key);
        try { return MemoryDatabase(image); }
        finally { CryptographicOperations.ZeroMemory(image); }
    }

    internal static SqliteConnection CloneDatabase(SqliteConnection source)
    {
        CheckSize(source);
        var copy = MemoryDatabase();
        try { source.BackupDatabase(copy); return copy; }
        catch { copy.Dispose(); throw; }
    }

    private static void CheckSize(SqliteConnection db)
    {
        if (Integer(db, "PRAGMA page_count") * Integer(db, "PRAGMA page_size") > ProtectedEnvelope.Maximum)
            throw ProtectedEnvelope.TooLarge();
    }

    internal static unsafe void ZeroNativeMemory(IntPtr pointer, long length)
    {
        if (pointer == IntPtr.Zero || length <= 0) return;
        const int maxChunk = 64 * 1024 * 1024;
        long offset = 0;
        var basePtr = (byte*)pointer;
        while (offset < length)
        {
            var chunk = (int)Math.Min(maxChunk, length - offset);
            CryptographicOperations.ZeroMemory(new Span<byte>(basePtr + offset, chunk));
            offset += chunk;
        }
    }

    private static unsafe (IntPtr Buffer, int Length) SerializeNative(SqliteConnection db)
    {
        CheckSize(db);
        var bytes = raw.sqlite3_serialize(db.Handle!, "main", out var length, 0);
        if (bytes == IntPtr.Zero) throw new OutOfMemoryException();
        if (length is < 512 or > ProtectedEnvelope.Maximum)
        {
            ZeroNativeMemory(bytes, length);
            raw.sqlite3_free(bytes);
            throw ProtectedEnvelope.TooLarge();
        }
        // SQLite documents these version bytes for deserializing an online backup from WAL.
        var span = new Span<byte>((void*)bytes, (int)length);
        span[18] = span[19] = 1;
        return (bytes, (int)length);
    }

    private static byte[] Serialize(SqliteConnection db)
    {
        var (bytes, length) = SerializeNative(db);
        try
        {
            var result = new byte[length];
            Marshal.Copy(bytes, result, 0, length);
            return result;
        }
        finally
        {
            ZeroNativeMemory(bytes, length);
            raw.sqlite3_free(bytes);
        }
    }
}
