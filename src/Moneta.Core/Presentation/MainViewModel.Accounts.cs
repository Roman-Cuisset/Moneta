using System.ComponentModel;

namespace Moneta.Core.Presentation;

public sealed partial class MainViewModel
{
    private bool _showArchivedAccounts;

    public bool ShowArchivedAccounts
    {
        get => _showArchivedAccounts;
        set
        {
            if (value == _showArchivedAccounts) return;
            if (!value && SelectedAccount?.Account.IsArchived == true)
                SelectAccount(_accounts.FirstOrDefault(item => !item.Account.IsArchived));
            _showArchivedAccounts = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowArchivedAccounts)));
            NotifyVisibleAccounts();
        }
    }

    public IReadOnlyList<AccountSummary> VisibleAccounts =>
        _showArchivedAccounts ? Accounts : Accounts.Where(item => !item.Account.IsArchived).ToArray();

    public void EditBankCoordinates(Guid id, string? holder, string? bank, BankCoordinates? coordinates)
    {
        var summary = ManagedAccount(id);
        var account = summary.Account;
        var properties = new AccountProperties(account.Name, account.Type, account.Notes, bank, account.BankReference, holder);
        var updated = ApplyAccountProperties(account, properties, existing: true) with { Coordinates = BankCoordinates.Normalize(coordinates) };
        UpdateAccount(summary, updated, "UndoRedo.EditAccount");
    }

    public void EditAccount(Guid id, AccountProperties properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        var summary = ManagedAccount(id);
        UpdateAccount(summary, ApplyAccountProperties(summary.Account, properties, existing: true), "UndoRedo.EditAccount");
    }

    public void EditAccount(Guid id, AccountProperties properties, Currency currency, decimal? openingBalance)
    {
        ArgumentNullException.ThrowIfNull(properties);
        ArgumentNullException.ThrowIfNull(currency);
        var summary = ManagedAccount(id);
        var account = summary.Account;
        if (!CanUseNativeCurrency(currency, account.Currency))
            throw new ArgumentException(L.Get("MainViewModel.ChooseACurrencyFromTheRepository"), nameof(currency));
        var currencyChanged = currency != account.Currency;
        if (currencyChanged && openingBalance is null)
            throw new ArgumentException(L.Get("AccountManagement.ExplicitOpening"), nameof(openingBalance));
        var amount = openingBalance ?? account.OpeningBalance;
        if (!currencyChanged && amount == account.OpeningBalance)
        {
            EditAccount(id, properties);
            return;
        }
        if (account.IsArchived)
            throw new InvalidOperationException(L.Get("AccountManagement.ReactivateToEdit"));
        _ = ExactMoney.ToMinorUnits(amount, currency);
        var usage = DescribeAccount(id);
        if ((currencyChanged ? usage.CurrencyBlocker : usage.OpeningBlocker) is { } blocked)
            throw new InvalidOperationException(blocked);

        var updated = ApplyAccountProperties(account, properties, existing: true).WithOpening(currency, amount);
        var selected = ReferenceEquals(summary, SelectedAccount);
        var anchor = selected ? SelectedRow?.Transaction.Id : null;
        var page = ReadPage(updated, selected ? _pageOffset : 0, PendingChanges, anchor);
        var rows = selected ? BuildRows(page) : null;
        // Validate the full financial projection before publishing properties or the new balance.
        if (selected && currencyChanged && IsNativeDisplay) _displayCurrency = currency;
        UpdateAccount(summary, updated, currencyChanged ? "UndoRedo.ChangeCurrency" : "UndoRedo.ChangeOpening", page, rows, anchor);
    }

    public AccountUsage DescribeAccount(Guid id)
    {
        var account = ManagedAccount(id).Account;
        var original = SavedAccount(id);
        var history = original is not null && _source is IAccountHistorySource source ? source.ReadAccountHistory(id) : new AccountHistory();
        var schedules = Schedules.Concat(_savedDocument?.Schedules ?? []).Where(plan => plan.Terms.Uses(id)).Select(plan => plan.Id)
            .Concat(ScheduleHistory.Where(item => item.Terms.Uses(id)).Select(item => item.PlanId)).Distinct().Count();
        var frozen = (_savedDocument?.FrozenAccountUses?.GetValueOrDefault(id) ?? 0) +
            FrozenReports.Count(report => report.DraftPayload is { } payload && report.Reproduce(payload).Criteria.Accounts.Contains(id));
        var portfolios = Investments.Portfolios.Count(p => p.CashAccountId == id);
        var savedPortfolio = _savedDocument?.Investments.Portfolios.Any(p => p.CashAccountId == id) == true;
        var loans = Loans.Count(l => l.DebtAccountId == id || l.PaymentAccountId == id);
        var savedLoan = _savedDocument?.Loans.Any(l => l.DebtAccountId == id || l.PaymentAccountId == id) == true;
        var rules = CategoryRules.Count(r => r.Conditions.AccountIds?.Contains(id) == true);
        var savedRule = _savedDocument?.CategoryRules.Any(r => r.Conditions.AccountIds?.Contains(id) == true) == true;
        return new(history, _pending.Values.Count(change => change.Value.AccountId == id), schedules,
            CountAccountActiveSchedules(id), Budgets.Count(plan => plan.Accounts.Contains(id)), frozen,
            HasReconciliationDraft(id), original is not null && _source is not IAccountHistorySource,
            _savedDocument?.Budgets.Any(budget => budget.Accounts.Contains(id)) == true, account.OpeningBalance, original?.OpeningBalance ?? 0,
            portfolios, loans, rules, savedPortfolio, savedLoan, savedRule);
    }

    public int CountAccountActiveSchedules(Guid id) => _document is null ? 0 : AccountUsage.CountActiveSchedules(_document, id);

    private Account? SavedAccount(Guid id) => _savedDocument?.Accounts.FirstOrDefault(account => account.Id == id);

    public void SetAccountArchived(Guid id, bool archived)
    {
        var summary = ManagedAccount(id);
        if (summary.Account.IsArchived == archived) return;
        if (archived && HasAccountDrafts(id))
            throw new InvalidOperationException(L.Get("MainViewModel.SaveDraftsFromThisAccountBeforeArchiving"));
        if (archived && ReferenceEquals(SelectedAccount, summary)) ShowArchivedAccounts = true;
        UpdateAccount(summary, summary.Account with { IsArchived = archived }, archived ? "UndoRedo.ArchiveAccount" : "UndoRedo.ReactivateAccount");
        NotifyVisibleAccounts();
    }

    public bool CanMoveAccount(Guid id, int step)
    {
        if (IsDemo || !_ledgers.TryGetValue(id, out var ledger) || step is not (-1 or 1)) return false;
        return AdjacentAccount(_accounts.IndexOf(ledger.Summary), step) >= 0;
    }

    public void MoveAccount(Guid id, int step)
    {
        var summary = ManagedAccount(id);
        if (step is not (-1 or 1)) throw new ArgumentOutOfRangeException(nameof(step));
        var previous = _accounts.IndexOf(summary);
        var target = AdjacentAccount(previous, step);
        if (target < 0) throw new InvalidOperationException(L.Get("MainViewModel.TheAccountIsAlreadyAtThisLimitOf"));
        var before = DraftHistoryStart(includeAccounts: true);
        _accounts.Move(previous, target);
        if (Math.Abs(target - previous) > 1) _accounts.Move(target - step, previous);
        _accounts[previous].UpdateOrdinal(previous);
        summary.UpdateOrdinal(target);
        CompleteDraft(before, "UndoRedo.MoveAccount");
        NotifyVisibleAccounts();
    }

    private int AdjacentAccount(int start, int step)
    {
        for (var index = start + step; index >= 0 && index < _accounts.Count; index += step)
            if (_showArchivedAccounts || !_accounts[index].Account.IsArchived) return index;
        return -1;
    }

    public void ValidateAccountDeletion(Guid id)
    {
        if (DescribeAccount(id).DeletionBlocker is { } blocked)
            throw new InvalidOperationException(blocked);
    }

    public void DeleteEmptyAccount(Guid id)
    {
        ValidateAccountDeletion(id);
        var summary = _ledgers[id].Summary;
        var before = DraftHistoryStart(includeAccounts: true);
        if (ReferenceEquals(summary, SelectedAccount))
            SelectAccount(VisibleAccounts.FirstOrDefault(item => item != summary));
        var index = _accounts.IndexOf(summary);
        _accounts.RemoveAt(index);
        _ledgers.Remove(id);
        for (; index < _accounts.Count; index++) _accounts[index].UpdateOrdinal(index);
        SynchronizePresentationCurrencies();
        CompleteDraft(before, "UndoRedo.DeleteAccount");
        NotifyVisibleAccounts();
    }

    public bool FindArchivedOperation(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (SelectedAccount is not { Account.IsArchived: true } summary || _source is not IAccountHistorySource source)
            throw new InvalidOperationException(L.Get("MainViewModel.SelectASavedArchivedAccount"));
        if (source.FindAccountOperation(summary.Account.Id, text.Trim(), SelectedRow?.Transaction.Id, NewestFirst) is not { } id)
            return false;
        var page = ReadPage(summary.Account, 0, PendingChanges, id);
        var rows = BuildRows(page);
        if (!rows.Any(row => row.Transaction.Id == id)) return false;
        ApplyPage(page, rows, id);
        return true;
    }

    private AccountSummary ManagedAccount(Guid id)
    {
        if (IsDemo || !_ledgers.TryGetValue(id, out var ledger))
            throw new InvalidOperationException(L.Get("MainViewModel.ChooseADocumentAccount"));
        return ledger.Summary;
    }

    private bool HasAccountDrafts(Guid id) => _pending.Values.Any(change => change.Value.AccountId == id) || HasReconciliationDraft(id);

    private bool HasReconciliationDraft(Guid id) => _pendingReconciliations.Sessions.Any(change => change.Value.AccountId == id) ||
        _pendingReconciliations.Events.Any(change => change.OperationBefore?.AccountId == id);

    private void UpdateAccount(AccountSummary summary, Account updated, string historyAction, LedgerPage? page = null,
        IReadOnlyList<LedgerRow>? rows = null, Guid? anchor = null)
    {
        if (updated == summary.Account) return;
        var before = DraftHistoryStart(includeAccounts: true);
        var now = DateTimeOffset.UtcNow;
        var originalCurrency = summary.Account.Currency;
        summary.UpdateAccount(updated with { ModifiedUtc = now > updated.ModifiedUtc ? now : updated.ModifiedUtc }, page?.AccountBalance);
        if (updated.Currency != originalCurrency) SynchronizePresentationCurrencies();
        if (ReferenceEquals(summary, SelectedAccount))
        {
            if (page is not null) ApplyPage(page, rows!, anchor);
            PropertyChanged?.Invoke(this, StatusChanged);
            PropertyChanged?.Invoke(this, AccountChanged);
        }
        CompleteDraft(before, historyAction);
        NotifyReconciliationChanged();
    }

    private void NotifyVisibleAccounts() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VisibleAccounts)));

    private static Account ApplyAccountProperties(Account account, AccountProperties input, bool existing)
    {
        string? Field(string? value, string? previous, int max, string label)
        {
            if (existing && value == previous) return previous;
            value = value?.Trim();
            if (value?.Length > max || value?.Contains('\0') == true)
                throw new ArgumentException(L.Format("MainViewModel.0IsLimitedTo1ValidCharacters", (label), (max)));
            return string.IsNullOrEmpty(value) ? null : value;
        }
        return account with
        {
            Name = Field(input.Name, account.Name, 120, L.Get("MainViewModel.TheNameOfTheAccount"))
                ?? throw new ArgumentException(L.Get("MainViewModel.EnterAnAccountName")),
            Type = Field(input.Type, account.Type, 80, L.Get("MainViewModel.TheGuy")),
            Notes = Field(input.Notes, account.Notes, 2000, L.Get("MainViewModel.Notes")),
            BankName = Field(input.BankName, account.BankName, 120, L.Get("MainViewModel.TheNameOfTheBank")),
            BankReference = Field(input.BankReference, account.BankReference, 120, L.Get("MainViewModel.TheBankingReference")),
            Holder = Field(input.Holder, account.Holder, 120, L.Get("MainViewModel.TheHolder"))
        };
    }
}
