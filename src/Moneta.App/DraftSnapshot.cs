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
    Guid? AccountId);

public sealed record DraftSelectionState(
    Guid? SelectedAccountId,
    Guid? SelectedTransactionId,
    int PageOffset);

public sealed record SerializedAttachmentEdit(
    Guid Id,
    StagedAttachmentKind Kind,
    Guid TransactionId,
    string? Name = null,
    Guid? DestinationTransactionId = null,
    string? ContentBase64 = null)
{
    public static SerializedAttachmentEdit From(StagedAttachmentEdit edit) => new(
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
}

/// <summary>
/// Versioned in-memory representation of unsaved WPF edits sealed by <see cref="ProtectedSession.StageDraft"/>
/// in RAM using AES-256-GCM. Never written to disk in clear text. Subject to the 64 MiB M42 ceiling.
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
    string? HistoryJson = null)
{
    public const int CurrentVersion = 1;
    public const int MaxDraftBytes = 64 * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static byte[] Serialize(DraftSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, JsonOptions);
        if (bytes.Length is 0 or > MaxDraftBytes)
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw new DocumentException(DocumentError.SizeLimit, L.Get("Security.Size"));
        }
        return bytes;
    }

    public static DraftSnapshot Deserialize(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length is 0 or > MaxDraftBytes)
            throw new DocumentException(DocumentError.SizeLimit, L.Get("Security.Size"));
        var snapshot = JsonSerializer.Deserialize<DraftSnapshot>(utf8, JsonOptions)
            ?? throw new DocumentException(DocumentError.Corrupt, L.Get("Security.Authentication"));
        if (snapshot.Version != CurrentVersion || snapshot.Document is null || snapshot.Document.Id != snapshot.DocumentId)
            throw new DocumentException(DocumentError.UnsupportedVersion, L.Get("Security.Authentication"));
        return snapshot;
    }
}
