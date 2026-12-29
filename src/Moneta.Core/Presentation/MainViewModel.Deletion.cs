namespace Moneta.Core.Presentation;

public sealed record LedgerDeletionImpact(int SelectedRows, int AffectedRows, int Transfers, int Fees, int MarkedRows);

public sealed partial class MainViewModel
{
    private IAttachmentLedgerCoordinator? _attachments;

    public void SetAttachmentCoordinator(IAttachmentLedgerCoordinator? coordinator) => _attachments = coordinator;

    private void EnsureNoAttachments(IEnumerable<Transaction> transactions)
    {
        if (_attachments is null) return;
        foreach (var tx in transactions)
            if (_attachments.GetAttachmentCount(tx.Id) > 0)
                throw new InvalidOperationException(L.Get("Attachments.DeleteBlockedMessage"));
    }

    public LedgerDeletionImpact DescribeDeletion(IReadOnlyCollection<TransactionSelection> selection) =>
        PrepareDeletion(selection, includeTransfers: true).Impact;

    public void DeleteTransactions(IReadOnlyCollection<TransactionSelection> selection) =>
        PublishDeletion(PrepareDeletion(selection, includeTransfers: true));

    public void DeleteTransaction(Guid id, long expectedRevision) =>
        PublishDeletion(PrepareDeletion([new(id, expectedRevision)], includeTransfers: false));

    private void PublishDeletion(DeletionDraft draft) => PublishLedgerChanges(draft.Metadata, draft.Transactions,
        draft.Transfers, _selectedAccount!, draft.Accounts, _ => null, selectedId: null,
        draft.Impact.AffectedRows == 1 ? "UndoRedo.DeleteEntry" : "UndoRedo.DeleteEntries",
        draft.Impact.AffectedRows == 1 ? null : draft.Impact.AffectedRows);

    private DeletionDraft PrepareDeletion(IReadOnlyCollection<TransactionSelection> selection, bool includeTransfers)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var account = EditableAccount();
        if (selection.Count == 0) throw new ArgumentException(L.Get("MainViewModel.SelectAtLeastOneTransaction"), nameof(selection));
        var metadata = CaptureDocument();
        FinancialRules.ValidateCatalog(metadata, allowLegacyFormulas: true);
        var transactions = new Dictionary<Guid, TransactionChange>(_pending);
        var transfers = new Dictionary<Guid, TransferChange>(_pendingTransfers);
        var selectedIds = new HashSet<Guid>();
        var transferIds = new HashSet<Guid>();
        var affected = new List<Transaction>();
        var feeCount = 0;
        foreach (var item in selection)
        {
            if (!selectedIds.Add(item.Id))
                throw new ArgumentException(L.Get("MainViewModel.AnTransactionAppearsSeveralTimesInTheSelection"), nameof(selection));
            if (includeTransfers && !_rows.Any(row => row.Transaction.Id == item.Id))
                throw new InvalidOperationException(L.Get("MainViewModel.TheSelectionDoesNotBelongToTheCurrent"));
            var previous = FindEditable(item.Id, item.Revision, account);
            EnsureNotReconciled(previous);
            if (FindTransferId(previous.Id) is { } transferId)
            {
                if (!includeTransfers) EnsureOrdinaryTransaction(previous.Id);
                if (!transferIds.Add(transferId)) continue;
                var details = GetTransfer(transferId);
                EditableTransfer(transferId, details.Value.Revision, details);
                var (deleted, expected, discardedFee) = TransferDeletion(metadata, details);
                AddTransferChanges(metadata, deleted, expected, expected == 0, discardedFee, transactions, transfers);
                affected.AddRange(TransferLegs(details));
                if (details.Fee is not null) feeCount++;
            }
            else
            {
                affected.Add(previous);
                var expected = _pending.TryGetValue(previous.Id, out var pending) ? pending.ExpectedRevision : previous.Revision;
                if (expected == 0)
                {
                    transactions.Remove(previous.Id);
                    continue;
                }
                var deleted = NextRevision(previous with { IsDeleted = true }, previous);
                FinancialRules.ValidateTransaction(deleted, metadata);
                transactions[previous.Id] = new TransactionChange(deleted, expected);
            }
        }
        EnsureNoAttachments(affected);
        metadata = metadata with { Allocations = metadata.Allocations.Where(x => !selectedIds.Contains(x.TransactionId)).ToArray() };
        return new(metadata, transactions, transfers, affected.Select(row => row.AccountId).Distinct().ToArray(),
            new(selection.Count, affected.Count, transferIds.Count, feeCount, affected.Count(row => row.Status == ReconciliationStatus.Marked)));
    }

    private sealed record DeletionDraft(FinancialDocument Metadata, Dictionary<Guid, TransactionChange> Transactions,
        Dictionary<Guid, TransferChange> Transfers, Guid[] Accounts, LedgerDeletionImpact Impact);
}
