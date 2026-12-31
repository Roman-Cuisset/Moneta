using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Moneta.Updates;

namespace Moneta.App;

public partial class UpdateWindow : Window, ILockClosable
{
    private readonly UpdateClient _client;
    private readonly UpdateOffer _offer;
    private readonly Version _installed;
    private CancellationTokenSource? _download;
    private ScrollViewer? _notesScrollViewer;
    private double? _pendingVerticalOffset;
    private bool _forceClosing;
    public UpdateStage? Stage { get; private set; }

    public UpdateWindow(UpdateClient client, UpdateOffer offer, Version installed)
    {
        _client = client;
        _offer = offer;
        _installed = installed;
        InitializeComponent();
        Versions.Text = L.Format("UpdateWindow.InstalledVersion0NewVersion1", (installed.ToString(3)), (offer.Manifest.Version));
        var (notes, isFallback) = offer.Manifest.ResolveReleaseNotes(L.Culture);
        Notes.Document = ReleaseNotesDocument.Render(isFallback
            ? $"_{L.Get("UpdateWindow.ReleaseNotesFallbackNotice")}_\n\n{notes}"
            : notes);
        Install.IsEnabled = UpdateChannel.SupportsInstall;
        if (!Install.IsEnabled) Status.Text = L.Get("UpdateWindow.InAppInstallationIsAvailableInTheInstalled");
        Loaded += (_, _) => Later.Focus();
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_download is not null || !UpdateChannel.SupportsInstall) return;
        using var cancellation = new CancellationTokenSource();
        _download = cancellation;
        Install.IsEnabled = false;
        Later.Content = L.Get("UpdateWindow.CancelDownloadAccessKey");
        DownloadProgress.Value = 0;
        DownloadProgress.Visibility = Visibility.Visible;
        Status.Text = L.Get("UpdateWindow.DownloadingAndChecking");
        Exception? failure = null;
        try
        {
            Stage = await _client.DownloadAsync(_offer, _installed,
                new Progress<int>(value => DownloadProgress.Value = value), cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            Status.Text = L.Get("UpdateWindow.TheDownloadHasBeenCancelledOrTheDeadline");
        }
        catch (Exception error) when (error is HttpRequestException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            failure = error;
            Status.Text = L.Get(error is InvalidDataException ? "Dialog.Update.DownloadIntegrity" : "Dialog.Update.DownloadFailed");
        }
        finally
        {
            _download = null;
            Later.Content = L.Get("UpdateWindow.LaterAccessKey");
            Install.IsEnabled = true;
            DownloadProgress.Visibility = Visibility.Collapsed;
        }

        if (cancellation.IsCancellationRequested)
        {
            Stage?.Clean();
            Stage = null;
            Close();
        }
        else if (failure is not null)
        {
            MonetaDialog.Show(this, Status.Text, Title, kind: DialogKind.Error, details: failure.Message);
        }
        else if (Stage is { } stage)
        {
            if (MonetaDialog.Show(this, L.Format("Dialog.Update.InstallReady", _offer.Manifest.Version), Title,
                DialogButtons.ConfirmCancel, DialogKind.Confirmation) == DialogChoice.Confirm)
            {
                DialogResult = true;
            }
            else
            {
                stage.Clean();
                Stage = null;
                Status.Text = L.Get("Updates.TheInstallationHasBeenCancelled");
            }
        }
    }

    private void Later_Click(object sender, RoutedEventArgs e) => Close();

    private void Notes_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0 || (Keyboard.Modifiers & ModifierKeys.Control) != 0) return;
        var scrollViewer = ResolveNotesScrollViewer();
        if (scrollViewer is null || scrollViewer.ScrollableHeight <= 0) return;

        // WPF's FlowDocumentView.MouseWheelDown ignores SystemParameters.WheelScrollLines and
        // e.Delta magnitude, moving only 16 DIPs per wheel notch. Honor standard Windows scroll
        // lines (including -1 = one screen) and high-resolution precision touchpad deltas.
        var lineHeight = Notes.Document is { LineHeight: > 0 } doc && !double.IsNaN(doc.LineHeight)
            ? doc.LineHeight
            : 20.0;
        var wheelLines = SystemParameters.WheelScrollLines;
        var stepPerNotch = wheelLines < 0
            ? Math.Max(lineHeight, scrollViewer.ViewportHeight - lineHeight)
            : Math.Max(1, wheelLines) * lineHeight;
        var deltaOffset = -(e.Delta / (double)Mouse.MouseWheelDeltaForOneLine) * stepPerNotch;
        var baseOffset = _pendingVerticalOffset ?? scrollViewer.VerticalOffset;
        var targetOffset = Math.Clamp(baseOffset + deltaOffset, 0.0, scrollViewer.ScrollableHeight);
        _pendingVerticalOffset = targetOffset;
        scrollViewer.ScrollToVerticalOffset(targetOffset);
        e.Handled = true;
    }

    private ScrollViewer? ResolveNotesScrollViewer()
    {
        if (_notesScrollViewer is not null) return _notesScrollViewer;
        var found = Notes.Template?.FindName("PART_ContentHost", Notes) as ScrollViewer
            ?? FindVisualDescendant<ScrollViewer>(Notes);
        if (found is not null)
        {
            found.ScrollChanged += (_, _) => _pendingVerticalOffset = null;
            _notesScrollViewer = found;
        }
        return _notesScrollViewer;
    }

    private static T? FindVisualDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            if (FindVisualDescendant<T>(child) is { } nested) return nested;
        }
        return null;
    }

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    public void ForceCloseForLock()
    {
        _forceClosing = true;
        try { _download?.Cancel(); } catch (ObjectDisposedException) { }
        try { Close(); } catch (InvalidOperationException) { }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_forceClosing && _download is not null)
        {
            e.Cancel = true;
            _download.Cancel();
        }
        base.OnClosing(e);
    }
}
