namespace Moneta.Core;

public sealed class InvestmentEngine
{
    private readonly Dictionary<string, Currency> _currencies;
    private readonly Dictionary<Guid, InvestmentPortfolio> _portfolios;
    private readonly Dictionary<Guid, InvestmentAsset> _assets;
    private readonly Dictionary<Guid, InvestmentQuote[]> _quotes;
    private readonly InvestmentTrade[] _trades;

    public InvestmentEngine(FinancialDocument document)
    {
        var book = document.Investments;
        _currencies = document.Currencies.ToDictionary(item => item.Code);
        _portfolios = book.Portfolios.ToDictionary(item => item.Id);
        _assets = book.Assets.ToDictionary(item => item.Id);
        _quotes = book.Quotes.GroupBy(item => item.AssetId)
            .ToDictionary(group => group.Key, group => group.OrderBy(item => item.Date).ToArray());
        _trades = book.Trades.OrderBy(item => item.Date).ThenBy(item => item.Sequence).ToArray();
        ValidateCatalog(book, document.Accounts);
    }

    public void ValidateHistory() => Replay([], true, default);

    public IReadOnlyList<InvestmentSnapshot> History(IEnumerable<DateOnly> dates, CancellationToken cancellationToken = default) =>
        Replay(dates.Distinct().Order().ToArray(), false, cancellationToken);

    private List<InvestmentSnapshot> Replay(DateOnly[] dates, bool validate, CancellationToken token)
    {
        var holdings = new Dictionary<(Guid Portfolio, Guid Asset), Holding>();
        var activity = new Dictionary<Guid, InvestmentActivity>();
        var cursor = 0;
        var results = new List<InvestmentSnapshot>(dates.Length);
        foreach (var date in dates)
        {
            Advance(date);
            var positions = new List<InvestmentPosition>(holdings.Count);
            foreach (var pair in holdings)
            {
                var position = pair.Value;
                if (position.Quantity == 0) continue;
                var (portfolio, assetId) = pair.Key;
                var asset = _assets[assetId];
                var quote = QuoteAt(assetId, date, position.LastSplit);
                positions.Add(new InvestmentPosition(portfolio, asset, position.Quantity, position.Cost, position.NativeCost, quote,
                    quote is null ? null : RateConverter.RoundProduct(position.Quantity, quote.Price, _currencies[asset.CurrencyCode].DecimalPlaces),
                    position.Realized, position.Income, position.Fees));
            }
            results.Add(new(date, positions.ToArray(), new Dictionary<Guid, InvestmentActivity>(activity)));
        }
        if (validate) Advance(DateOnly.MaxValue);
        return results;

        void Advance(DateOnly date)
        {
            while (cursor < _trades.Length && _trades[cursor].Date <= date)
            {
                token.ThrowIfCancellationRequested();
                var trade = _trades[cursor++];
                var portfolio = _portfolios[trade.PortfolioId];
                var reference = _currencies[portfolio.CurrencyCode];
                var totals = activity.GetValueOrDefault(portfolio.Id) ?? new(0, 0, 0, 0, 0, 0);
                var fee = RateConverter.RoundProduct(trade.Fee, trade.ReferencePerSettlement ?? 0, reference.DecimalPlaces);
                // Derive gross and net consistently from the same frozen rate and rounding boundary.
                var gross = RateConverter.RoundProduct(trade.Gross, trade.ReferencePerSettlement ?? 0, reference.DecimalPlaces);
                var holding = trade.AssetId is { } id ? Get(portfolio.Id, id) : null;
                totals = totals with { Fees = totals.Fees + fee };
                if (holding is not null) holding.Fees += fee;
                switch (trade.Kind)
                {
                    case InvestmentKind.Buy:
                    case InvestmentKind.Opening:
                        var asset = _assets[trade.AssetId!.Value];
                        var native = RateConverter.RoundAcquisition(trade.Quantity, trade.UnitPrice, trade.Fee,
                            trade.SettlementPerQuote!.Value, _currencies[asset.CurrencyCode].DecimalPlaces);
                        holding!.Add(new(trade.Date, trade.Sequence, trade.Quantity, gross + fee, native));
                        break;
                    case InvestmentKind.Sell:
                        var disposed = holding!.Take(trade.Quantity).Sum(lot => lot.Cost);
                        var realized = gross - fee - disposed;
                        holding.Realized += realized;
                        totals = totals with { Realized = totals.Realized + realized };
                        break;
                    case InvestmentKind.Transfer:
                        var target = Get(trade.TargetPortfolioId!.Value, trade.AssetId!.Value);
                        foreach (var lot in holding!.Take(trade.Quantity)) target.Add(lot);
                        target.ApplyQuoteCutoff(holding.LastSplit);
                        break;
                    case InvestmentKind.Split:
                        var hasCashInLieu = trade.Gross > 0;
                        holding!.Split(trade.SplitNumerator, trade.SplitDenominator, trade.Date, hasCashInLieu, out var splitDisposedCost);
                        if (hasCashInLieu)
                        {
                            var splitRealized = gross - fee - splitDisposedCost;
                            holding.Realized += splitRealized;
                            totals = totals with { Realized = totals.Realized + splitRealized };
                        }
                        break;
                    case InvestmentKind.Dividend:
                    case InvestmentKind.Coupon:
                    case InvestmentKind.Income:
                        if (holding is not null) holding.Income += gross - fee;
                        totals = totals with { Income = totals.Income + gross - fee };
                        break;
                    case InvestmentKind.Fee:
                        totals = totals with { StandaloneFees = totals.StandaloneFees + fee };
                        break;
                    case InvestmentKind.Deposit:
                        totals = totals with { Deposits = totals.Deposits + gross };
                        break;
                    case InvestmentKind.Withdrawal:
                        totals = totals with { Withdrawals = totals.Withdrawals + gross };
                        break;
                }
                activity[portfolio.Id] = totals;
            }
        }

        Holding Get(Guid portfolio, Guid asset)
        {
            var key = (portfolio, asset);
            if (holdings.TryGetValue(key, out var holding)) return holding;
            var owner = _portfolios[portfolio];
            var instrument = _assets[asset];
            return holdings[key] = new(owner.CostMethod, _currencies[owner.CurrencyCode], _currencies[instrument.CurrencyCode],
                instrument.QuantityDecimals);
        }
    }

    private InvestmentQuote? QuoteAt(Guid asset, DateOnly date, DateOnly cutoff)
    {
        if (!_quotes.TryGetValue(asset, out var quotes)) return null;
        var first = 0;
        var last = quotes.Length;
        while (first < last)
        {
            var mid = first + (last - first) / 2;
            if (quotes[mid].Date <= date) first = mid + 1;
            else last = mid;
        }
        return first > 0 && quotes[first - 1].Date >= cutoff ? quotes[first - 1] : null;
    }

    private void ValidateCatalog(InvestmentBook book, IReadOnlyList<Account> accounts)
    {
        var accountIds = accounts.Select(item => item.Id).ToHashSet();
        var cashAccounts = new HashSet<Guid>();
        foreach (var item in book.Portfolios)
            Require(item.Id != Guid.Empty && ValidText(item.Name, 120, true) && _currencies.ContainsKey(item.CurrencyCode) &&
                Enum.IsDefined(item.CostMethod) &&
                (item.CashAccountId is not { } account || accountIds.Contains(account) && cashAccounts.Add(account)));

        foreach (var item in book.Assets)
            Require(item.Id != Guid.Empty && Enum.IsDefined(item.Kind) && _currencies.ContainsKey(item.CurrencyCode) &&
                ValidText(item.Name, 120, true) && ValidText(item.Symbol, 32, false) && item.QuantityDecimals is >= 0 and <= 12 &&
                ValidText(item.Isin, 12, false) && ValidText(item.Exchange, 40, false) &&
                ValidText(item.QuoteSource, 120, false) && ValidText(item.Notes, 4000, false) &&
                (item.Isin is null || item.Isin.Length == 12 && item.Isin.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9')));

        var quoteKeys = new HashSet<(Guid, DateOnly)>();
        var quoteIds = new HashSet<Guid>();
        foreach (var item in book.Quotes)
            Require(item.Id != Guid.Empty && quoteIds.Add(item.Id) && quoteKeys.Add((item.AssetId, item.Date)) &&
                _assets.ContainsKey(item.AssetId) && item.Date != default && ValidText(item.Source, 120, true) &&
                item.Price > 0 && decimal.Round(item.Price, 12) == item.Price &&
                (item.ObservedAt is null || DateOnly.FromDateTime(item.ObservedAt.Value.Date) == item.Date) &&
                (item.RetrievedAt is null || item.ObservedAt is null || item.RetrievedAt >= item.ObservedAt));

        var tradeIds = new HashSet<Guid>();
        var sequence = new HashSet<long>();
        var ledgerIds = new HashSet<Guid>();
        foreach (var item in _trades)
        {
            Require(item.Id != Guid.Empty && tradeIds.Add(item.Id) && item.Sequence > 0 && sequence.Add(item.Sequence) &&
                item.Date != default && Enum.IsDefined(item.Kind) && _portfolios.ContainsKey(item.PortfolioId) &&
                ValidText(item.Notes, 4000, false) && ValidText(item.RateSource, 120, false) &&
                (item.LedgerId is not { } ledger || ledger != Guid.Empty && ledgerIds.Add(ledger)));
            ValidateTrade(item, _portfolios[item.PortfolioId]);
        }
    }

    private void ValidateTrade(InvestmentTrade item, InvestmentPortfolio portfolio)
    {
        var priced = InvestmentRules.IsCapitalTrade(item.Kind) || item.Kind == InvestmentKind.Opening;
        var shares = priced || item.Kind == InvestmentKind.Transfer;
        var split = item.Kind == InvestmentKind.Split;
        var cashTransfer = item.Kind is InvestmentKind.Deposit or InvestmentKind.Withdrawal;
        var asset = item.AssetId is { } id ? _assets.GetValueOrDefault(id) : null;
        Require(item.AssetId is null || asset is not null);
        Require(!(shares || split) || asset is not null);
        Require(!cashTransfer || asset is null && item.LedgerId is not null && portfolio.CashAccountId is not null);
        Require(shares ? item.Quantity > 0 && decimal.Round(item.Quantity, asset!.QuantityDecimals) == item.Quantity : item.Quantity == 0);
        Require(priced ? item.UnitPrice > 0 && decimal.Round(item.UnitPrice, 12) == item.UnitPrice : item.UnitPrice == 0);
        Require(item.Kind != InvestmentKind.Opening || !string.IsNullOrWhiteSpace(item.Notes) && item.Fee == 0);
        Require(split ? item.SplitNumerator > 0 && item.SplitDenominator > 0 && item.SplitNumerator != item.SplitDenominator
            : item.SplitNumerator == 0 && item.SplitDenominator == 0);
        Require(item.Kind == InvestmentKind.Transfer
            ? item.TargetPortfolioId is { } target && target != item.PortfolioId &&
              _portfolios.TryGetValue(target, out var destination) && destination.CurrencyCode == portfolio.CurrencyCode
            : item.TargetPortfolioId is null);
        Require(item.LedgerId is null || item.Cash is not null);
        var splitWithCash = split && (item.Gross != 0 || item.Fee != 0 || item.SettlementCode is not null ||
            item.SettlementPerQuote is not null || item.ReferencePerSettlement is not null || item.LedgerId is not null ||
            !string.IsNullOrWhiteSpace(item.RateSource));
        if (item.Cash is null && !priced && !splitWithCash)
        {
            Require(item.Gross == 0 && item.Fee == 0 && item.SettlementCode is null &&
                item.SettlementPerQuote is null && item.ReferencePerSettlement is null);
            return;
        }
        if (splitWithCash)
            Require(item.Gross > 0 && item.SettlementPerQuote is null);

        Require(item.SettlementCode is not null && _currencies.ContainsKey(item.SettlementCode));
        var settlement = _currencies[item.SettlementCode!];
        Require(Rate(item.ReferencePerSettlement, settlement.Code, portfolio.CurrencyCode) &&
            (priced ? Rate(item.SettlementPerQuote, asset!.CurrencyCode, settlement.Code) : item.SettlementPerQuote is null));
        Require((settlement.Code == portfolio.CurrencyCode && (!priced || asset!.CurrencyCode == settlement.Code)) ||
            !string.IsNullOrWhiteSpace(item.RateSource));
        Require(item.Fee >= 0 && (item.Kind == InvestmentKind.Fee ? item.Gross == 0 && item.Fee > 0 : item.Gross > 0));
        Require(!cashTransfer || item.Fee == 0);
        Require(item.Kind == InvestmentKind.Buy || item.Kind == InvestmentKind.Fee || item.Fee <= item.Gross);
        _ = ExactMoney.ToMinorUnits(item.Gross, settlement);
        _ = ExactMoney.ToMinorUnits(item.Fee, settlement);
        if (item.Cash is { } cash) _ = ExactMoney.ToMinorUnits(cash, settlement);
        if (priced)
            Require(InvestmentRules.TradeGross(item.Quantity, item.UnitPrice, item.SettlementPerQuote!.Value, settlement) == item.Gross);
    }

    private static bool Rate(decimal? rate, string source, string target) =>
        source == target ? rate == 1 : rate is > 0 && decimal.Round(rate.Value, 16) == rate;

    private static bool ValidText(string? text, int maximum, bool required) =>
        required ? !string.IsNullOrWhiteSpace(text) && text.Length <= maximum && !text.Contains('\0')
        : text is null || text.Length <= maximum && !text.Contains('\0');

    private static void Require(bool condition)
    {
        if (!condition) throw InvestmentRules.Invalid();
    }

    private sealed record Lot(DateOnly Date, long Sequence, decimal Quantity, decimal Cost, decimal Native, int Fragment = 0);

    private sealed class Holding(InvestmentCostMethod method, Currency reference, Currency native, int places)
    {
        private readonly SortedDictionary<(DateOnly, long, int), Lot> _lots = [];
        public decimal Quantity { get; private set; }
        public decimal Cost { get; private set; }
        public decimal NativeCost { get; private set; }
        public decimal Realized { get; set; }
        public decimal Income { get; set; }
        public decimal Fees { get; set; }
        public DateOnly LastSplit { get; private set; }

        public void ApplyQuoteCutoff(DateOnly date)
        {
            if (date > LastSplit) LastSplit = date;
        }

        public void Add(Lot lot)
        {
            Quantity += lot.Quantity;
            Cost += lot.Cost;
            NativeCost += lot.Native;
            if (method == InvestmentCostMethod.WeightedAverage)
            {
                // The blended basis is a single lot. Its timestamp is the latest acquisition in the blend.
                if (_lots.Count != 0)
                {
                    using var enumerator = _lots.GetEnumerator();
                    if (enumerator.MoveNext() && (enumerator.Current.Key.Item1, enumerator.Current.Key.Item2)
                        .CompareTo((lot.Date, lot.Sequence)) > 0)
                    {
                        var latest = enumerator.Current.Value;
                        lot = lot with { Date = latest.Date, Sequence = latest.Sequence };
                    }
                }
                _lots.Clear();
                _lots.Add((lot.Date, lot.Sequence, 0), lot with { Quantity = Quantity, Cost = Cost, Native = NativeCost, Fragment = 0 });
            }
            else
            {
                var key = (lot.Date, lot.Sequence, lot.Fragment);
                if (_lots.TryGetValue(key, out var previous))
                    lot = lot with { Quantity = lot.Quantity + previous.Quantity, Cost = lot.Cost + previous.Cost, Native = lot.Native + previous.Native };
                _lots[key] = lot;
            }
        }

        public List<Lot> Take(decimal quantity)
        {
            if (quantity > Quantity) throw InvestmentRules.Invalid("Investments.NegativePosition");
            var taken = new List<Lot>();
            var remaining = quantity;
            decimal takenCost = 0;
            decimal takenNative = 0;
            while (remaining > 0)
            {
                using var enumerator = _lots.GetEnumerator();
                if (!enumerator.MoveNext()) throw InvestmentRules.Invalid("Investments.NegativePosition");
                var (key, lot) = enumerator.Current;
                if (lot.Quantity <= remaining)
                {
                    taken.Add(lot);
                    takenCost += lot.Cost;
                    takenNative += lot.Native;
                    remaining -= lot.Quantity;
                    _lots.Remove(key);
                }
                else
                {
                    var cost = RateConverter.RoundProportion(lot.Cost, remaining, lot.Quantity, reference.DecimalPlaces);
                    var local = RateConverter.RoundProportion(lot.Native, remaining, lot.Quantity, native.DecimalPlaces);
                    taken.Add(lot with { Quantity = remaining, Cost = cost, Native = local });
                    takenCost += cost;
                    takenNative += local;
                    _lots[key] = lot with { Quantity = lot.Quantity - remaining, Cost = lot.Cost - cost, Native = lot.Native - local };
                    remaining = 0;
                }
            }
            Quantity -= quantity;
            Cost -= takenCost;
            NativeCost -= takenNative;
            return taken;
        }

        public void Split(int numerator, int denominator, DateOnly date, bool hasCashInLieu, out decimal disposedCost)
        {
            disposedCost = 0m;
            if (Quantity == 0) throw InvestmentRules.Invalid("Investments.NegativePosition");

            // Exact BigInteger arithmetic in units of 1 / (denominator * 10^places) post-split shares.
            var decimalScale = 1m;
            for (var i = 0; i < places; i++) decimalScale *= 10m;
            var denom = new System.Numerics.BigInteger(denominator);
            var numer = new System.Numerics.BigInteger(numerator);

            static System.Numerics.BigInteger ToQuanta(decimal quantity, decimal scaleFactor)
            {
                var scaled = quantity * scaleFactor;
                if (decimal.Truncate(scaled) != scaled || scaled <= 0)
                    throw InvestmentRules.Invalid("Investments.SplitPrecision");
                return new System.Numerics.BigInteger(scaled);
            }

            static decimal FromQuanta(System.Numerics.BigInteger quanta, int decimals)
            {
                var maximum = (System.Numerics.BigInteger.One << 96) - 1;
                var coeff = quanta;
                var dec = decimals;
                while (coeff > maximum && dec > 0 && coeff % 10 == 0)
                {
                    coeff /= 10;
                    dec--;
                }
                if (coeff > maximum)
                    throw InvestmentRules.Invalid("Investments.SplitPrecision");
                return new decimal((int)(uint)(coeff & uint.MaxValue), (int)(uint)((coeff >> 32) & uint.MaxValue),
                    (int)(uint)(coeff >> 64), false, (byte)dec);
            }

            var orderedLots = _lots.Values.ToArray();
            var scaledEntries = new (Lot Source, System.Numerics.BigInteger Units, decimal Cost, decimal Native)[orderedLots.Length];
            var totalUnits = System.Numerics.BigInteger.Zero;
            for (var i = 0; i < orderedLots.Length; i++)
            {
                var lot = orderedLots[i];
                var units = ToQuanta(lot.Quantity, decimalScale) * numer;
                scaledEntries[i] = (lot, units, lot.Cost, lot.Native);
                totalUnits += units;
            }

            var wholeTotalQuanta = System.Numerics.BigInteger.DivRem(totalUnits, denom, out var fractionalUnits);
            if (fractionalUnits.IsZero)
            {
                if (hasCashInLieu)
                    throw InvestmentRules.Invalid("Investments.SplitPrecision");
            }
            else
            {
                if (!hasCashInLieu)
                    throw InvestmentRules.Invalid("Investments.SplitPrecision");
            }

            // If cash-in-lieu settles a fractional remainder, dispose those fractional units
            // deterministically according to the portfolio cost method:
            //   - FIFO: oldest lots first (identical to any FIFO sale/disposal).
            //   - WeightedAverage: single blended lot (exact prorata).
            decimal disposedNative = 0m;
            if (!fractionalUnits.IsZero)
            {
                var toDispose = fractionalUnits;
                for (var i = 0; i < scaledEntries.Length && toDispose > 0; i++)
                {
                    var entry = scaledEntries[i];
                    if (entry.Units.IsZero) continue;
                    if (entry.Units <= toDispose)
                    {
                        disposedCost += entry.Cost;
                        disposedNative += entry.Native;
                        toDispose -= entry.Units;
                        scaledEntries[i] = (entry.Source, System.Numerics.BigInteger.Zero, 0m, 0m);
                    }
                    else
                    {
                        var takeCost = RateConverter.RoundProportion(entry.Cost, toDispose, entry.Units, reference.DecimalPlaces);
                        var takeNative = RateConverter.RoundProportion(entry.Native, toDispose, entry.Units, native.DecimalPlaces);
                        disposedCost += takeCost;
                        disposedNative += takeNative;
                        scaledEntries[i] = (entry.Source, entry.Units - toDispose, entry.Cost - takeCost, entry.Native - takeNative);
                        toDispose = System.Numerics.BigInteger.Zero;
                    }
                }
            }

            // Fast path: every surviving lot divides cleanly with no inter-lot remainder.
            var allExact = true;
            foreach (var entry in scaledEntries)
            {
                if (!entry.Units.IsZero && !(entry.Units % denom).IsZero)
                {
                    allExact = false;
                    break;
                }
            }

            var rebuilt = new List<Lot>(scaledEntries.Length + 1);
            var nextFragmentByKey = new Dictionary<(DateOnly, long), int>();
            int NextFragment(DateOnly d, long seq)
            {
                var k = (d, seq);
                var frag = nextFragmentByKey.GetValueOrDefault(k);
                nextFragmentByKey[k] = frag + 1;
                return frag;
            }

            if (allExact)
            {
                foreach (var entry in scaledEntries)
                {
                    if (entry.Units.IsZero) continue;
                    var q = FromQuanta(entry.Units / denom, places);
                    var frag = NextFragment(entry.Source.Date, entry.Source.Sequence);
                    rebuilt.Add(entry.Source with { Quantity = q, Cost = entry.Cost, Native = entry.Native, Fragment = frag });
                }
            }
            else
            {
                // Deterministic FIFO inter-lot consolidation: fractional remainders from chronologically
                // adjacent lots combine into a bridge lot of one quantum carrying their exact sum of
                // proportional cost bases (zero creation or loss of cost basis).
                var oneQuantum = FromQuanta(System.Numerics.BigInteger.One, places);
                var carryUnits = System.Numerics.BigInteger.Zero;
                var carryCost = 0m;
                var carryNative = 0m;
                DateOnly carryDate = default;
                long carrySeq = 0;

                foreach (var entry in scaledEntries)
                {
                    var remUnits = entry.Units;
                    var remCost = entry.Cost;
                    var remNative = entry.Native;
                    if (remUnits.IsZero) continue;

                    if (!carryUnits.IsZero)
                    {
                        var need = denom - carryUnits;
                        if (remUnits < need)
                        {
                            carryUnits += remUnits;
                            carryCost += remCost;
                            carryNative += remNative;
                            continue;
                        }

                        decimal takeCost, takeNative;
                        if (remUnits == need)
                        {
                            takeCost = remCost;
                            takeNative = remNative;
                        }
                        else
                        {
                            takeCost = RateConverter.RoundProportion(remCost, need, remUnits, reference.DecimalPlaces);
                            takeNative = RateConverter.RoundProportion(remNative, need, remUnits, native.DecimalPlaces);
                        }

                        var bridgeFrag = NextFragment(carryDate, carrySeq);
                        rebuilt.Add(new Lot(carryDate, carrySeq, oneQuantum, carryCost + takeCost, carryNative + takeNative, bridgeFrag));
                        remUnits -= need;
                        remCost -= takeCost;
                        remNative -= takeNative;
                        carryUnits = System.Numerics.BigInteger.Zero;
                        carryCost = 0m;
                        carryNative = 0m;
                    }

                    if (remUnits.IsZero) continue;

                    var wholeQuanta = System.Numerics.BigInteger.DivRem(remUnits, denom, out var tailUnits);
                    if (wholeQuanta > 0)
                    {
                        var wholeUnits = wholeQuanta * denom;
                        decimal wholeCost, wholeNative;
                        if (tailUnits.IsZero)
                        {
                            wholeCost = remCost;
                            wholeNative = remNative;
                        }
                        else
                        {
                            wholeCost = RateConverter.RoundProportion(remCost, wholeUnits, remUnits, reference.DecimalPlaces);
                            wholeNative = RateConverter.RoundProportion(remNative, wholeUnits, remUnits, native.DecimalPlaces);
                        }

                        var wholeFrag = NextFragment(entry.Source.Date, entry.Source.Sequence);
                        rebuilt.Add(new Lot(entry.Source.Date, entry.Source.Sequence, FromQuanta(wholeQuanta, places), wholeCost, wholeNative, wholeFrag));
                        remCost -= wholeCost;
                        remNative -= wholeNative;
                    }

                    if (!tailUnits.IsZero)
                    {
                        carryUnits = tailUnits;
                        carryCost = remCost;
                        carryNative = remNative;
                        carryDate = entry.Source.Date;
                        carrySeq = entry.Source.Sequence;
                    }
                }

                if (!carryUnits.IsZero)
                    throw InvestmentRules.Invalid("Investments.SplitPrecision");
            }

            _lots.Clear();
            decimal newQuantity = 0m;
            decimal newCost = 0m;
            decimal newNative = 0m;
            foreach (var lot in rebuilt)
            {
                _lots[(lot.Date, lot.Sequence, lot.Fragment)] = lot;
                newQuantity += lot.Quantity;
                newCost += lot.Cost;
                newNative += lot.Native;
            }
            Quantity = newQuantity;
            Cost = newCost;
            NativeCost = newNative;
            LastSplit = date;
        }
    }
}
