using System.Windows;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

/// <summary>
/// Centralizes the plaintext disclosure confirmation gate for all external export,
/// print, PDF, clipboard, and proof-export workflows on protected documents.
/// </summary>
internal static class DisclosureGuard
{
    internal static bool Confirm(
        Window? owner,
        Func<Disclosure, string?>? warningProvider,
        Disclosure destination,
        string title,
        Func<Window?, string, string, DialogChoice>? confirmOverride = null)
    {
        var warning = warningProvider?.Invoke(destination);
        if (string.IsNullOrWhiteSpace(warning))
            return true;

        var choice = confirmOverride is not null
            ? confirmOverride(owner, warning, title)
            : MonetaDialog.Show(owner, warning, title, DialogButtons.ConfirmCancel, DialogKind.Warning);

        return choice == DialogChoice.Confirm;
    }
}
