namespace Moneta.Core;

public sealed record ValuedInvestmentPosition(InvestmentPosition Position, decimal? Value, decimal? FxEffect)
{
    public decimal? Unrealized => Value - Position.Cost;
    public decimal? ReturnPercent => Position.Cost > 0 ? Unrealized / Position.Cost * 100 : null;
}

public sealed record ValuedInvestmentSnapshot(DateOnly Date, IReadOnlyList<ValuedInvestmentPosition> Positions, InvestmentActivity Activity)
{
    public decimal Cost => Positions.Sum(item => item.Position.Cost);
    public decimal? Value => Positions.All(item => item.Value.HasValue) ? Positions.Sum(item => item.Value!.Value) : null;
    public decimal? Unrealized => Value - Cost;
    public decimal? Result => Unrealized + Activity.Result;
}

public sealed class InvestmentValuation(HistoricalValuation fx)
{
    public async Task<(decimal Rate, string Source)?> FindRateAsync(DateOnly date, string source, Currency target, RateProvider provider,
        CancellationToken token = default)
    {
        var result = await fx.ValueAsync(new(HistoricalUse.Conversion, date, 1, source), target, provider,
            HistoricalRateAccess.CacheOnly, token).ConfigureAwait(false);
        if (result.Proof is not { } proof) return null;
        var quote = proof.Quotation;
        return quote is null ? (1, "") : (RateConverter.ConvertQuoted(1, target with { DecimalPlaces = 16 }, quote.Source, quote.Target),
            RateRules.ProviderName(quote.Provider) + " · " + quote.EffectiveDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
    }
    public async Task<IReadOnlyList<ValuedInvestmentSnapshot>> ValuePortfolioAsync(FinancialDocument document,
        InvestmentPortfolio portfolio, IReadOnlyList<DateOnly> dates, RateProvider provider, HistoricalRateAccess access,
        CancellationToken token = default)
    {
        var currency = document.Currencies.Single(item => item.Code == portfolio.CurrencyCode);
        var history = new InvestmentEngine(document).History(dates, token);
        var positions = history.SelectMany(point => point.Positions.Where(item => item.PortfolioId == portfolio.Id)
            .Select(item => (point.Date, Position: item))).ToArray();
        var lookup = await ConvertAsync(positions, currency, provider, access, token).ConfigureAwait(false);
        var byDate = positions.ToLookup(item => item.Date);
        return history.Select(point => new ValuedInvestmentSnapshot(point.Date, byDate[point.Date].Select(item =>
        {
            var position = item.Position;
            if (position.Quote is null) return new ValuedInvestmentPosition(position, null, null);
            var result = lookup[(point.Date, position.Asset.CurrencyCode)];
            var historicalCost = result.Proof is { } proof
                ? RateConverter.ConvertQuoted(position.QuoteCurrencyCost, currency, proof.Quotation?.Source, proof.Quotation?.Target)
                : (decimal?)null;
            return new ValuedInvestmentPosition(position, MarketValue(position, currency, result), historicalCost - position.Cost);
        }).ToArray(), point.Activity.GetValueOrDefault(portfolio.Id) ?? new(0, 0, 0, 0, 0, 0))).ToArray();
    }

    public async Task<NetWorthSeries> IncludeInNetWorthAsync(FinancialDocument document, NetWorthSeries bank,
        IReadOnlyList<DateOnly> dates, Currency currency, RateProvider provider, HistoricalRateAccess access, CancellationToken token = default)
    {
        var included = document.Investments.Portfolios.Where(item => item.IncludeInNetWorth).Select(item => item.Id).ToHashSet();
        if (included.Count == 0) return bank;
        var history = new InvestmentEngine(document).History(dates, token);
        var positions = history.SelectMany(point => point.Positions.Where(item => included.Contains(item.PortfolioId))
            .Select(item => (point.Date, Position: item))).ToLookup(item => item.Date);
        var lookup = await ConvertAsync(positions.SelectMany(group => group), currency, provider, access, token).ConfigureAwait(false);
        var bankPoints = bank.Points.ToDictionary(item => item.Date);
        var points = history.Select(point =>
        {
            var bankPoint = bankPoints.GetValueOrDefault(point.Date) ??
                new(point.Date, [], 0, 0, 0, [], false, false);
            var values = positions[point.Date].Select(item =>
            {
                var position = item.Position;
                var result = position.Quote is not null ? lookup[(point.Date, position.Asset.CurrencyCode)] : null;
                return (Position: position, Result: result);
            }).ToArray();
            var missing = values.Where(item => item.Result?.Proof is null).ToArray();
            var perPortfolio = values.ToLookup(item => item.Position.PortfolioId);
            var portfolios = document.Investments.Portfolios.Where(item => included.Contains(item.Id)).OrderBy(item => item.Name)
                .Select(item =>
                {
                    var holdings = perPortfolio[item.Id];
                    return new NetWorthPortfolioPoint(item.Id, item.Name, holdings.Any(holding => holding.Result?.Proof is null)
                        ? null : holdings.Sum(holding => MarketValue(holding.Position, currency, holding.Result!)!.Value));
                }).ToArray();
            var investment = missing.Length == 0 ? portfolios.Sum(item => item.Value!.Value) : (decimal?)null;
            var missingCurrencies = bankPoint.MissingCurrencies.Concat(missing.Where(item => item.Position.Quote is not null)
                .Select(item => item.Position.Asset.CurrencyCode)).Distinct().Order().ToArray();
            return bankPoint with
            {
                Investments = investment,
                LiquidAssets = bankPoint.Assets,
                MissingInvestmentCount = missing.Length,
                Portfolios = portfolios,
                Assets = bankPoint.Assets + investment,
                NetWorth = bankPoint.NetWorth + investment,
                MissingCurrencies = missingCurrencies,
                UsesPriorQuote = bankPoint.UsesPriorQuote || values.Any(item =>
                    (item.Position.Quote is { } assetQuote && assetQuote.Date < point.Date) ||
                    (item.Result?.Proof?.Quotation is { } quote && quote.EffectiveDate < point.Date)),
                UsesFallback = bankPoint.UsesFallback || values.Any(item => item.Result?.Proof?.Quotation?.FallbackFor is not null)
            };
        }).ToArray();
        var holdsInvestments = positions.Count != 0;
        var latestBreakdown = bank.LatestCurrencyBreakdown;
        if (points.Length > 0 && positions[points[^1].Date].Any())
        {
            var latestPoint = points[^1];
            var latestPositions = positions[latestPoint.Date].ToArray();
            var currenciesByCode = document.Currencies.ToDictionary(c => c.Code, StringComparer.Ordinal);
            var bankByCode = latestPoint.Accounts.ToLookup(a => a.CurrencyCode, StringComparer.Ordinal);
            var posByCode = latestPositions.ToLookup(p => p.Position.Asset.CurrencyCode, StringComparer.Ordinal);
            var allCodes = bankByCode.Select(g => g.Key).Concat(posByCode.Select(g => g.Key))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
            var breakdown = new List<AssetCurrencyBreakdown>();
            foreach (var code in allCodes)
            {
                var bankGroup = bankByCode[code].ToArray();
                var posGroup = posByCode[code].ToArray();
                var nativeCurrency = currenciesByCode.GetValueOrDefault(code, currency);
                var posValued = posGroup.Select(p =>
                {
                    var result = p.Position.Quote is not null ? lookup[(latestPoint.Date, code)] : null;
                    var mv = result is not null ? MarketValue(p.Position, currency, result) : null;
                    return (p.Position.NativeValue, MarketValue: mv);
                }).ToArray();
                var complete = bankGroup.All(a => a.ConvertedBalance.HasValue) && posValued.All(v => v.MarketValue.HasValue);
                var nativeTotal = RateConverter.SumRounded(
                    bankGroup.Select(a => a.NativeBalance).Concat(posValued.Where(v => v.NativeValue.HasValue).Select(v => v.NativeValue!.Value)),
                    nativeCurrency);
                decimal? convertedTotal = complete
                    ? RateConverter.SumRounded(
                        bankGroup.Select(a => a.ConvertedBalance!.Value).Concat(posValued.Select(v => v.MarketValue!.Value)),
                        currency)
                    : null;
                breakdown.Add(new AssetCurrencyBreakdown(code, nativeTotal, convertedTotal, bankGroup.Length + posGroup.Length, complete));
            }
            latestBreakdown = breakdown.ToArray();
        }
        return bank with
        {
            Points = points,
            Decomposition = holdsInvestments ? null : bank.Decomposition,
            MissingCurrencies = points.SelectMany(point => point.MissingCurrencies).Distinct().Order().ToArray(),
            LatestCurrencyBreakdown = latestBreakdown
        };
    }

    private static decimal? MarketValue(InvestmentPosition position, Currency currency, HistoricalResult result) =>
        result.Proof is not { } proof ? null : RateConverter.ConvertQuotedProduct(position.Quantity, position.Quote!.Price, currency,
            proof.Quotation?.Source, proof.Quotation?.Target);

    private async Task<Dictionary<(DateOnly, string), HistoricalResult>> ConvertAsync(
        IEnumerable<(DateOnly Date, InvestmentPosition Position)> positions, Currency currency,
        RateProvider provider, HistoricalRateAccess access, CancellationToken token)
    {
        var inputs = positions.Where(entry => entry.Position.Quote is not null)
            .Select(entry => new HistoricalInput(HistoricalUse.Conversion, entry.Date, 1, entry.Position.Asset.CurrencyCode)).Distinct();
        var results = new Dictionary<(DateOnly, string), HistoricalResult>();
        foreach (var batch in inputs.Chunk(HistoricalValuation.MaximumBatchSize))
        {
            foreach (var row in await fx.ValueBatchAsync(batch, currency, provider, access, token).ConfigureAwait(false))
                results.Add((row.Input.Date, row.Input.SourceCode), row);
        }
        return results;
    }
}
