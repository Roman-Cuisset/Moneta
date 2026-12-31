using System.Globalization;
using Moneta.Core;

namespace Moneta.App;

internal sealed record TransactionEntry(string Date, int Direction, string Amount, string Label,
    string PaymentMode, string Payee, string Category, string Subcategory, string Notes = "")
{
    internal static string DatePattern(CultureInfo culture) => L.DatePatternFor(culture);

    internal TransactionDraft CreateQuickDraft(Currency currency, CultureInfo formatCulture, CultureInfo? uiCulture = null)
    {
        var label = string.IsNullOrWhiteSpace(Payee) ? L.Get("QuickEntry.DefaultLabel", uiCulture ?? formatCulture) : Payee.Trim();
        return (this with { Label = label }).CreateDraft(currency, formatCulture);
    }

    internal TransactionDraft CreateDraft(Currency currency, CultureInfo culture)
    {
        if (!DateOnly.TryParseExact(Date.Trim(), DatePattern(culture), culture, DateTimeStyles.None, out var date) || date == default)
            throw new ArgumentException(L.Get("TransactionWindow.InvalidDateEnterADateInMmDd"));
        if (Direction is not (0 or 1))
            throw new ArgumentException(L.Get("TransactionWindow.ChooseExpenditureOrRecipeToIndicateTheMeaning"));
        if (string.IsNullOrWhiteSpace(Label))
            throw new ArgumentException(L.Get("TransactionWindow.TheWordingIsMandatoryAndMustContainNo"));

        return new TransactionDraft(date, MoneyInput.ParseLocalized(Amount, currency),
            Direction == 0 ? TransactionDirection.Debit : TransactionDirection.Credit,
            Label, Payee, Category, Subcategory, PaymentMode, Notes);
    }
}
