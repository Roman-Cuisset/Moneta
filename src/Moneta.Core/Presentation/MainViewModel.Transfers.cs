using System.ComponentModel;

namespace Moneta.Core.Presentation;

public sealed partial class MainViewModel
{
    private Dictionary<Guid, TransferChange> _pendingTransfers = [];

    public IReadOnlyCollection<TransferChange> PendingTransfers => Array.AsReadOnly(_pendingTransfers.Values.ToArray());

    public bool HasArchivedTransferAccount(TransferDetails details) =>
        TransferLegs(details).Any(leg => _ledgers[leg.AccountId].Summary.Account.IsArchived);

    public TransferDetails CreateTransfer(TransferDraft draft)
    {
        var metadata = TransferContext();
        var details = BuildTransfer(draft, metadata, null);
        StageTransfer(metadata, details, 0, "UndoRedo.AddTransfer");
        return details;
    }

    public TransferDetails EditTransfer(Guid transferId, long expectedRevision, TransferDraft draft)
    {
        var metadata = TransferContext();
        var previous = EditableTransfer(transferId, expectedRevision);
        var details = BuildTransfer(draft, metadata, previous);
        if ((details.Value with { ModifiedUtc = previous.Value.ModifiedUtc }) == previous.Value &&
            SameTransferLeg(details.Debit, previous.Debit) && SameTransferLeg(details.Credit, previous.Credit) &&
            (details.Fee is { } fee && previous.Fee is { } oldFee ? SameTransferLeg(fee, oldFee) : details.Fee == previous.Fee))
            return previous;
        var expected = _pendingTransfers.TryGetValue(transferId, out var pending) ? pending.ExpectedRevision : previous.Value.Revision;
        details = details with { Value = details.Value with { Revision = expected == 0 ? 1 : checked(expected + 1) } };
        StageTransfer(metadata, details, expected, "UndoRedo.EditTransfer");
        return details;
    }

    public void DeleteTransfer(Guid transferId, long expectedRevision)
    {
        var metadata = TransferContext();
        var previous = EditableTransfer(transferId, expectedRevision);
        EnsureNoAttachments(TransferLegs(previous));
        var (deleted, expected, discardedFee) = TransferDeletion(metadata, previous);
        StageTransfer(metadata, deleted, expected, "UndoRedo.DeleteTransfer", remove: expected == 0, discardedFee: discardedFee);
    }

    private static bool SameTransferLeg(Transaction value, Transaction previous) =>
        SameDraftTransaction(value with { Label = previous.Label }, previous);

    private (TransferDetails Deleted, long Expected, Transaction? DiscardedFee) TransferDeletion(
        FinancialDocument metadata, TransferDetails previous)
    {
        foreach (var leg in TransferLegs(previous)) _ = ActiveTransferAccount(metadata, leg.AccountId);
        var expected = _pendingTransfers.TryGetValue(previous.Value.Id, out var pending) ? pending.ExpectedRevision : previous.Value.Revision;
        var discardedFee = expected != 0 && previous.Fee is { } newFee &&
            _pending.TryGetValue(newFee.Id, out var feeChange) && feeChange.ExpectedRevision == 0 ? newFee : null;
        if (discardedFee is not null)
            previous = previous with { Value = previous.Value with { FeeTransactionId = null }, Fee = null };
        var now = TransferNow(previous);
        var deleted = previous with
        {
            Value = previous.Value with { IsDeleted = true, ModifiedUtc = now, Revision = expected == 0 ? 1 : checked(expected + 1) },
            Debit = NextRevision(previous.Debit with { IsDeleted = true }, previous.Debit),
            Credit = NextRevision(previous.Credit with { IsDeleted = true }, previous.Credit),
            Fee = previous.Fee is { } fee ? NextRevision(fee with { IsDeleted = true }, fee) : null
        };
        return (deleted, expected, discardedFee);
    }

    public TransferDetails GetTransfer(Guid transferId)
    {
        if (IsDemo) throw new InvalidOperationException(L.Get("MainViewModel.TheDemonstrationDoesNotContainAnyActualTransfer"));
        TransferDetails details;
        if (_pendingTransfers.TryGetValue(transferId, out var pending))
        {
            var value = pending.Value;
            details = new TransferDetails(value, PendingLeg(value.DebitTransactionId), PendingLeg(value.CreditTransactionId),
                value.FeeTransactionId is { } feeId ? PendingLeg(feeId) : null);
        }
        else
        {
            var source = _source as ITransferSource ?? throw new InvalidOperationException(L.Get("MainViewModel.TheTransferLogIsNotLoggedIn"));
            details = source.ReadTransfer(transferId);
        }
        return details with
        {
            Debit = OverlayLeg(details.Debit), Credit = OverlayLeg(details.Credit),
            Fee = details.Fee is { } fee ? OverlayLeg(fee) : null
        };
    }

    TransferDetails ITransferSource.ReadTransfer(Guid id) => GetTransfer(id);

    public Guid? FindTransferId(Guid transactionId)
    {
        foreach (var change in _pendingTransfers.Values)
            if (ContainsLeg(change.Value, transactionId)) return change.Value.Id;
        return (_source as ITransferSource)?.FindTransferId(transactionId);
    }

    public void NavigateToTransferCounterpart(Guid transferId, Guid transactionId)
    {
        var details = GetTransfer(transferId);
        if (details.Value.IsDeleted || !ContainsLeg(details.Value, transactionId))
            throw new InvalidOperationException(L.Get("MainViewModel.ThisTransactionDoesNotBelongToAnActive"));
        var target = transactionId == details.Debit.Id ? details.Credit : details.Debit;
        var summary = _ledgers.TryGetValue(target.AccountId, out var ledger) ? ledger.Summary
            : throw new InvalidOperationException(L.Get("MainViewModel.TheCounterpartAccountIsMissingFromTheFile"));
        // Read the ID-anchored page before publishing any account or row selection.
        var page = ReadPage(summary.Account, 0, PendingChanges, target.Id);
        var rows = BuildRows(page);
        if (!rows.Any(row => row.Transaction.Id == target.Id))
            throw new InvalidOperationException(L.Get("MainViewModel.TheCounterpartyIsNotPresentInTheRegister"));
        if (summary.Account.IsArchived) ShowArchivedAccounts = true;
        SelectAccount(summary, page, rows);
        ApplyPage(page, rows, target.Id);
        SetLedgerError(string.Empty);
    }

    private FinancialDocument TransferContext()
    {
        if (IsDemo) throw new InvalidOperationException(L.Get("MainViewModel.ActualTransfersAreNotAvailableOnDemonstration"));
        if (!_pendingReconciliations.IsEmpty)
            throw new InvalidOperationException(L.Get("MainViewModel.FirstSaveTheReconciliationDraftWithCtrlS"));
        return CaptureDocument();
    }

    private TransferDetails EditableTransfer(Guid id, long revision, TransferDetails? known = null)
    {
        ProtectScheduledDraft(id, transfer: true);
        var details = known ?? GetTransfer(id);
        if (details.Value.IsDeleted) throw new InvalidOperationException(L.Get("MainViewModel.ThisTransferShallBeDeleted"));
        if (details.Value.Revision != revision)
            throw new InvalidOperationException(L.Get("MainViewModel.ThisTransferHasChangedOpenItsCurrentVersion"));
        if (details.HasReconciledLeg)
            throw new InvalidOperationException(L.Get("MainViewModel.ALegOfTheTransferIsCloseReopen"));
        return details;
    }

    private static Account ActiveTransferAccount(FinancialDocument metadata, Guid id)
    {
        var account = metadata.Accounts.SingleOrDefault(value => value.Id == id)
            ?? throw new ArgumentException(L.Get("MainViewModel.TheTransferAccountIsMissingFromTheFile"));
        if (account.IsArchived) throw new InvalidOperationException(L.Get("MainViewModel.AnArchivedAccountCannotParticipateInATransfer"));
        return account;
    }

    private TransferDetails BuildTransfer(TransferDraft draft, FinancialDocument metadata, TransferDetails? previous)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var source = ActiveTransferAccount(metadata, draft.SourceAccountId);
        var destination = ActiveTransferAccount(metadata, draft.DestinationAccountId);
        if (previous is not null && (source.Id != previous.Debit.AccountId || destination.Id != previous.Credit.AccountId))
            throw new InvalidOperationException(L.Get("MainViewModel.TheAccountsOfATransferAreImmutableCancel"));
        if (previous?.Fee is { } oldFee && draft.FeeAccountId != oldFee.AccountId)
            throw new InvalidOperationException(L.Get("MainViewModel.TheFeeAccountIsImmutableKeepTheLine"));
        Account? feeAccount = draft.FeeAccountId is { } feeId ? ActiveTransferAccount(metadata, feeId) : null;
        if (feeAccount is null && draft.FeeAmount != 0)
            throw new ArgumentException(L.Get("MainViewModel.ChooseTheFeeAccount"), nameof(draft));
        if (feeAccount is not null && (draft.FeeAmount < 0 || previous?.Fee is null && draft.FeeAmount == 0))
            throw new ArgumentException(L.Get("MainViewModel.TheNewFeesMustBeStrictlyPositiveAn"), nameof(draft));
        var reference = draft.Reference?.Trim() ?? throw new ArgumentException(L.Get("MainViewModel.TheTransferReferenceIsInvalid"), nameof(draft));
        var notes = draft.Notes ?? throw new ArgumentException(L.Get("MainViewModel.TheTransferNotesAreInvalid"), nameof(draft));
        var crossCurrency = source.Currency.Code != destination.Currency.Code;
        var now = previous is null ? DateTimeOffset.UtcNow : TransferNow(previous);
        var catalog = new DraftCatalog(metadata);
        Transaction BuildLeg(Account account, decimal amount, TransactionDirection direction, string label, Transaction? old)
        {
            var value = catalog.Build(account, new TransactionDraft(draft.Date, amount, direction,
                reference.Length == 0 ? label : $"{label} · {reference}", Notes: notes), old);
            return old is null ? value : NextRevision(value, old);
        }
        var debit = BuildLeg(source, draft.DebitedAmount, TransactionDirection.Debit, L.Get("MainViewModel.TransferIssued"), previous?.Debit);
        var credit = BuildLeg(destination, draft.CreditedAmount, TransactionDirection.Credit, L.Get("MainViewModel.TransferReceived"), previous?.Credit);
        var fee = feeAccount is null ? null : BuildLeg(feeAccount, draft.FeeAmount, TransactionDirection.Debit, L.Get("Common.TransferFees"), previous?.Fee);
        var value = new Transfer(previous?.Value.Id ?? Guid.NewGuid(), debit.Id, credit.Id, fee?.Id, draft.Date,
            reference, notes, crossCurrency ? draft.ExchangeDate ?? draft.Date : null,
            crossCurrency ? string.IsNullOrWhiteSpace(draft.RateSource) ? L.Get("MainViewModel.AmountsSeizedByTheUser") : draft.RateSource.Trim() : null,
            previous?.Value.CreatedUtc ?? now, now, previous?.Value.Revision ?? 1,
            DeclaredRate: crossCurrency && draft.DeclaredRate is { } dr ? TransferRules.NormalizeRate(dr) : null);
        var details = new TransferDetails(value, debit, credit, fee);
        TransferRules.Validate(details, metadata);
        return details;
    }

    private void StageTransfer(FinancialDocument metadata, TransferDetails details, long expectedRevision, string historyAction,
        bool remove = false, Transaction? discardedFee = null)
    {
        var proposed = new Dictionary<Guid, TransactionChange>(_pending);
        var transfers = new Dictionary<Guid, TransferChange>(_pendingTransfers);
        AddTransferChanges(metadata, details, expectedRevision, remove, discardedFee, proposed, transfers);
        var selected = _selectedAccount ?? _ledgers[details.Debit.AccountId].Summary;
        var legs = TransferLegs(details).ToArray();
        var selectedId = !remove && !details.Value.IsDeleted
            ? legs.FirstOrDefault(leg => leg.AccountId == selected.Account.Id)?.Id : null;
        var affected = legs.Select(leg => leg.AccountId).Append(discardedFee?.AccountId ?? selected.Account.Id);
        PublishLedgerChanges(metadata, proposed, transfers, selected, affected,
            id => !remove && !details.Value.IsDeleted ? legs.FirstOrDefault(leg => leg.AccountId == id)?.Id : null, selectedId, historyAction);
    }

    private static void AddTransferChanges(FinancialDocument metadata, TransferDetails details, long expectedRevision,
        bool remove, Transaction? discardedFee, Dictionary<Guid, TransactionChange> proposed, Dictionary<Guid, TransferChange> transfers)
    {
        TransferRules.Validate(details, metadata);
        if (discardedFee is not null) proposed.Remove(discardedFee.Id);
        foreach (var leg in TransferLegs(details))
        {
            if (remove) proposed.Remove(leg.Id);
            else
            {
                var expected = proposed.TryGetValue(leg.Id, out var existing) ? existing.ExpectedRevision
                    : checked(leg.Revision - 1);
                proposed[leg.Id] = new TransactionChange(leg, expected);
            }
        }
        if (remove) transfers.Remove(details.Value.Id);
        else transfers[details.Value.Id] = new TransferChange(details.Value, expectedRevision);
    }

    private void PublishLedgerChanges(FinancialDocument metadata, Dictionary<Guid, TransactionChange> proposed,
        Dictionary<Guid, TransferChange> transfers, AccountSummary selected, IEnumerable<Guid> affected,
        Func<Guid, Guid?> anchorForAccount, Guid? selectedId, string historyAction, int? count = null, IReadOnlyList<Account>? newAccounts = null,
        IReadOnlyDictionary<Guid, Guid>? reassignments = null)
    {
        var incoming = newAccounts?.ToDictionary(account => account.Id);
        ValidateChangedInvestmentCash(metadata, proposed, transfers);
        var pending = proposed.Values.ToArray();
        var pages = new Dictionary<Guid, (LedgerPage Page, IReadOnlyList<LedgerRow> Rows)>();
        foreach (var id in affected.Append(selected.Account.Id).Distinct())
        {
            var account = incoming?.GetValueOrDefault(id) ?? _ledgers[id].Summary.Account;
            var anchor = anchorForAccount(id);
            if (id == selected.Account.Id) anchor ??= _selectedRow?.Transaction.Id;
            var page = ReadPage(account, id == selected.Account.Id ? _pageOffset : 0, pending, anchor);
            var rows = BuildRows(page, transfers, metadata);
            pages.Add(id, (page, rows));
        }
        var before = DraftHistoryStart(includeAccounts: incoming?.Count > 0);
        DraftHistoryEntry? importEntry = null;
        if (incoming is not null)
        {
            importEntry = CreateDraftEntry(before, historyAction, count, proposed, transfers, metadata,
                incoming.Count == 0 ? null : metadata.Accounts.ToArray(), reassignments);
            if (importEntry.Bytes > DraftHistoryByteLimit)
                throw new InvalidOperationException(L.Get("BankImport.UndoLimit"));
        }
        // All validation, source reads, progressive balances and P/NP totals have succeeded.
        _document = metadata;
        _pending = proposed;
        _pendingTransfers = transfers;
        if (incoming?.Count > 0)
            foreach (var account in newAccounts!) AddAccountSummary(account);
        selected = _ledgers[selected.Account.Id].Summary;
        foreach (var (id, prepared) in pages) _ledgers[id].Summary.UpdateBalance(prepared.Page.AccountBalance);
        var visible = pages[selected.Account.Id];
        SelectAccount(selected, visible.Page, visible.Rows);
        ApplyPage(visible.Page, visible.Rows, selectedId);
        SetLedgerError(string.Empty);
        if (importEntry is not null) RecordDraft(importEntry);
        else CompleteDraft(before, historyAction, count, reassignments);
        if (reassignments is { Count: > 0 })
            _attachments?.ReassignAttachments(reassignments);
        if (incoming?.Count > 0)
        {
            SynchronizePresentationCurrencies();
            NotifyVisibleAccounts();
        }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PendingChanges)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PendingTransfers)));
    }

    private Transaction PendingLeg(Guid id) => _pending.TryGetValue(id, out var change) ? change.Value
        : throw new InvalidOperationException(L.Get("MainViewModel.ALegOfTheTransferDraftIsMissing"));

    private Transaction OverlayLeg(Transaction value) => _pending.TryGetValue(value.Id, out var change) ? change.Value : value;

    private void EnsureOrdinaryTransaction(Guid id)
    {
        if (FindTransferId(id) is not null)
            throw new InvalidOperationException(L.Get("MainViewModel.ThisTransactionIsLinkedToATransferChange"));
    }

    private static bool ContainsLeg(Transfer value, Guid id) => value.DebitTransactionId == id || value.CreditTransactionId == id || value.FeeTransactionId == id;

    private static IEnumerable<Transaction> TransferLegs(TransferDetails details)
    {
        yield return details.Debit;
        yield return details.Credit;
        if (details.Fee is { } fee) yield return fee;
    }

    private static DateTimeOffset TransferNow(TransferDetails previous)
    {
        var now = DateTimeOffset.UtcNow;
        if (now < previous.Value.ModifiedUtc) now = previous.Value.ModifiedUtc;
        foreach (var leg in TransferLegs(previous)) if (now < leg.ModifiedUtc) now = leg.ModifiedUtc;
        return now;
    }

    private static IReadOnlyDictionary<Guid, Guid> BuildTransferLinks(LedgerPage page, IReadOnlyDictionary<Guid, TransferChange> transfers)
    {
        if (transfers.Count == 0) return page.TransferIds;
        var links = new Dictionary<Guid, Guid>(page.TransferIds);
        foreach (var transaction in page.Transactions)
            foreach (var change in transfers.Values)
                if (ContainsLeg(change.Value, transaction.Id))
                {
                    links[transaction.Id] = change.Value.Id;
                    break;
                }
        return links;
    }
}
