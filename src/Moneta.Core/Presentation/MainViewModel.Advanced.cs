namespace Moneta.Core.Presentation;

public sealed partial class MainViewModel
{
    private sealed record ClipboardBatch(Transaction[] Rows, Allocation[] Lines, bool Cut);
    private ClipboardBatch? _clipboard;
    public bool CanPaste => _clipboard != null;
    public bool IsCut => _clipboard?.Cut == true;
    public IReadOnlyList<Allocation> Allocations => _document?.Allocations ?? [];

    public static TransactionDraft DraftOf(Transaction row) => new(row.Date, row.Amount, row.Direction, row.Label,
        row.Payee.Name, row.Category.Name, row.Category.Subcategory, row.PaymentMode, row.Details)
        { ExtraValues = row.ExtraValues, ReplacesExtraValues = row.ExtraValues is not null };

    private static InvalidOperationException Incompatible() => new(L.Get("Advanced.Incompatible"));

    private Transaction[] OrdinarySelection(IEnumerable<TransactionSelection> selection)
    {
        var account = EditableAccount();
        var ids = new HashSet<Guid>();
        var result = new List<Transaction>();
        foreach (var item in selection)
        {
            if (!ids.Add(item.Id)) throw Incompatible();
            var row = FindEditable(item.Id, item.Revision, account);
            EnsureOrdinaryTransaction(row.Id);
            EnsureNotReconciled(row);
            result.Add(row);
        }
        if (result.Count == 0) throw Incompatible();
        return result.ToArray();
    }

    private long Expected(Transaction row) => _pending.TryGetValue(row.Id, out var change) ? change.ExpectedRevision : row.Revision;

    private void PublishBatch(FinancialDocument document, Dictionary<Guid, TransactionChange> changes,
        IEnumerable<Transaction> rows, string action, Guid? anchor = null,
        IReadOnlyDictionary<Guid, Guid>? reassignments = null)
    {
        FinancialRules.ValidateCatalog(document, allowLegacyFormulas: true);
        var affected = new HashSet<Guid>();
        foreach (var row in rows)
        {
            FinancialRules.ValidateTransaction(row, document);
            affected.Add(row.AccountId);
        }
        PublishLedgerChanges(document, changes, _pendingTransfers, _selectedAccount!, affected,
            account => account == SelectedAccountId ? anchor : null, anchor, action, reassignments: reassignments);
    }

    public void AddBatch(IEnumerable<TransactionDraft> entries)
    {
        var account = EditableAccount();
        var catalog = new DraftCatalog(CaptureDocument());
        var rows = entries.Select(entry => catalog.Build(account, entry)).ToArray();
        if (rows.Length == 0) throw Incompatible();
        var changes = new Dictionary<Guid, TransactionChange>(_pending);
        foreach (var row in rows) changes.Add(row.Id, new(row, 0));
        PublishBatch(catalog.Capture(), changes, rows, "Advanced.Multiple", rows[^1].Id);
    }

    private void CheckAllocationEdit(Transaction value)
    {
        if (Allocations.Any(x => x.TransactionId == value.Id) &&
            (value.CategoryId != null || Allocations.Where(x => x.TransactionId == value.Id).Sum(x => x.AmountMinor)
                != ExactMoney.ToMinorUnits(value.Amount, value.Currency)))
            throw new ArgumentException(L.Get("Advanced.SplitError"));
    }

    public void EditBatch(IReadOnlyDictionary<TransactionSelection, TransactionDraft> edits)
    {
        var rows = OrdinarySelection(edits.Keys);
        var account = EditableAccount();
        var catalog = new DraftCatalog(CaptureDocument());
        var changes = new Dictionary<Guid, TransactionChange>(_pending);
        var updates = new List<Transaction>();
        foreach (var row in rows)
        {
            var draft = edits[new(row.Id, row.Revision)];
            if (draft.Amount != row.Amount || draft.Direction != row.Direction || draft.Date != row.Date) throw Incompatible();
            var update = NextRevision(catalog.Build(account, draft, row) with { Valuation = row.Valuation }, row);
            CheckAllocationEdit(update);
            if (SameDraftTransaction(update, row)) continue;
            changes[row.Id] = new(update, Expected(row));
            updates.Add(update);
        }
        if (updates.Count > 0) PublishBatch(catalog.Capture(), changes, updates, "MainWindow.EditGroup", updates[0].Id);
    }

    public void SetAllocations(TransactionSelection selection, IEnumerable<Allocation> lines)
    {
        var row = OrdinarySelection([selection]).Single();
        var parts = lines.ToArray();
        if (parts.Any(x => x.TransactionId != row.Id)) throw Incompatible();
        if (parts.Length != 0)
            Allocation.Validate(parts, ExactMoney.ToMinorUnits(row.Amount, row.Currency), Categories.ToDictionary(x => x.Id));
        if (Allocations.Where(x => x.TransactionId == row.Id).SequenceEqual(parts)) return;
        var update = NextRevision(row with { CategoryId = null, SubcategoryId = null, Category = new("") }, row);
        var document = CaptureDocument() with { Allocations = [.. Allocations.Where(x => x.TransactionId != row.Id), .. parts] };
        PublishBatch(document, new(_pending) { [row.Id] = new(update, Expected(row)) }, [update], "Advanced.Split", row.Id);
    }

    private ClipboardBatch CaptureBatch(IEnumerable<TransactionSelection> selection, bool cut)
    {
        var rows = OrdinarySelection(selection);
        if (cut && rows.Any(x => x.Status != ReconciliationStatus.Unmarked)) throw Incompatible();
        var ids = rows.Select(x => x.Id).ToHashSet();
        return new(rows, Allocations.Where(x => ids.Contains(x.TransactionId)).ToArray(), cut);
    }

    public void CopyBatch(IEnumerable<TransactionSelection> selection, bool cut = false) => _clipboard = CaptureBatch(selection, cut);
    public void DuplicateBatch(IEnumerable<TransactionSelection> selection) => Paste(CaptureBatch(selection, false));

    public void MoveBatch(IEnumerable<TransactionSelection> selection, Guid destination)
    {
        var batch = CaptureBatch(selection, true);
        Paste(batch, ActiveTransferAccount(CaptureDocument(), destination));
    }

    public void PasteBatch()
    {
        var batch = _clipboard ?? throw Incompatible();
        Paste(batch);
        if (batch.Cut) _clipboard = null;
    }

    private void Paste(ClipboardBatch batch, Account? destination = null)
    {
        var account = destination ?? EditableAccount();
        var source = _ledgers[batch.Rows[0].AccountId].Summary.Account;
        if (source.IsArchived || batch.Rows.Any(x => x.Currency != account.Currency) || batch.Cut && source.Id == account.Id)
            throw Incompatible();
        var metadata = CaptureDocument();
        var catalog = new DraftCatalog(metadata);
        var changes = new Dictionary<Guid, TransactionChange>(_pending);
        var ids = batch.Rows.Select(x => x.Id).ToHashSet();
        var lines = Allocations.Where(x => !batch.Cut || !ids.Contains(x.TransactionId)).ToList();
        var updates = new List<Transaction>();
        var parts = batch.Lines.ToLookup(x => x.TransactionId);
        if (batch.Cut)
        {
            var pending = _pending.Values.ToArray();
            var live = new Dictionary<Guid, Transaction>();
            foreach (var old in batch.Rows)
            {
                if (!live.ContainsKey(old.Id))
                    foreach (var row in ReadPage(source, 0, pending, old.Id).Transactions) live[row.Id] = row;
                if (live.GetValueOrDefault(old.Id) != old ||
                    !parts[old.Id].SequenceEqual(Allocations.Where(x => x.TransactionId == old.Id))) throw Incompatible();
                EnsureOrdinaryTransaction(old.Id);
                ProtectScheduledDraft(old.Id, false);
                Tombstone(old, changes);
                updates.Add(old);
            }
        }
        var reassignments = batch.Cut ? new Dictionary<Guid, Guid>() : null;
        foreach (var old in batch.Rows)
        {
            var copy = catalog.Build(account, DraftOf(old));
            changes.Add(copy.Id, new(copy, 0));
            updates.Add(copy);
            lines.AddRange(parts[old.Id].Select(x => x with { TransactionId = copy.Id }));
            if (reassignments is not null) reassignments[old.Id] = copy.Id;
        }
        var document = catalog.Capture() with { Allocations = lines.ToArray() };
        foreach (var group in parts)
            Allocation.Validate(group, ExactMoney.ToMinorUnits(batch.Rows.Single(x => x.Id == group.Key).Amount, account.Currency),
                document.Categories.ToDictionary(x => x.Id));
        PublishBatch(document, changes, updates, batch.Cut ? "Advanced.Move" : "Advanced.Duplicate",
            destination == null ? updates[^1].Id : null, reassignments);
    }

    private void Tombstone(Transaction row, Dictionary<Guid, TransactionChange> changes)
    {
        var expected = Expected(row);
        if (expected == 0) changes.Remove(row.Id);
        else changes[row.Id] = new(NextRevision(row with { IsDeleted = true }, row), expected);
    }

    public TransferDetails ConvertToTransfer(TransactionSelection selection, TransferDraft draft)
    {
        var row = OrdinarySelection([selection]).Single();
        if (row.ExtraValues is not null) throw Incompatible();
        var debit = row.Direction == TransactionDirection.Debit;
        if (row.Status != ReconciliationStatus.Unmarked || row.Date != draft.Date ||
            row.AccountId != (debit ? draft.SourceAccountId : draft.DestinationAccountId) ||
            row.Amount != (debit ? draft.DebitedAmount : draft.CreditedAmount) ||
            Allocations.Any(x => x.TransactionId == row.Id)) throw Incompatible();
        var document = TransferContext();
        var transfer = BuildTransfer(draft, document, null);
        var changes = new Dictionary<Guid, TransactionChange>(_pending);
        var transfers = new Dictionary<Guid, TransferChange>(_pendingTransfers);
        Tombstone(row, changes);
        AddTransferChanges(document, transfer, 0, false, null, changes, transfers);
        var anchor = debit ? transfer.Debit.Id : transfer.Credit.Id;
        var reassignments = new Dictionary<Guid, Guid> { [row.Id] = anchor };
        PublishLedgerChanges(document, changes, transfers, _selectedAccount!, TransferLegs(transfer).Select(x => x.AccountId),
            _ => null, anchor, "MainWindow.ConvertALineToTransfer", reassignments: reassignments);
        return transfer;
    }
}
