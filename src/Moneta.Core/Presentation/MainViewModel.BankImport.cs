using Moneta.Core.Imports;

namespace Moneta.Core.Presentation;

public sealed partial class MainViewModel
{
    public Account[] AccountsForBankImport(IReadOnlyList<BankImportDestination> mapping)
    {
        if (IsDemo || !_pendingReconciliations.IsEmpty)
            throw new InvalidOperationException(L.Get("BankImport.Unavailable"));
        var result = _accounts.Select(summary => summary.Account).ToDictionary(account => account.Id);
        foreach (var destination in mapping)
        {
            if (destination.AccountId == Guid.Empty) throw new ArgumentException(L.Get("BankImport.Account"));
            if (destination.NewAccount is null)
            {
                if (!result.ContainsKey(destination.AccountId)) throw new ArgumentException(L.Get("BankImport.Account"));
                continue;
            }
            if (destination.Currency is not { } currency || !CanUseNativeCurrency(currency) || result.ContainsKey(destination.AccountId))
                throw new ArgumentException(L.Get("BankImport.Account"));
            _ = ExactMoney.ToMinorUnits(destination.OpeningBalance, currency);
            var account = new Account(destination.AccountId, destination.NewAccount.Name, currency, destination.OpeningBalance);
            result.Add(account.Id, ApplyAccountProperties(account, destination.NewAccount, existing: false));
        }
        return result.Values.ToArray();
    }

    public int StageBankImport(BankImportPreview preview, IReadOnlySet<Guid> selected, IBankImportLedger? ledger = null)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (selected.Count == 0) throw new ArgumentException(L.Get("BankImport.ChooseRows"));
        var baseline = _source as IDraftHistoryBaseline;
        baseline?.ValidateDraftHistoryReference();
        // Recreate the plan against current drafts and stored identities before preparing any writes.
        var accounts = AccountsForBankImport(preview.Mapping);
        var current = BankImportPlanner.Preview(preview.Statement, preview.Mapping, accounts, PendingChanges.ToArray(), ledger, document: CaptureDocument());
        var rows = current.Rows.Where(row => selected.Contains(row.Id) && row.CanInclude).ToArray();
        var confirmed = preview.Rows.Where(row => selected.Contains(row.Id) && row.CanInclude).ToDictionary(row => row.Id);
        if (rows.Length != selected.Count || rows.Any(row => !confirmed.TryGetValue(row.Id, out var previous) ||
            previous.State != row.State || previous.Destination?.Currency != row.Destination?.Currency ||
            previous.Source.Draft != row.Source.Draft))
            throw new InvalidOperationException(L.Get("BankImport.DocumentChanged"));
        var affected = rows.Select(row => row.Destination!.Id).ToHashSet();
        var newAccounts = accounts.Where(account => affected.Contains(account.Id) && !_ledgers.ContainsKey(account.Id)).ToArray();
        var metadata = CaptureDocument();
        metadata = metadata with
        {
            Accounts = [.. metadata.Accounts, .. newAccounts],
            Currencies = metadata.Currencies.Concat(newAccounts.Select(account => account.Currency)).DistinctBy(currency => currency.Code).ToArray()
        };
        var catalog = new DraftCatalog(metadata);
        var changes = new Dictionary<Guid, TransactionChange>(_pending);
        var allocations = Allocations.ToList();
        var added = new List<Transaction>(rows.Length);
        foreach (var row in rows)
        {
            var draft = row.Source.Draft!;
            var account = row.Destination!;
            if (row.Source.Splits is { } parts)
            {
                foreach (var part in parts)
                {
                    var category = catalog.ResolveCategory(part.Category, null)!;
                    var child = catalog.ResolveCategory(part.Subcategory, category.Id);
                    allocations.Add(new(row.Id, category.Id, child?.Id, ExactMoney.ToMinorUnits(Math.Abs(part.SignedAmount), account.Currency)));
                }
                var memos = parts.Select(part => part.Memo).OfType<string>();
                draft = draft with { Notes = string.Join("\n", new[] { draft.Notes }.OfType<string>().Where(note => note.Length > 0).Concat(memos)) };
            }
            var value = catalog.Build(account, draft) with { Id = row.Id, Status = row.Source.Status };
            changes.Add(row.Id, new(value, 0));
            added.Add(value);
        }
        metadata = catalog.Capture() with { Allocations = allocations.ToArray() };
        FinancialRules.ValidateCatalog(metadata, allowLegacyFormulas: true);
        FinancialRules.ValidateTransactions(added, metadata);
        var categories = metadata.Categories.ToDictionary(category => category.Id);
        var splits = allocations.Skip(Allocations.Count).ToLookup(part => part.TransactionId);
        foreach (var value in added)
            if (splits.Contains(value.Id)) Allocation.Validate(splits[value.Id], ExactMoney.ToMinorUnits(value.Amount, value.Currency), categories);
        baseline?.ValidateDraftHistoryReference();
        var first = rows[0].Destination!;
        var target = _selectedAccount ?? new AccountSummary(first, first.OpeningBalance, _accounts.Count);
        PublishLedgerChanges(metadata, changes, _pendingTransfers, target, affected, _ => null, null,
            "BankImport.Undo", rows.Length, newAccounts);
        return rows.Length;
    }
}
