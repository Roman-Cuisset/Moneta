using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Moneta.Core.Presentation;

namespace Moneta.App;

public partial class MainWindow
{
    private void Register_Sorting(object sender, DataGridSortingEventArgs e)
    {
        // Sorting the ItemsSource in WPF would only reorder the current page.
        e.Handled = true;
        if (e.Column == RegisterDateColumn && RegisterDateColumn.CanUserSort)
            ToggleRegisterOrder();
    }

    private void ToggleRegisterOrder_Click(object sender, RoutedEventArgs e) => ToggleRegisterOrder();

    private void ToggleRegisterOrder()
    {
        if (_workspace.Model is not { SelectedAccount: not null } model) return;
        var newestFirst = !model.NewestFirst;
        if (TrySetRegisterOrder(model, newestFirst))
            App.SaveSettings(App.Settings.Current with { RegisterNewestFirst = newestFirst }, this);
        RefreshRegisterDateHeader();
    }

    private bool TrySetRegisterOrder(MainViewModel model, bool newestFirst)
    {
        try
        {
            model.NewestFirst = newestFirst;
            return true;
        }
        catch (Exception error) when (IsLedgerError(error))
        {
            ShowLedgerError(error, L.Get("LedgerDateSort.Error"));
            return false;
        }
    }

    private void RefreshRegisterDateHeader()
    {
        var model = _workspace.Model;
        var hasAccount = model?.SelectedAccount is not null;
        RegisterDateColumn.Header = model?.DateColumnHeader ?? L.Get("Common.Date");
        var sortable = model is { SelectedAccount: not null, ShowMarkingDates: false };
        RegisterDateColumn.CanUserSort = sortable;
        RegisterDateColumn.SortDirection = sortable
            ? model?.NewestFirst == true ? ListSortDirection.Descending : ListSortDirection.Ascending
            : null;
        NewestFirstRegisterItem.IsEnabled = hasAccount;
        NewestFirstRegisterItem.IsChecked = model?.NewestFirst ?? App.Settings.Current.RegisterNewestFirst;
    }

    private void RegisterViewport_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var viewport = (Border)sender;
        var radius = viewport.CornerRadius.TopLeft;
        var clip = new RectangleGeometry(new Rect(e.NewSize), radius, radius);
        clip.Freeze();
        viewport.Clip = clip;
    }

    private void RegisterLayout_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (QuickEntryScroller is null) return;
        // Keep the header and a standard-height row visible even with the horizontal scrollbar.
        const double minimumRegisterHeight = 96;
        var fixedHeight = RegisterSearchArea.ActualHeight + Vertical(RegisterSearchArea.Margin)
            + RegisterQuickActions.ActualHeight + Vertical(RegisterQuickActions.Margin)
            + Vertical(RegisterQuickPanel.Margin) + Vertical(RegisterQuickPanel.Padding)
            + Vertical(RegisterQuickPanel.BorderThickness);
        QuickEntryScroller.MaxHeight = Math.Max(0, RegisterHost.ActualHeight - fixedHeight - minimumRegisterHeight);
    }

    private static double Vertical(Thickness thickness) => thickness.Top + thickness.Bottom;
}
