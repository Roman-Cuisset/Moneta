using System.Text.Json.Serialization;

namespace Moneta.Core;

public enum InvestmentAssetKind { Stock, Etf, Fund, Bond, PreciousMetal, Crypto, Other }
public enum InvestmentCostMethod { Fifo, WeightedAverage }
public enum InvestmentKind { Buy, Sell, Dividend, Coupon, Income, Fee, Deposit, Withdrawal, Transfer, Split, Opening }

public sealed record InvestmentPortfolio(Guid Id, string Name, string CurrencyCode, InvestmentCostMethod CostMethod,
    bool IncludeInNetWorth, Guid? CashAccountId = null);

public sealed record InvestmentAsset(Guid Id, string Name, string Symbol, InvestmentAssetKind Kind, string CurrencyCode,
    int QuantityDecimals, string? Isin = null, string? Exchange = null, string? QuoteSource = null, string? Notes = null);

public sealed record InvestmentTrade(Guid Id, long Sequence, Guid PortfolioId, DateOnly Date, InvestmentKind Kind,
    Guid? AssetId = null, decimal Quantity = 0, decimal UnitPrice = 0, decimal Gross = 0, decimal Fee = 0,
    string? SettlementCode = null, decimal? SettlementPerQuote = null, decimal? ReferencePerSettlement = null,
    Guid? LedgerId = null, Guid? TargetPortfolioId = null, int SplitNumerator = 0, int SplitDenominator = 0,
    string? Notes = null, string? RateSource = null)
{
    [JsonIgnore]
    public decimal? Cash => Kind switch
    {
        InvestmentKind.Buy => -(Gross + Fee),
        InvestmentKind.Sell or InvestmentKind.Dividend or InvestmentKind.Coupon or InvestmentKind.Income => Gross - Fee,
        InvestmentKind.Split when Gross > 0 => Gross - Fee,
        InvestmentKind.Fee => -Fee,
        InvestmentKind.Deposit => Gross,
        InvestmentKind.Withdrawal => -Gross,
        _ => null
    };
}

public sealed record InvestmentQuote(Guid Id, Guid AssetId, DateOnly Date, decimal Price, string Source,
    DateTimeOffset? ObservedAt = null, DateTimeOffset? RetrievedAt = null);

public sealed record InvestmentBook(IReadOnlyList<InvestmentPortfolio> Portfolios, IReadOnlyList<InvestmentAsset> Assets,
    IReadOnlyList<InvestmentTrade> Trades, IReadOnlyList<InvestmentQuote> Quotes)
{
    public static InvestmentBook Empty { get; } = new([], [], [], []);

    public InvestmentBook Freeze() => new(
        Array.AsReadOnly(Portfolios.OrderBy(item => item.Id).ToArray()),
        Array.AsReadOnly(Assets.OrderBy(item => item.Id).ToArray()),
        Array.AsReadOnly(Trades.OrderBy(item => item.Sequence).ToArray()),
        Array.AsReadOnly(Quotes.OrderBy(item => item.Id).ToArray()));

    public bool ContentEquals(InvestmentBook other) => ReferenceEquals(this, other) ||
        Portfolios.SequenceEqual(other.Portfolios) && Assets.SequenceEqual(other.Assets) &&
        Trades.SequenceEqual(other.Trades) && Quotes.SequenceEqual(other.Quotes);
}

public sealed record InvestmentPosition(Guid PortfolioId, InvestmentAsset Asset, decimal Quantity, decimal Cost,
    decimal QuoteCurrencyCost, InvestmentQuote? Quote, decimal? NativeValue, decimal Realized, decimal Income, decimal Fees)
{
    public decimal AveragePrice => QuoteCurrencyCost / Quantity;
}

public sealed record InvestmentActivity(decimal Realized, decimal Income, decimal Fees, decimal StandaloneFees,
    decimal Deposits, decimal Withdrawals)
{
    public decimal Result => Realized + Income - StandaloneFees;
}

public sealed record InvestmentSnapshot(DateOnly Date, IReadOnlyList<InvestmentPosition> Positions,
    IReadOnlyDictionary<Guid, InvestmentActivity> Activity);

public static class InvestmentRules
{
    public static bool IsCapitalTrade(InvestmentKind kind) => kind is InvestmentKind.Buy or InvestmentKind.Sell;

    public static bool IsCapitalSettlement(InvestmentTrade trade) =>
        IsCapitalTrade(trade.Kind) || (trade.Kind == InvestmentKind.Split && trade.Gross > 0);

    public static decimal Round(decimal amount, Currency currency) =>
        decimal.Round(amount, currency.DecimalPlaces, MidpointRounding.ToEven);

    public static decimal TradeGross(decimal quantity, decimal price, decimal rate, Currency settlement) =>
        RateConverter.RoundProduct(quantity, price, rate, settlement.DecimalPlaces);

    public static void ValidateLink(InvestmentTrade item, InvestmentPortfolio portfolio, Transaction? row, int? transferRole)
    {
        var cash = item.Cash;
        var cashTransfer = item.Kind is InvestmentKind.Deposit or InvestmentKind.Withdrawal;
        if (cash is null || cash == 0 || row is null || row.IsDeleted || row.Date != item.Date ||
            row.Currency.Code != item.SettlementCode ||
            (row.Direction == TransactionDirection.Credit ? row.Amount : -row.Amount) != cash ||
            (cashTransfer
                ? portfolio.CashAccountId != row.AccountId || transferRole != (item.Kind == InvestmentKind.Deposit ? 1 : 0)
                : transferRole is not null || portfolio.CashAccountId is { } account && account != row.AccountId))
            throw Invalid("Investments.LinkInvalid");
    }

    public static void ValidateEdit(InvestmentTrade? before, InvestmentTrade? after, Transaction? ledgerBefore)
    {
        if (ledgerBefore?.Status == ReconciliationStatus.Reconciled &&
            (before is null || after is null || before with { Notes = after.Notes } != after))
            throw Invalid("Investments.Reconciled");
    }

    public static void ValidateIdentityEdits(InvestmentBook before, InvestmentBook after)
    {
        var beforeAssets = before.Assets.ToDictionary(item => item.Id);
        var beforePortfolios = before.Portfolios.ToDictionary(item => item.Id);
        var usedAssets = before.Trades.Where(item => item.AssetId.HasValue).Select(item => item.AssetId!.Value)
            .Concat(before.Quotes.Select(item => item.AssetId)).ToHashSet();
        var usedPortfolios = before.Trades.Select(item => item.PortfolioId)
            .Concat(before.Trades.Where(item => item.TargetPortfolioId.HasValue).Select(item => item.TargetPortfolioId!.Value)).ToHashSet();
        if (after.Assets.Any(item => usedAssets.Contains(item.Id) && beforeAssets.TryGetValue(item.Id, out var old) &&
                (item.CurrencyCode != old.CurrencyCode || item.QuantityDecimals != old.QuantityDecimals)) ||
            after.Portfolios.Any(item => usedPortfolios.Contains(item.Id) && beforePortfolios.TryGetValue(item.Id, out var old) &&
                (item.CurrencyCode != old.CurrencyCode || item.CostMethod != old.CostMethod)))
            throw Invalid("Investments.IdentityLocked");
    }

    public static ArgumentException Invalid(string key = "Investments.Invalid") => new(L.Get(key));
}
