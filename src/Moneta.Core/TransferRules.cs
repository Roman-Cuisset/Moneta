using System.Globalization;

namespace Moneta.Core;

public static class TransferRules
{
    // Durable invariants only: archived accounts and historical dates remain readable.
    public static void Validate(TransferDetails details, FinancialDocument document)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(document);
        var value = details.Value;
        if (value.Id == Guid.Empty || value.DebitTransactionId == Guid.Empty || value.CreditTransactionId == Guid.Empty ||
            value.FeeTransactionId == Guid.Empty || value.DebitTransactionId == value.CreditTransactionId ||
            value.FeeTransactionId == value.DebitTransactionId || value.FeeTransactionId == value.CreditTransactionId ||
            value.DebitTransactionId != details.Debit.Id || value.CreditTransactionId != details.Credit.Id ||
            value.FeeTransactionId != details.Fee?.Id)
            throw new ArgumentException(L.Get("TransferRules.TheTransferLinksAreInvalid"), nameof(details));
        if (value.Date == default || value.ExchangeDate == default(DateOnly) || value.Revision < 1 ||
            value.CreatedUtc == default || value.ModifiedUtc == default ||
            value.CreatedUtc.Offset != TimeSpan.Zero || value.ModifiedUtc.Offset != TimeSpan.Zero || value.ModifiedUtc < value.CreatedUtc)
            throw new ArgumentException(L.Get("TransferRules.TheDateRevisionOrUtcDatesOfThe"), nameof(details));
        if (value.Reference is null || value.Reference.Length > 120 || value.Notes is null || value.Notes.Length > 2000)
            throw new ArgumentException(L.Get("TransferRules.TheReferenceIsLimitedTo120CharactersAnd"), nameof(details));
        if (value.Reference.Contains('\0') || value.Notes.Contains('\0') || value.RateSource?.Contains('\0') == true)
            throw new ArgumentException(L.Get("TransferRules.TheTransferTextsCannotContainNul"), nameof(details));
        ValidateLeg(details.Debit, TransactionDirection.Debit, value, document);
        ValidateLeg(details.Credit, TransactionDirection.Credit, value, document);
        if (details.Debit.AccountId == details.Credit.AccountId || details.Debit.Amount <= 0 || details.Credit.Amount <= 0)
            throw new ArgumentException(L.Get("TransferRules.ChooseTwoDifferentAccountsAndStrictlyPositivePrincipal"), nameof(details));
        if (details.Fee is { } fee) ValidateLeg(fee, TransactionDirection.Debit, value, document);
        if (details.IsCrossCurrency)
        {
            if (value.ExchangeDate is null || string.IsNullOrWhiteSpace(value.RateSource))
                throw new ArgumentException(L.Get("TransferRules.TheDateOfTheExchangeAndItsDeclared"), nameof(details));
            if (value.DeclaredRate is { } declaredRate)
                _ = FormatCanonicalRate(declaredRate);
        }
        else if (details.Debit.Amount != details.Credit.Amount || value.ExchangeDate is not null || value.RateSource is not null || value.DeclaredRate is not null)
            throw new ArgumentException(L.Get("TransferRules.ATransferOfTheSameCurrencyRetainsExactly"), nameof(details));
    }

    public static decimal NormalizeRate(decimal rate)
    {
        if (rate <= 0)
            throw new ArgumentException(L.Get("ManualFx.PositiveRate"), nameof(rate));
        return decimal.Parse(rate.ToString("0.############################", CultureInfo.InvariantCulture),
            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }

    public static string FormatCanonicalRate(decimal rate)
    {
        if (rate <= 0)
            throw new ArgumentException(L.Get("ManualFx.PositiveRate"), nameof(rate));
        var text = NormalizeRate(rate).ToString("0.############################", CultureInfo.InvariantCulture);
        if (text.Length is < 1 or > 40)
            throw new ArgumentException(L.Get("ManualFx.PositiveRate"), nameof(rate));
        return text;
    }

    public static decimal ParseCanonicalRate(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 40)
            throw new ArgumentException(L.Get("ManualFx.PositiveRate"), nameof(text));
        var dotSeen = false;
        foreach (var ch in text)
        {
            if (ch == '.')
            {
                if (dotSeen) throw new ArgumentException(L.Get("ManualFx.PositiveRate"), nameof(text));
                dotSeen = true;
            }
            else if (ch is < '0' or > '9')
            {
                throw new ArgumentException(L.Get("ManualFx.PositiveRate"), nameof(text));
            }
        }
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
            throw new ArgumentException(L.Get("ManualFx.PositiveRate"), nameof(text));
        if (!string.Equals(text, FormatCanonicalRate(parsed), StringComparison.Ordinal))
            throw new ArgumentException(L.Get("ManualFx.PositiveRate"), nameof(text));
        return parsed;
    }

    public static decimal? ComputeRoundingDifference(decimal debited, decimal credited, decimal declaredRate)
    {
        if (debited <= 0 || credited <= 0 || declaredRate <= 0) return null;
        return RateConverter.ExactRoundingDifference(credited, debited, declaredRate);
    }

    public static string FormatDeclaredRateLine(Currency source, Currency destination, decimal declaredRate)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        var normalized = NormalizeRate(declaredRate);
        return $"1 {source.Code} = {normalized.ToString("0.############################", L.FormatCulture)} {destination.Code}";
    }

    private static void ValidateLeg(Transaction leg, TransactionDirection direction, Transfer value, FinancialDocument document)
    {
        FinancialRules.ValidateTransaction(leg, document);
        if (leg.Direction != direction || leg.Date != value.Date || leg.Details != value.Notes || leg.IsDeleted != value.IsDeleted)
            throw new ArgumentException(L.Get("TransferRules.TheMeaningDateNotesOrRemovalOfA"));
    }

    public static string FormatEffectiveRate(TransferDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        return FormatEffectiveRate(details.Debit.Amount, details.Debit.Currency, details.Credit.Amount, details.Credit.Currency);
    }

    public static string FormatEffectiveRate(decimal debited, Currency source, decimal credited, Currency destination)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        if (debited <= 0 || credited <= 0)
            throw new ArgumentException(L.Get("TransferRules.TheMainAmountsMustBeStrictlyPositive"));
        var culture = L.FormatCulture;
        var ratio = L.Format("TransferRules.ExactRatio", credited.ToString("G29", culture), destination.Code, debited.ToString("G29", culture), source.Code);
        try
        {
            var quotient = credited / debited;
            if (quotient != 0m)
                return L.Format("TransferRules.ApproximateRate", source.Code, quotient.ToString("G29", culture), destination.Code, ratio);
        }
        catch (OverflowException) { }
        return ratio;
    }
}
