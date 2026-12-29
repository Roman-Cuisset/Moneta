using System.Windows;
using System.Windows.Controls;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Exports;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class MainWindow
{
    private async void CloseDocument_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _workspace.IsLocked || _workspace.Model is null || !await ConfirmReplacement()) return;
        await RunIo(_workspace.Close, L.Get("MainWindow.ClosingTheDocument"));
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _workspace.IsLocked) return;
        if (_workspace.FilePath is not { } path || _workspace.SavedSnapshot is not { } saved)
        {
            MonetaDialog.Show(this, L.Get("Export.SaveFirst"), L.Get("Export.Title"), kind: DialogKind.Warning);
            return;
        }
        var tag = (sender as FrameworkElement)?.Tag as string;
        var statement = tag == "Statement";
        var format = Enum.TryParse<ExportFormat>(tag, out var value) ? value : ExportFormat.Pdf;
        var model = _workspace.Model;
        var page = TransactionsGrid.Items.OfType<LedgerRow>().Select(row => row.Transaction.Id).ToHashSet();
        var selected = TransactionsGrid.SelectedItems.OfType<LedgerRow>().Select(row => row.Transaction.Id).ToHashSet();
        var filter = _searchWindow?.AppliedExportFilter;
        new ExportWindow(path, saved, format, statement ? null : model?.SelectedAccountId, page, selected, filter,
            dirty: _workspace.HasUnsavedChanges, statement: statement,
            readExport: (scope, token) => _workspace.WithReader((reader, ct) => MonetaFile.ReadExport(reader, saved, scope, ct), token),
            disclosureWarning: _workspace.DisclosureWarning) { Owner = this }.ShowDialog();
    }

    private void BankCoordinates_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _workspace.IsLocked) return;
        if (_workspace.Model is not { } model || model.SelectedAccount?.Account is not { } account || model.IsDemo)
        {
            MonetaDialog.Show(this, L.Get("Export.SelectAccounts"), L.Get("BankCoordinates.Title"), kind: DialogKind.Warning);
            return;
        }
        var preview = (sender as FrameworkElement)?.Tag as string == "Print";
        if (preview)
        {
            if (!DisclosureGuard.Confirm(this, _workspace.DisclosureWarning, Disclosure.BankDetails, L.Get("BankCoordinates.Title")))
                return;
            new ExportPreviewWindow(PrintableContent.Coordinates(account, L.Culture),
                disclosureWarning: _workspace.DisclosureWarning) { Owner = this }.ShowDialog();
        }
        else
            new BankCoordinatesWindow(model, account, account.IsArchived || !model.PendingReconciliations.IsEmpty,
                disclosureWarning: _workspace.DisclosureWarning) { Owner = this }.ShowDialog();
    }
}
