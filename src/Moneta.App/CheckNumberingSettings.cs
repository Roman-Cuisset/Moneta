using Moneta.Core;

namespace Moneta.App;

internal static class CheckNumberingSettings
{
    internal static string Key(Guid documentId, Guid accountId) => $"{documentId:D}|{accountId:D}";

    internal static CheckNumberingPreference? Get(Guid documentId, Guid accountId) =>
        App.Settings.Current.CheckNumbering.TryGetValue(Key(documentId, accountId), out var value) ? value : null;

    internal static bool MatchesMethod(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right)) return false;
        try { return FinancialRules.NameKey(left) == FinancialRules.NameKey(right); }
        catch (ArgumentException) { return false; }
    }

    internal static void Set(Guid documentId, Guid accountId, CheckNumberingPreference preference, System.Windows.Window? owner = null)
    {
        var updated = new Dictionary<string, CheckNumberingPreference>(App.Settings.Current.CheckNumbering)
        {
            [Key(documentId, accountId)] = preference
        };
        App.SaveSettings(App.Settings.Current with { CheckNumbering = updated }, owner);
    }
}
