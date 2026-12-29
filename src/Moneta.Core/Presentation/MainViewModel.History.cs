using System.ComponentModel;

namespace Moneta.Core.Presentation;

public sealed partial class MainViewModel
{
    private const int DraftHistoryLimit = 200;
    private const long DraftHistoryByteLimit = 16 * 1024 * 1024;
    private readonly List<DraftHistoryEntry> _undo = [];
    private readonly List<DraftHistoryEntry> _redo = [];
    private string? _historyBoundary;

    public bool CanUndoDraft => _undo.Count != 0;
    public bool CanRedoDraft => _redo.Count != 0;
    public string UndoDraftDescription => DescribeHistory(_undo, "UndoRedo.UndoDescription", "UndoRedo.NoUndo");
    public string RedoDraftDescription => DescribeHistory(_redo, "UndoRedo.RedoDescription", "UndoRedo.NoRedo");
    public string DraftHistoryNotice => _historyBoundary is { } key ? L.Get(key) : string.Empty;
    public bool IsApplyingDraftHistory { get; private set; }

    public bool UndoDraft() => ReplayDraftHistory(undo: true);
    public bool RedoDraft() => ReplayDraftHistory(undo: false);
    public void DiscardDraftHistory() => SetHistoryBoundary(null);

    /// <summary>Clears in-memory undo/redo buffers without raising PropertyChanged (safe during background lock teardown).</summary>
    public void DiscardDraftHistoryQuietly()
    {
        _undo.Clear();
        _redo.Clear();
        _historyBoundary = null;
    }

    public string? CaptureDraftHistoryJson()
    {
        if (_undo.Count == 0 && _redo.Count == 0 && _historyBoundary is null) return null;
        var archive = new HistoryArchive(_undo.ToArray(), _redo.ToArray(), _historyBoundary);
        return System.Text.Json.JsonSerializer.Serialize(archive, HistoryJsonOptions);
    }

    public void RestoreDraftHistoryJson(string? json)
    {
        _undo.Clear();
        _redo.Clear();
        _historyBoundary = null;
        if (string.IsNullOrEmpty(json)) { NotifyDraftHistory(); return; }
        var archive = System.Text.Json.JsonSerializer.Deserialize<HistoryArchive>(json, HistoryJsonOptions);
        if (archive is not null)
        {
            if (archive.Undo is not null) _undo.AddRange(archive.Undo);
            if (archive.Redo is not null) _redo.AddRange(archive.Redo);
            _historyBoundary = archive.Boundary;
        }
        NotifyDraftHistory();
    }

    public void RestoreDraftState(
        FinancialDocument savedBaseline,
        FinancialDocument draftDocument,
        IReadOnlyCollection<TransactionChange> pendingChanges,
        ReconciliationBatch pendingReconciliations,
        IReadOnlyCollection<TransferChange> pendingTransfers,
        Guid? selectedAccountId,
        Guid? selectedTransactionId,
        int pageOffset,
        string? historyJson = null)
    {
        ArgumentNullException.ThrowIfNull(savedBaseline);
        ArgumentNullException.ThrowIfNull(draftDocument);
        if (IsDemo) throw new InvalidOperationException(L.Get("MainViewModel.TheDemonstrationCannotBeRecordedInADocument"));
        _savedDocument = savedBaseline;
        _document = draftDocument;
        foreach (var currency in draftDocument.Currencies) CurrencyRegistry.Register(currency);
        _pending = pendingChanges.ToDictionary(c => c.Value.Id);
        _pendingTransfers = pendingTransfers.ToDictionary(t => t.Value.Id);
        _pendingReconciliations = pendingReconciliations;
        RestoreDraftHistoryJson(historyJson);
        var pages = new Dictionary<Guid, PreparedDraftPage>();
        var overlay = _pending.Values.ToArray();
        PublishDraftAccounts(draftDocument.Accounts, pages);
        foreach (var summary in _accounts)
        {
            var visible = summary.Account.Id == selectedAccountId;
            var page = ReadPage(summary.Account, visible ? Math.Max(0, pageOffset) : 0, overlay, visible ? selectedTransactionId : null);
            summary.UpdateBalance(page.AccountBalance);
            if (visible) pages[summary.Account.Id] = new(page, BuildRows(page, _pendingTransfers, draftDocument));
        }
        var targetAccount = (selectedAccountId is { } id && _ledgers.TryGetValue(id, out var entry) ? entry.Summary : null)
            ?? VisibleAccounts.FirstOrDefault();
        if (targetAccount is not null)
        {
            var prepared = pages.GetValueOrDefault(targetAccount.Account.Id);
            if (ReferenceEquals(targetAccount, _selectedAccount) && prepared?.Rows is { } rows)
                ApplyPage(prepared.Page, rows, selectedTransactionId);
            else
                SelectAccount(targetAccount, prepared?.Page, prepared?.Rows);
            if (selectedTransactionId is { } txId)
                SelectedRow = Rows.FirstOrDefault(r => r.Transaction.Id == txId);
        }
        SynchronizePresentationCurrencies();
        RefreshDraftDirty();
        NotifyVisibleAccounts();
        PropertyChanged?.Invoke(this, new(nameof(PendingChanges)));
        PropertyChanged?.Invoke(this, new(nameof(PendingTransfers)));
        PropertyChanged?.Invoke(this, AccountChanged);
        PropertyChanged?.Invoke(this, StatusChanged);
        NotifySchedules();
        NotifyReconciliationChanged();
    }

    private static readonly System.Text.Json.JsonSerializerOptions HistoryJsonOptions = new()
    {
        IncludeFields = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    private sealed record HistoryArchive(DraftHistoryEntry[] Undo, DraftHistoryEntry[] Redo, string? Boundary);

    public bool DraftHistoryChangesAccountCurrencyOrRemovesAccount(bool undo, Predicate<Guid> hasUnvalidatedInput)
    {
        var entries = undo ? _undo : _redo;
        if (entries.Count == 0 || entries[^1].Accounts is not { } accounts) return false;
        var source = undo ? accounts.After : accounts.Before;
        var target = undo ? accounts.Before : accounts.After;
        return source.Any(account => hasUnvalidatedInput(account.Id) &&
            target.FirstOrDefault(next => next.Id == account.Id)?.Currency != account.Currency);
    }

    private string DescribeHistory(List<DraftHistoryEntry> entries, string template, string unavailable)
    {
        if (entries.Count == 0) return _historyBoundary is { } key ? L.Get(key) : L.Get(unavailable);
        var entry = entries[^1];
        var action = entry.Count is { } count ? L.Format(entry.Action, count) : L.Get(entry.Action);
        return L.Format(template, action);
    }

    private DraftHistoryPoint DraftHistoryStart(bool includeAccounts = false) => new(_document!, _pending, _pendingTransfers,
        includeAccounts ? _accounts.Select(summary => summary.Account).ToArray() : null);

    private void CompleteDraft(DraftHistoryPoint before, string action, int? count = null,
        IReadOnlyDictionary<Guid, Guid>? reassignments = null)
    {
        RecordDraft(CreateDraftEntry(before, action, count, _pending, _pendingTransfers, _document!,
            before.Accounts is null ? null : _accounts.Select(x => x.Account).ToArray(), reassignments));
    }

    private static DraftHistoryEntry CreateDraftEntry(DraftHistoryPoint before, string action, int? count,
        Dictionary<Guid, TransactionChange> transactions, Dictionary<Guid, TransferChange> transfers,
        FinancialDocument document, Account[]? accounts, IReadOnlyDictionary<Guid, Guid>? reassignments = null) =>
        new(action, count, DraftMapChange<TransactionChange>.Compare(before.Transactions, transactions),
            DraftMapChange<TransferChange>.Compare(before.Transfers, transfers),
            accounts is null ? null : DraftListChange<Account>.Compare(before.Accounts!, accounts),
            DraftMetadataChange.Compare(before.Document, document),
            reassignments is { Count: > 0 } ? reassignments.Select(kv => new DraftReassignment(kv.Key, kv.Value)).ToArray() : null);

    private void RecordDraft(DraftHistoryEntry entry)
    {
        if (entry.IsEmpty) return;
        _redo.Clear();
        if (entry.Bytes > DraftHistoryByteLimit)
        {
            _undo.Clear();
            _historyBoundary = "UndoRedo.Oversized";
        }
        else
        {
            _undo.Add(entry);
            var size = _undo.Sum(item => item.Bytes);
            while (_undo.Count > DraftHistoryLimit || size > DraftHistoryByteLimit)
            {
                size -= _undo[0].Bytes;
                _undo.RemoveAt(0);
                _historyBoundary = "UndoRedo.OlderEntries";
            }
        }
        RefreshDraftDirty();
        NotifyDraftHistory();
    }

    private void SetHistoryBoundary(string? reason)
    {
        _undo.Clear();
        _redo.Clear();
        _historyBoundary = reason;
        NotifyDraftHistory();
    }

    private void RefreshDraftDirty()
    {
        var saved = _savedDocument!;
        var current = _document!;
        var dirty = _pending.Count != 0 || _pendingTransfers.Count != 0 || !_pendingReconciliations.IsEmpty ||
            !_accounts.Select(summary => summary.Account).SequenceEqual(saved.Accounts) ||
            !FinancialCurrencies().SequenceEqual(saved.Currencies) ||
            !current.Categories.SequenceEqual(saved.Categories) || !current.Payees.SequenceEqual(saved.Payees) ||
            !current.PaymentMethods.SequenceEqual(saved.PaymentMethods) ||
            !current.ExtraFieldDefinitions.SequenceEqual(saved.ExtraFieldDefinitions) ||
            !current.Investments.ContentEquals(saved.Investments) ||
            !current.Schedules.SequenceEqual(saved.Schedules) || !current.ScheduleHistory.SequenceEqual(saved.ScheduleHistory) ||
            !current.Allocations.SequenceEqual(saved.Allocations) || !current.Budgets.SequenceEqual(saved.Budgets) ||
            !current.CategoryRules.SequenceEqual(saved.CategoryRules) || !current.Loans.SequenceEqual(saved.Loans) ||
            !current.FrozenReports.SequenceEqual(saved.FrozenReports);
        if (IsDirty == dirty) return;
        IsDirty = dirty;
        PropertyChanged?.Invoke(this, DirtyChanged);
        NotifyReconciliationChanged();
    }

    private void NotifyDraftHistory()
    {
        foreach (var name in new[] { nameof(CanUndoDraft), nameof(CanRedoDraft), nameof(UndoDraftDescription),
                     nameof(RedoDraftDescription), nameof(DraftHistoryNotice) })
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private bool ReplayDraftHistory(bool undo)
    {
        var source = undo ? _undo : _redo;
        if (source.Count == 0 || IsApplyingDraftHistory) return false;
        var entry = source[^1];
        var target = undo ? _redo : _undo;
        // All reads, projections and checked arithmetic happen before publishing or moving the journal entry.
        var baseline = _source as IDraftHistoryBaseline;
        baseline?.ValidateDraftHistoryReference();

        Dictionary<Guid, Guid>? reassignmentMap = null;
        if (entry.ReassignedIds is { Length: > 0 } list)
        {
            reassignmentMap = new Dictionary<Guid, Guid>(list.Length);
            foreach (var pair in list)
                reassignmentMap[undo ? pair.ToId : pair.FromId] = undo ? pair.FromId : pair.ToId;
        }

        if (_attachments is not null && entry.Transactions.Length != 0)
        {
            foreach (var change in entry.Transactions)
            {
                var beforeChange = undo ? change.After : change.Before;
                var afterChange = undo ? change.Before : change.After;
                var removedOrDeleted = afterChange is { Value.IsDeleted: true } ||
                    (afterChange is null && beforeChange is { ExpectedRevision: 0 });
                if (removedOrDeleted && (reassignmentMap is null || !reassignmentMap.ContainsKey(change.Id)) &&
                    _attachments.GetAttachmentCount(change.Id) > 0)
                    throw new InvalidOperationException(L.Get("Attachments.DeleteBlockedMessage"));
            }
        }

        var prepared = PrepareDraftReplay(entry, undo);
        baseline?.ValidateDraftHistoryReference();

        IsApplyingDraftHistory = true;
        try
        {
            PublishDraftReplay(entry, prepared);
            if (reassignmentMap is { Count: > 0 })
                _attachments?.ReassignAttachments(reassignmentMap);
            SynchronizePresentationCurrencies();
            source.RemoveAt(source.Count - 1);
            target.Add(entry);
            RefreshDraftDirty();
        }
        finally { IsApplyingDraftHistory = false; }
        NotifyDraftHistory();
        return true;
    }

    private DraftReplay PrepareDraftReplay(DraftHistoryEntry entry, bool undo)
    {
        var transactions = entry.Transactions.Length == 0 ? _pending : new Dictionary<Guid, TransactionChange>(_pending);
        var transfers = entry.Transfers.Length == 0 ? _pendingTransfers : new Dictionary<Guid, TransferChange>(_pendingTransfers);
        foreach (var change in entry.Transactions) change.Apply(transactions, undo);
        foreach (var change in entry.Transfers) change.Apply(transfers, undo);
        var accounts = _accounts.Select(summary => summary.Account).ToArray();
        var desired = entry.Accounts?.Apply(accounts, undo) ?? accounts;
        var lookup = desired.ToDictionary(account => account.Id);
        var document = entry.Metadata.Apply(_document!, undo) with { Accounts = desired };
        document = document with { Currencies = FinancialCurrencies(desired, document.Budgets, document.Investments) };
        if (entry.Metadata.ChangesCatalog) FinancialRules.ValidateCatalog(document, allowLegacyFormulas: true);
        if (entry.Metadata.Investments is not null) new InvestmentEngine(document).ValidateHistory();
        if (entry.Transactions.Length != 0)
            FinancialRules.ValidateTransactions(entry.Transactions.Select(change => transactions.GetValueOrDefault(change.Id))
                .OfType<TransactionChange>().Select(change => change.Value), document);
        foreach (var change in entry.Transfers)
            if (transfers.TryGetValue(change.Id, out var draft))
            {
                var value = draft.Value;
                TransferRules.Validate(new(value, transactions[value.DebitTransactionId].Value,
                    transactions[value.CreditTransactionId].Value,
                    value.FeeTransactionId is { } fee ? transactions[fee].Value : null), document);
            }

        var current = _selectedAccount?.Account;
        var selected = current is not null && lookup.TryGetValue(current.Id, out var keep) && (_showArchivedAccounts || !keep.IsArchived)
            ? keep : desired.FirstOrDefault(account => _showArchivedAccounts || !account.IsArchived);
        var anchor = selected?.Id == current?.Id ? _selectedRow?.Transaction.Id : null;
        var affected = entry.Transactions.SelectMany(change => new[] { change.Before?.Value.AccountId, change.After?.Value.AccountId })
            .OfType<Guid>().ToHashSet();
        if (entry.Accounts is not null)
        {
            foreach (var previous in accounts)
                if (lookup.TryGetValue(previous.Id, out var next) &&
                    (previous.Currency != next.Currency || previous.OpeningBalance != next.OpeningBalance))
                    affected.Add(next.Id);
        }
        if (selected is not null && selected.Id != current?.Id) affected.Add(selected.Id);
        var pages = new Dictionary<Guid, PreparedDraftPage>();
        if (affected.Count != 0)
        {
            var overlay = transactions.Values.ToArray();
            foreach (var id in affected)
            {
                if (!lookup.TryGetValue(id, out var account)) continue;
                var visible = id == selected?.Id && id == current?.Id;
                var page = ReadPage(account, visible ? _pageOffset : 0, overlay, visible ? anchor : null);
                pages.Add(id, new(page, id == selected?.Id ? BuildRows(page, transfers, document) : null));
            }
        }
        return new(document, transactions, transfers, selected, anchor, pages);
    }

    private void PublishDraftReplay(DraftHistoryEntry entry, DraftReplay replay)
    {
        var native = IsNativeDisplay;
        _document = replay.Document;
        _pending = replay.Transactions;
        _pendingTransfers = replay.Transfers;
        if (entry.Accounts is not null)
            PublishDraftAccounts(replay.Document.Accounts, replay.Pages);
        foreach (var (id, prepared) in replay.Pages)
            _ledgers[id].Summary.UpdateBalance(prepared.Page.AccountBalance);

        var selected = replay.Selected is { } account ? _ledgers[account.Id].Summary : null;
        if (!ReferenceEquals(selected, _selectedAccount))
        {
            var prepared = selected is null ? null : replay.Pages.GetValueOrDefault(selected.Account.Id);
            SelectAccount(selected, prepared?.Page, prepared?.Rows);
        }
        else if (selected is not null && replay.Pages.TryGetValue(selected.Account.Id, out var prepared))
        {
            if (native) _displayCurrency = selected.Account.Currency;
            ApplyPage(prepared.Page, prepared.Rows!, replay.Anchor);
        }

        if (entry.Accounts is not null)
        {
            NotifyVisibleAccounts();
            PropertyChanged?.Invoke(this, AccountChanged);
            PropertyChanged?.Invoke(this, StatusChanged);
        }
        if (replay.Pages.Count != 0) SetLedgerError(string.Empty);
        if (entry.Transactions.Length != 0) PropertyChanged?.Invoke(this, new(nameof(PendingChanges)));
        if (entry.Transfers.Length != 0) PropertyChanged?.Invoke(this, new(nameof(PendingTransfers)));
        if (entry.Metadata.ChangesCatalog)
            foreach (var property in new[] { nameof(Categories), nameof(Payees), nameof(PaymentMethods), nameof(ExtraFieldDefinitions) })
                PropertyChanged?.Invoke(this, new(property));
        if (entry.Metadata.Schedules is not null || entry.Metadata.Decisions is not null) NotifySchedules();
        if (entry.Metadata.Budgets is not null) PropertyChanged?.Invoke(this, new(nameof(Budgets)));
        if (entry.Metadata.Rules is not null) PropertyChanged?.Invoke(this, new(nameof(CategoryRules)));
        if (entry.Metadata.Loans is not null) PropertyChanged?.Invoke(this, new(nameof(Loans)));
        NotifyReconciliationChanged();
    }

    private void PublishDraftAccounts(IReadOnlyList<Account> accounts, IReadOnlyDictionary<Guid, PreparedDraftPage> pages)
    {
        var ids = accounts.Select(account => account.Id).ToHashSet();
        for (var index = _accounts.Count - 1; index >= 0; index--)
        {
            var id = _accounts[index].Account.Id;
            if (ids.Contains(id)) continue;
            _ledgers.Remove(id);
            _accounts.RemoveAt(index);
        }
        for (var index = 0; index < accounts.Count; index++)
        {
            var account = accounts[index];
            if (!_ledgers.TryGetValue(account.Id, out var ledger))
            {
                var summary = new AccountSummary(account, pages.GetValueOrDefault(account.Id)?.Page.AccountBalance ?? account.OpeningBalance, index);
                _ledgers.Add(account.Id, new(summary, []));
                _accounts.Insert(index, summary);
                continue;
            }
            if (ledger.Summary.Account != account) ledger.Summary.UpdateAccount(account);
            if (!ReferenceEquals(_accounts[index], ledger.Summary)) _accounts.Move(_accounts.IndexOf(ledger.Summary), index);
            ledger.Summary.UpdateOrdinal(index);
        }
    }

    private sealed record DraftHistoryPoint(FinancialDocument Document, Dictionary<Guid, TransactionChange> Transactions,
        Dictionary<Guid, TransferChange> Transfers, Account[]? Accounts);

    private sealed record DraftReplay(FinancialDocument Document, Dictionary<Guid, TransactionChange> Transactions,
        Dictionary<Guid, TransferChange> Transfers, Account? Selected, Guid? Anchor, Dictionary<Guid, PreparedDraftPage> Pages);

    private sealed record PreparedDraftPage(LedgerPage Page, IReadOnlyList<LedgerRow>? Rows);

    private sealed record DraftReassignment(Guid FromId, Guid ToId);

    private sealed record DraftHistoryEntry(string Action, int? Count, DraftMapChange<TransactionChange>[] Transactions,
        DraftMapChange<TransferChange>[] Transfers, DraftListChange<Account>? Accounts, DraftMetadataChange Metadata,
        DraftReassignment[]? ReassignedIds = null)
    {
        internal bool IsEmpty => Transactions.Length == 0 && Transfers.Length == 0 && Accounts is null && Metadata.IsEmpty;
        internal long Bytes { get; } = 256 +
            Transactions.Sum(change => 96 + TransactionBytes(change.Before?.Value) + TransactionBytes(change.After?.Value)) +
            Transfers.Sum(change => 96 + TransferBytes(change.Before?.Value) + TransferBytes(change.After?.Value)) +
            (Accounts?.Estimate(account => 384 + TextBytes(account.Name, account.Type, account.Notes,
                account.BankName, account.BankReference, account.Holder, account.Coordinates?.Iban, account.Coordinates?.Bic,
                account.Coordinates?.NationalAccount, account.Coordinates?.BankCode, account.Coordinates?.BranchCode,
                account.Coordinates?.RibKey, account.Coordinates?.BankAddress, account.Coordinates?.NationalIdentifier)) ?? 0) + Metadata.Bytes;
    }

    private static long TransactionBytes(Transaction? value) => value is null ? 0 :
        640 + TextBytes(value.Label, value.Details, value.Payee.Name, value.Category.Name, value.Category.Subcategory,
            value.PaymentMode, value.Valuation?.Source, value.ExtraValues);

    private static long TransferBytes(Transfer? value) => value is null ? 0 :
        320 + TextBytes(value.Reference, value.Notes, value.RateSource);

    private static long TextBytes(params string?[] values) => values.Sum(text => text is null ? 0L : 32 + 2L * text.Length);

    private sealed record DraftMetadataChange(DraftListChange<LedgerCategory>? Categories, DraftListChange<LedgerPayee>? Payees,
        DraftListChange<PaymentMethod>? Methods, DraftListChange<SchedulePlan>? Schedules,
        DraftListChange<ScheduleDecision>? Decisions, DraftListChange<BudgetPlan>? Budgets, DraftListChange<Allocation>? Allocations,
        DraftListChange<CategoryRule>? Rules, DraftListChange<LoanTerms>? Loans, DraftListChange<ExtraFieldDefinition>? ExtraDefinitions = null,
        InvestmentHistoryChange? Investments = null)
    {
        internal bool ChangesCatalog => Categories is not null || Payees is not null || Methods is not null || ExtraDefinitions is not null;
        internal bool IsEmpty => !ChangesCatalog && Schedules is null && Decisions is null && Budgets is null && Allocations is null && Rules is null && Loans is null && Investments is null;
        internal long Bytes => (Allocations?.Estimate(_ => 112) ?? 0) + (Categories?.Estimate(item => 128 + TextBytes(item.Name)) ?? 0) +
            (Payees?.Estimate(item => 128 + TextBytes(item.Name)) ?? 0) + (Methods?.Estimate(item => 128 + TextBytes(item.Name)) ?? 0) +
            (Schedules?.Estimate(item => 256 + TermsBytes(item.Terms) + TextBytes(item.TemplateExtraValues)) ?? 0) +
            (Decisions?.Estimate(item => 320 + TermsBytes(item.Terms) + TextBytes(item.RateSource)) ?? 0) +
            (Budgets?.Estimate(item => 256 + TextBytes(item.Name) + 16L * (item.Accounts.Count + (long)item.Categories.Count)) ?? 0) +
            (Rules?.Estimate(item => 256 + TextBytes(item.Name, item.Conditions.PayeeValue, item.Conditions.LabelValue, item.Conditions.MethodValue)) ?? 0) +
            (Loans?.Estimate(item => 256 + TextBytes(item.Name, item.Notes)) ?? 0) +
            (ExtraDefinitions?.Estimate(item => 128 + TextBytes(item.Name, item.Formula)) ?? 0) + (Investments?.Bytes ?? 0);

        private static long TermsBytes(ScheduleTerms terms) =>
            TextBytes(terms.Label, terms.Notes, terms.Payee, terms.Category, terms.Subcategory, terms.Method);

        internal static DraftMetadataChange Compare(FinancialDocument before, FinancialDocument after) => new(
            DraftListChange<LedgerCategory>.Compare(before.Categories, after.Categories),
            DraftListChange<LedgerPayee>.Compare(before.Payees, after.Payees),
            DraftListChange<PaymentMethod>.Compare(before.PaymentMethods, after.PaymentMethods),
            DraftListChange<SchedulePlan>.Compare(before.Schedules, after.Schedules),
            DraftListChange<ScheduleDecision>.Compare(before.ScheduleHistory, after.ScheduleHistory),
            DraftListChange<BudgetPlan>.Compare(before.Budgets, after.Budgets),
            DraftListChange<Allocation>.Compare(before.Allocations, after.Allocations),
            DraftListChange<CategoryRule>.Compare(before.CategoryRules, after.CategoryRules),
            DraftListChange<LoanTerms>.Compare(before.Loans, after.Loans),
            DraftListChange<ExtraFieldDefinition>.Compare(before.ExtraFieldDefinitions, after.ExtraFieldDefinitions),
            InvestmentHistoryChange.Compare(before.Investments, after.Investments));

        internal FinancialDocument Apply(FinancialDocument source, bool undo) => source with
        {
            Categories = Categories?.Apply(source.Categories, undo) ?? source.Categories,
            Payees = Payees?.Apply(source.Payees, undo) ?? source.Payees,
            PaymentMethods = Methods?.Apply(source.PaymentMethods, undo) ?? source.PaymentMethods,
            Schedules = Schedules?.Apply(source.Schedules, undo) ?? source.Schedules,
            ScheduleHistory = Decisions?.Apply(source.ScheduleHistory, undo) ?? source.ScheduleHistory,
            Allocations = Allocations?.Apply(source.Allocations, undo) ?? source.Allocations,
            Budgets = Budgets?.Apply(source.Budgets, undo) ?? source.Budgets,
            CategoryRules = Rules?.Apply(source.CategoryRules, undo) ?? source.CategoryRules,
            Loans = Loans?.Apply(source.Loans, undo) ?? source.Loans,
            ExtraFieldDefinitions = ExtraDefinitions?.Apply(source.ExtraFieldDefinitions, undo) ?? source.ExtraFieldDefinitions,
            Investments = Investments?.Apply(source.Investments, undo) ?? source.Investments
        };
    }

    private sealed record InvestmentHistoryChange(DraftListChange<InvestmentPortfolio>? Portfolios,
        DraftListChange<InvestmentAsset>? Assets, DraftListChange<InvestmentTrade>? Trades, DraftListChange<InvestmentQuote>? Quotes)
    {
        internal long Bytes => (Portfolios?.Estimate(item => 160 + TextBytes(item.Name)) ?? 0) +
            (Assets?.Estimate(item => 240 + TextBytes(item.Name, item.Symbol, item.Notes, item.QuoteSource)) ?? 0) +
            (Trades?.Estimate(item => 384 + TextBytes(item.Notes, item.RateSource)) ?? 0) +
            (Quotes?.Estimate(item => 192 + TextBytes(item.Source)) ?? 0);

        internal static InvestmentHistoryChange? Compare(InvestmentBook before, InvestmentBook after) =>
            before.ContentEquals(after) ? null : new(
                DraftListChange<InvestmentPortfolio>.Compare(before.Portfolios, after.Portfolios),
                DraftListChange<InvestmentAsset>.Compare(before.Assets, after.Assets),
                DraftListChange<InvestmentTrade>.Compare(before.Trades, after.Trades),
                DraftListChange<InvestmentQuote>.Compare(before.Quotes, after.Quotes));

        internal InvestmentBook Apply(InvestmentBook source, bool undo) => new(
            Portfolios?.Apply(source.Portfolios, undo) ?? source.Portfolios,
            Assets?.Apply(source.Assets, undo) ?? source.Assets,
            Trades?.Apply(source.Trades, undo) ?? source.Trades,
            Quotes?.Apply(source.Quotes, undo) ?? source.Quotes);
    }
}
