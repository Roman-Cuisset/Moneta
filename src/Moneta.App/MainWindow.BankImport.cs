using System.Windows;
using System.Windows.Controls;
using Moneta.Core.Imports;

namespace Moneta.App;

public partial class MainWindow
{
    private void ImportStatement_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _stopBackupRequests || _workspace.IsLocked) return;
        if (_workspace.Model is not { IsDemo: false })
        {
            MonetaDialog.Show(this, L.Get("BankImport.OpenFileFirst"), L.Get("BankImport.Title"), kind: DialogKind.Warning);
            return;
        }
        if (sender is MenuItem { Tag: string format } && Enum.TryParse<BankImportFormat>(format, out var selected))
            new BankImportWindow(_workspace, selected) { Owner = this }.ShowDialog();
    }
}
