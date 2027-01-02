using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public sealed record AttachmentInfo(Guid Id, Guid TransactionId, string Name, long Length, string Sha256);
public sealed record StorageUsage(long FileBytes, long MaxFileBytes, int AttachmentCount, int MaxAttachmentCount, long AttachmentBytes, long MaxAttachmentBytes, bool IsProtected);
public abstract record AttachmentEdit(Guid Id)
{
    public sealed record Add(Guid Id, Guid TransactionId, string Name, long Length, Stream Content) : AttachmentEdit(Id);
    public sealed record Remove(Guid Id, Guid TransactionId) : AttachmentEdit(Id);
    public sealed record Move(Guid Id, Guid TransactionId, Guid Destination, string? Name = null) : AttachmentEdit(Id);
    public sealed record Rename(Guid Id, Guid TransactionId, string Name) : AttachmentEdit(Id);
}

public sealed partial class MonetaFile
{
    public const int MaxAttachmentBytes = 16 * 1024 * 1024;
    public const int MaxAttachmentTotal = 128 * 1024 * 1024;
    public const int MaxAttachments = 4096;
    public const int MaxProtectedFileBytes = ProtectedEnvelope.Maximum;
    private const string AttachmentSql = """
        CREATE TABLE Attachments (
            attachment_id TEXT NOT NULL PRIMARY KEY CHECK(length(attachment_id)=36),
            transaction_id TEXT NOT NULL REFERENCES Transactions(transaction_id) ON DELETE RESTRICT,
            name TEXT NOT NULL CHECK(length(name) BETWEEN 1 AND 160),
            sha256 TEXT NOT NULL CHECK(length(sha256)=64),
            content BLOB NOT NULL CHECK(length(content) BETWEEN 1 AND 16777216)
        ) STRICT
        """;
    private const string AttachmentTransactionIndexSql = "CREATE INDEX Attachments_Transaction ON Attachments(transaction_id)";

    internal static void UpgradeV11(SqliteConnection connection)
    {
        var original = ReadValidated(connection, true);
        if (original.SchemaVersion != 11) throw Error(DocumentError.UnsupportedVersion, L.Get("MonetaFile.UnknownDiagram"));
        using var transaction = connection.BeginTransaction();
        Execute(connection, AttachmentSql + ";UPDATE Document SET schema_version=12,min_reader=12,min_writer=12; PRAGMA user_version=12;", transaction);
        InsertHistory(connection, transaction, 12, 11, "v11-to-v12", "attachments-v12");
        VerifySnapshot(original with { SchemaVersion = 12 }, ReadWithinTransaction(connection, true, transaction));
        transaction.Commit();
    }

    private static DocumentException BadAttachment() => Error(DocumentError.InvalidAttachment, L.Get("Security.Attachment"));

    public static void ValidateAttachmentName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 160 || name.Trim() != name || name.StartsWith('.') ||
            name.Contains("..", StringComparison.Ordinal) || name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 ||
            name.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format) ||
            !IsCanonicalName(name) || Path.GetExtension(name).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".pdf" or ".webp"))
            throw BadAttachment();
        var stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem is "AUX" or "CON" or "PRN" or "NUL" or "CONIN$" or "CONOUT$" ||
            stem.Length == 4 && (stem.StartsWith("LPT", StringComparison.Ordinal) || stem.StartsWith("COM", StringComparison.Ordinal)) &&
            "0123456789¹²³".Contains(stem[3])) throw BadAttachment();
    }

    private static bool IsCanonicalName(string value)
    {
        try { return value.IsNormalized(); }
        catch (ArgumentException) { return false; }
    }

    private const string AttachmentQuery = """
        SELECT a.attachment_id,a.transaction_id,a.name,length(a.content),a.sha256,a.rowid,t.is_deleted
        FROM Attachments a JOIN Transactions t ON t.transaction_id=a.transaction_id
        """;

    private static AttachmentInfo Describe(SqliteDataReader reader)
    {
        var info = new AttachmentInfo(ReadGuid(reader.GetString(0)), ReadGuid(reader.GetString(1)),
            reader.GetString(2), reader.GetInt64(3), reader.GetString(4));
        ValidateAttachmentName(info.Name);
        if (info.Length is < 1 or > MaxAttachmentBytes || reader.GetInt64(6) != 0) throw BadAttachment();
        return info;
    }

    private static string? VerifyAttachments(SqliteConnection db, SqliteTransaction transaction,
        bool verifyAllBlobs = true, IReadOnlySet<Guid>? verifyBlobIds = null)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = AttachmentQuery + " ORDER BY a.attachment_id;";
        using var reader = command.ExecuteReader();
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long total = 0;
        var count = 0;
        while (reader.Read())
        {
            var info = Describe(reader);
            if (++count > MaxAttachments || (total += info.Length) > MaxAttachmentTotal) throw BadAttachment();
            if (verifyAllBlobs || (verifyBlobIds is not null && verifyBlobIds.Contains(info.Id)))
            {
                using var blob = new SqliteBlob(db, "Attachments", "content", reader.GetInt64(5), readOnly: true);
                if (Convert.ToHexString(SHA256.HashData(blob)) != info.Sha256) throw BadAttachment();
            }
            digest.AppendData(JsonSerializer.SerializeToUtf8Bytes(info));
        }
        return count == 0 ? null : Convert.ToHexString(digest.GetHashAndReset());
    }

    public IReadOnlyList<AttachmentInfo> ListAttachments(Guid transactionId)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        using var command = Connection.CreateCommand();
        command.CommandText = AttachmentQuery + " WHERE a.transaction_id=$id ORDER BY a.attachment_id;";
        command.Parameters.AddWithValue("$id", transactionId.ToString("D"));
        using var reader = command.ExecuteReader();
        var result = new List<AttachmentInfo>();
        while (reader.Read()) result.Add(Describe(reader));
        return result.AsReadOnly();
    }

    public IReadOnlyList<AttachmentInfo> ListAllAttachments()
    {
        ObjectDisposedException.ThrowIf(closed, this);
        using var command = Connection.CreateCommand();
        command.CommandText = AttachmentQuery + " ORDER BY a.attachment_id;";
        using var reader = command.ExecuteReader();
        var result = new List<AttachmentInfo>();
        while (reader.Read()) result.Add(Describe(reader));
        return result.AsReadOnly();
    }

    public Dictionary<Guid, int> CountAttachmentsByTransaction()
    {
        ObjectDisposedException.ThrowIf(closed, this);
        using var command = Connection.CreateCommand();
        command.CommandText = "SELECT a.transaction_id, count(*) FROM Attachments a JOIN Transactions t ON t.transaction_id=a.transaction_id WHERE t.is_deleted=0 GROUP BY a.transaction_id;";
        using var reader = command.ExecuteReader();
        var counts = new Dictionary<Guid, int>();
        while (reader.Read()) counts[ReadGuid(reader.GetString(0))] = checked((int)reader.GetInt64(1));
        return counts;
    }

    public StorageUsage GetStorageUsage()
    {
        ObjectDisposedException.ThrowIf(closed, this);
        var fileBytes = Integer(Connection, "PRAGMA page_count") * Integer(Connection, "PRAGMA page_size");
        var count = checked((int)Integer(Connection, "SELECT count(*) FROM Attachments a JOIN Transactions t ON t.transaction_id=a.transaction_id WHERE t.is_deleted=0;"));
        var total = Integer(Connection, "SELECT coalesce(sum(length(a.content)),0) FROM Attachments a JOIN Transactions t ON t.transaction_id=a.transaction_id WHERE t.is_deleted=0;");
        return new StorageUsage(fileBytes, ProtectedEnvelope.Maximum, count, MaxAttachments, total, MaxAttachmentTotal, IsProtected);
    }

    // The caller owns the explicit export stream. Never interpret or open a stored filename.
    public void CopyAttachmentTo(Guid id, Stream destination)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        using var command = Connection.CreateCommand();
        command.CommandText = AttachmentQuery + " WHERE a.attachment_id=$id;";
        command.Parameters.AddWithValue("$id", id.ToString("D"));
        using var reader = command.ExecuteReader();
        if (!reader.Read()) throw BadAttachment();
        var info = Describe(reader);
        using var blob = new SqliteBlob(Connection, "Attachments", "content", reader.GetInt64(5), readOnly: true);
        if (Convert.ToHexString(SHA256.HashData(blob)) != info.Sha256) throw BadAttachment();
        blob.Position = 0;
        blob.CopyTo(destination, 65536);
    }

    private static void ApplyAttachments(SqliteConnection db, SqliteTransaction transaction, IReadOnlyCollection<AttachmentEdit>? edits)
    {
        if (edits is null || edits.Count == 0) return;
        if (edits.Count > MaxAttachments || edits.Select(e => e.Id).Distinct().Count() != edits.Count) throw BadAttachment();
        foreach (var edit in edits)
        {
            if (edit.Id == Guid.Empty) throw BadAttachment();
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.Parameters.AddWithValue("$id", edit.Id.ToString("D"));
            if (edit is AttachmentEdit.Add add)
            {
                ValidateAttachmentName(add.Name);
                if (add.Length is < 1 or > MaxAttachmentBytes ||
                    Integer(db, "SELECT coalesce(sum(length(content)),0) FROM Attachments;", transaction) + add.Length > MaxAttachmentTotal ||
                    Integer(db, "SELECT count(*) FROM Attachments;", transaction) >= MaxAttachments) throw BadAttachment();
                command.CommandText = """
                    INSERT INTO Attachments VALUES($id,$owner,$name,$hash,zeroblob($size)) RETURNING rowid;
                    """;
                command.Parameters.AddWithValue("$owner", add.TransactionId.ToString("D"));
                command.Parameters.AddWithValue("$name", add.Name);
                command.Parameters.AddWithValue("$size", add.Length);
                command.Parameters.AddWithValue("$hash", new string('0', 64));
                var row = (long)command.ExecuteScalar()!;
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[65536];
                try
                {
                    using var blob = new SqliteBlob(db, "Attachments", "content", row);
                    for (var left = add.Length; left > 0;)
                    {
                        int n = add.Content.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                        if (n == 0) throw BadAttachment();
                        hash.AppendData(buffer, 0, n);
                        blob.Write(buffer, 0, n);
                        left -= n;
                    }
                    if (add.Content.ReadByte() != -1) throw BadAttachment();
                }
                finally { CryptographicOperations.ZeroMemory(buffer); }
                command.CommandText = "UPDATE Attachments SET sha256=$hash WHERE attachment_id=$id;";
                command.Parameters["$hash"].Value = Convert.ToHexString(hash.GetHashAndReset());
            }
            else if (edit is AttachmentEdit.Remove remove)
            {
                command.CommandText = "DELETE FROM Attachments WHERE attachment_id=$id AND transaction_id=$owner;";
                command.Parameters.AddWithValue("$owner", remove.TransactionId.ToString("D"));
            }
            else if (edit is AttachmentEdit.Move move)
            {
                if (move.Name is not null)
                {
                    ValidateAttachmentName(move.Name);
                    command.CommandText = "UPDATE Attachments SET transaction_id=$new, name=$name WHERE attachment_id=$id AND transaction_id=$owner;";
                    command.Parameters.AddWithValue("$name", move.Name);
                }
                else
                {
                    command.CommandText = "UPDATE Attachments SET transaction_id=$new WHERE attachment_id=$id AND transaction_id=$owner;";
                }
                command.Parameters.AddWithValue("$owner", move.TransactionId.ToString("D"));
                command.Parameters.AddWithValue("$new", move.Destination.ToString("D"));
            }
            else if (edit is AttachmentEdit.Rename rename)
            {
                ValidateAttachmentName(rename.Name);
                command.CommandText = "UPDATE Attachments SET name=$name WHERE attachment_id=$id AND transaction_id=$owner;";
                command.Parameters.AddWithValue("$owner", rename.TransactionId.ToString("D"));
                command.Parameters.AddWithValue("$name", rename.Name);
            }
            else throw BadAttachment();
            if (command.ExecuteNonQuery() != 1) throw BadAttachment();
        }
    }
}
