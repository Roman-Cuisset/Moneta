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
        if (ReferenceEquals(sender, AccountRegisterLayout) && e.WidthChanged)
            AccountPanelColumn.MaxWidth = Math.Clamp(e.NewSize.Width - 470, 150, 340);
        if (ReferenceEquals(sender, RegisterHost) && e.WidthChanged)
            FitRegisterCommands(e.NewSize.Width);

        var fixedHeight = RegisterSearchArea.ActualHeight + Vertical(RegisterSearchArea.Margin)
            + RegisterQuickActions.ActualHeight + Vertical(RegisterQuickActions.Margin)
            + Vertical(RegisterQuickPanel.Margin) + Vertical(RegisterQuickPanel.Padding)
            + Vertical(RegisterQuickPanel.BorderThickness);
        var available = RegisterHost.ActualHeight - fixedHeight;
        // At low heights reserve room for the input row and its horizontal scrollbar.
        var minimumRegisterHeight = Math.Clamp(available - 60, 0, 96);
        QuickEntryScroller.MaxHeight = Math.Max(0, available - minimumRegisterHeight);
    }

    private void FitRegisterCommands(double width)
    {
        RegisterTitle.MaxWidth = Math.Max(0, width - 210);
        var compact = width < 440;
        foreach (var button in RegisterEntryCommands.Children.OfType<Button>())
        {
            if (compact) button.Padding = new Thickness(5, 4, 5, 4);
            else button.ClearValue(Control.PaddingProperty);
        }
        foreach (var button in RegisterPager.Children.OfType<Button>())
            button.Width = compact ? 24 : 30;
        RegisterPageStatus.Margin = new Thickness(compact ? 4 : 8, 0, compact ? 4 : 8, 0);

        var narrow = width < 305;
        Grid.SetRow(RegisterPager, narrow ? 1 : 0);
        Grid.SetColumn(RegisterPager, narrow ? 0 : 1);
        Grid.SetColumnSpan(RegisterEntryCommands, narrow ? 2 : 1);
        RegisterPager.Margin = new Thickness(0, narrow ? 3 : 0, 0, 0);
    }

    private static double Vertical(Thickness thickness) => thickness.Top + thickness.Bottom;
}
