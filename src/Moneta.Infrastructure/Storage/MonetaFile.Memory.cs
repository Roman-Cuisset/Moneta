using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Moneta.Core;
using SQLitePCL;

namespace Moneta.Infrastructure.Storage;

/// <summary>Explicit access to committed data. A path alone never unlocks a protected file.</summary>
public sealed class DocumentReader
{
    private readonly Func<SqliteConnection> open;
    internal DocumentReader(Func<SqliteConnection> open) => this.open = open;
    internal SqliteConnection Open() => open();
    public static implicit operator DocumentReader(string path) =>
        new(() => MonetaFile.OpenConnection(MonetaFile.ValidatePath(path, true), true));
}

public sealed partial class MonetaFile
{
    public DocumentReader Reader => IsProtected ? new DocumentReader(OpenCommitted) : FilePath;

    private SqliteConnection OpenCommitted()
    {
        ObjectDisposedException.ThrowIf(closed, this);
        var envelope = Committed();
        var db = Decrypt(envelope, protection!);
        try { Execute(db, "PRAGMA query_only=ON;"); return db; }
        catch { db.Dispose(); throw; }
    }

    private static SqliteConnection MemoryDatabase(byte[]? image = null)
    {
        var db = new SqliteConnection("Data Source=:memory:;Pooling=False;Cache=Private");
        try
        {
            db.Open();
            db.EnableExtensions(false);
            if (image is not null)
            {
                if (!image.AsSpan().StartsWith("SQLite format 3\0"u8) || image[18] != 1 || image[19] != 1)
                    throw ProtectedEnvelope.Failure();
                var buffer = raw.sqlite3_malloc(image.Length);
                if (buffer == IntPtr.Zero) throw new OutOfMemoryException();
                try { Marshal.Copy(image, 0, buffer, image.Length); }
                catch { ZeroNativeMemory(buffer, image.Length); raw.sqlite3_free(buffer); throw; }
                // FREEONCLOSE transfers ownership to SQLite, including on a failed call.
                const int freeOnClose = 1, resizable = 2;
                if (raw.sqlite3_deserialize(db.Handle!, "main", buffer, image.Length, image.Length, freeOnClose | resizable) != 0)
                    throw ProtectedEnvelope.Failure();
            }
            Execute(db, "PRAGMA trusted_schema=OFF; PRAGMA foreign_keys=ON; PRAGMA temp_store=MEMORY;" +
                "PRAGMA journal_mode=MEMORY; PRAGMA secure_delete=ON; PRAGMA cache_spill=OFF;");
            if (Integer(db, "PRAGMA trusted_schema") != 0 || Integer(db, "PRAGMA foreign_keys") != 1 ||
                Integer(db, "PRAGMA temp_store") != 2 || Scalar(db, "PRAGMA journal_mode")?.ToString() != "memory" ||
                !Version.TryParse(db.ServerVersion, out var version) || version < new Version(3, 51, 3))
                throw ProtectedEnvelope.Failure();
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    private static SqliteConnection Decrypt(ProtectedEnvelope envelope, ProtectionKey key)
    {
        var image = envelope.Open(key);
        try { return MemoryDatabase(image); }
        finally { CryptographicOperations.ZeroMemory(image); }
    }

    private static SqliteConnection CloneDatabase(SqliteConnection source)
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

    private static readonly byte[] NativeZeroChunk = new byte[65536];

    internal static void ZeroNativeMemory(IntPtr pointer, long length)
    {
        if (pointer == IntPtr.Zero || length <= 0) return;
        long offset = 0;
        while (offset < length)
        {
            var chunk = (int)Math.Min(NativeZeroChunk.Length, length - offset);
            Marshal.Copy(NativeZeroChunk, 0, new IntPtr(pointer.ToInt64() + offset), chunk);
            offset += chunk;
        }
    }

    private static byte[] Serialize(SqliteConnection db)
    {
        CheckSize(db);
        var bytes = raw.sqlite3_serialize(db.Handle!, "main", out var length, 0);
        if (bytes == IntPtr.Zero) throw new OutOfMemoryException();
        try
        {
            if (length is < 512 or > ProtectedEnvelope.Maximum) throw ProtectedEnvelope.TooLarge();
            var result = new byte[(int)length];
            Marshal.Copy(bytes, result, 0, result.Length);
            // SQLite documents these version bytes for deserializing an online backup from WAL.
            result[18] = result[19] = 1;
            return result;
        }
        finally
        {
            ZeroNativeMemory(bytes, length);
            raw.sqlite3_free(bytes);
        }
    }
}
