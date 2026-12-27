namespace Moneta.Core.Presentation;

public sealed partial class MainViewModel
{
    public InvestmentBook Investments => _document?.Investments ?? InvestmentBook.Empty;

    public void StageInvestments(InvestmentBook revised, Guid? createCashInAccount = null, Guid? forTrade = null)
    {
        var document = TransferContext();
        revised = revised.Freeze();
        if (Investments.ContentEquals(revised)) return;
        InvestmentRules.ValidateIdentityEdits(Investments, revised);
        var after = revised.Trades.ToDictionary(item => item.Id);
        var before = Investments.Trades.ToDictionary(item => item.Id);
        var portfolios = revised.Portfolios.ToDictionary(item => item.Id);
        foreach (var id in before.Keys.Union(after.Keys))
        {
            var old = before.GetValueOrDefault(id);
            var item = after.GetValueOrDefault(id);
            if (old == item && (item is null || Investments.Portfolios.First(p => p.Id == item.PortfolioId) == portfolios[item.PortfolioId]))
                continue;
            if (old?.LedgerId is { } oldId) InvestmentRules.ValidateEdit(old, item, InvestmentLedgerRow(oldId));
            if (item?.LedgerId is not { } ledger) continue;
            var row = InvestmentLedgerRow(ledger);
            if (old?.LedgerId != ledger) InvestmentRules.ValidateEdit(null, item, row);
            InvestmentRules.ValidateLink(item, portfolios[item.PortfolioId], row, InvestmentRole(ledger));
        }

        var codes = revised.Assets.Select(item => item.CurrencyCode).Concat(revised.Portfolios.Select(item => item.CurrencyCode))
            .Concat(revised.Trades.Select(item => item.SettlementCode).OfType<string>()).Distinct();
        var currencies = document.Currencies.Concat(codes.Select(ResolveCurrency)).DistinctBy(item => item.Code).ToArray();
        document = document with { Investments = revised, Currencies = currencies };
        new InvestmentEngine(document).ValidateHistory();
        if (createCashInAccount is { } accountId)
        {
            if (forTrade is not { } tradeId || before.ContainsKey(tradeId) || !after.TryGetValue(tradeId, out var item) ||
                item.LedgerId is not null || item.Cash is not { } cash || cash == 0 ||
                item.Kind is InvestmentKind.Deposit or InvestmentKind.Withdrawal)
                throw InvestmentRules.Invalid("Investments.LinkInvalid");
            var account = document.Accounts.Single(value => value.Id == accountId && !value.IsArchived);
            var catalog = new DraftCatalog(document);
            var value = catalog.Build(account, new(item.Date, Math.Abs(cash),
                cash > 0 ? TransactionDirection.Credit : TransactionDirection.Debit,
                L.Get("Investments.Kind." + item.Kind), Notes: item.Notes));
            var linked = item with { LedgerId = value.Id };
            InvestmentRules.ValidateLink(linked, portfolios[item.PortfolioId], value, null);
            document = catalog.Capture() with { Investments = revised with
            {
                Trades = Array.AsReadOnly(revised.Trades.Select(trade => trade.Id == tradeId ? linked : trade).ToArray())
            } };
            Stage(document, new(value, 0), value.Id, "Investments.Title");
        }
        else
        {
            var history = DraftHistoryStart();
            _document = document;
            CompleteDraft(history, "Investments.Title");
        }
        SynchronizePresentationCurrencies();
    }

    public Transaction? InvestmentLedgerRow(Guid id) =>
        _pending.TryGetValue(id, out var draft) ? draft.Value :
        (_source as IReconciliationSource)?.ReadTransactions([id]).SingleOrDefault();

    public void NavigateToInvestmentLedger(Guid id)
    {
        var target = InvestmentLedgerRow(id);
        if (target is null || target.IsDeleted || !_ledgers.TryGetValue(target.AccountId, out var ledger))
            throw InvestmentRules.Invalid("Investments.LinkInvalid");
        var page = ReadPage(ledger.Summary.Account, 0, PendingChanges, id);
        var rows = BuildRows(page);
        if (!rows.Any(item => item.Transaction.Id == id)) throw InvestmentRules.Invalid("Investments.LinkInvalid");
        if (ledger.Summary.Account.IsArchived) ShowArchivedAccounts = true;
        SelectAccount(ledger.Summary, page, rows);
        ApplyPage(page, rows, id);
    }

    private int? InvestmentRole(Guid ledger)
    {
        if (FindTransferId(ledger) is not { } id) return null;
        var transfer = GetTransfer(id);
        if (transfer.Value.IsDeleted) return null;
        return transfer.Debit.Id == ledger ? 0 : transfer.Credit.Id == ledger ? 1 : 2;
    }

    private void ValidateChangedInvestmentCash(FinancialDocument document, Dictionary<Guid, TransactionChange> changes,
        Dictionary<Guid, TransferChange> transfers)
    {
        if (document.Investments.Trades.Count == 0) return;
        var portfolios = document.Investments.Portfolios.ToDictionary(item => item.Id);
        foreach (var item in document.Investments.Trades)
        {
            if (item.LedgerId is not { } id) continue;
            var change = changes.GetValueOrDefault(id);
            var previous = _pending.GetValueOrDefault(id);
            if (previous == change) continue;
            if (change is null)
            {
                if (previous?.ExpectedRevision == 0) throw InvestmentRules.Invalid("Investments.LinkInvalid");
                continue;
            }
            var transfer = transfers.Values.Select(row => row.Value).FirstOrDefault(row => !row.IsDeleted && ContainsLeg(row, id));
            var role = transfer is null ? InvestmentRole(id) : transfer.DebitTransactionId == id ? 0 : transfer.CreditTransactionId == id ? 1 : 2;
            InvestmentRules.ValidateLink(item, portfolios[item.PortfolioId], change.Value, role);
        }
    }
}
