namespace Moneta.Core;

public static class OfficialRatePolicy
{
    public static RateProvider Resolve(string source, string target, RateProvider rubByn) =>
        (source, target) switch
        {
            ("EUR", "RUB") or ("RUB", "EUR") => RateProvider.Cbr,
            ("EUR", "BYN") or ("BYN", "EUR") => RateProvider.Nbrb,
            ("RUB", "BYN") or ("BYN", "RUB") => rubByn,
            // Other pairs use a single publication, preferring the bank of the reference currency.
            ("RUB", _) or (_, "RUB") => RateProvider.Cbr,
            _ => RateProvider.Nbrb
        };
}

public sealed record BalanceInput(Account Account, decimal Balance, decimal Future = 0);
public sealed record AccountValue(BalanceInput Input, decimal? Converted, RateProvider? Provider, OfficialRateSet? Rates);
public sealed record AccountTotal(IReadOnlyList<AccountValue> Rows, IReadOnlyList<CurrencyAmount> Native,
    decimal? Total, Currency Target)
{
    public static AccountTotal Calculate(IEnumerable<BalanceInput> accounts, Currency target, bool archived,
        DateOnly date, RateProvider rubByn, Func<RateProvider, OfficialRateSet?> rates)
    {
        var rows = new List<AccountValue>();
        foreach (var input in accounts)
        {
            if (!archived && input.Account.IsArchived) continue;
            var code = input.Account.Currency.Code;
            if (code == target.Code)
            {
                rows.Add(new(input, RateConverter.ConvertQuoted(input.Balance, target, null, null), null, null));
                continue;
            }
            var provider = OfficialRatePolicy.Resolve(code, target.Code, rubByn);
            var set = rates(provider);
            decimal? converted = null;
            if (set?.Provider == provider && set.EffectiveDate <= date &&
                date.DayNumber - set.EffectiveDate.DayNumber <= RateRules.MaximumAgeDays)
            {
                try { converted = RateConverter.ConvertAmount(input.Balance, code, target, set); }
                catch (Exception ex) when (ex is RateException or OverflowException or ArgumentException) { }
            }
            rows.Add(new(input, converted, provider, converted.HasValue ? set : null));
        }
        var native = rows.GroupBy(row => row.Input.Account.Currency.Code)
            .Select(group => new CurrencyAmount(RateConverter.SumRounded(
                group.Select(row => row.Input.Balance), group.First().Input.Account.Currency), group.Key)).ToArray();
        return new(rows, native, rows.Count > 0 && rows.All(row => row.Converted.HasValue)
            ? RateConverter.SumAccounts(rows, target) : null, target);
    }
}
