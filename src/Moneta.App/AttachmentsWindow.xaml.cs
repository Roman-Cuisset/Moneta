using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Moneta.Core;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class AttachmentsWindow : Window, ILockClosable
{
    private sealed record RowItem(AttachmentViewItem Item, string StatusText)
    {
        public string Name => Item.Name;
        public string Extension => Item.Extension;
        public string SizeLabel => Item.SizeLabel;
    }

    private readonly DocumentWorkspace _workspace;
    private readonly AttachmentTempManager _tempManager;
    private readonly Guid _transactionId;
    private readonly bool _readOnly;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _refreshCts;
    private bool _busy;
    private bool _closed;

    public AttachmentsWindow(DocumentWorkspace workspace, AttachmentTempManager tempManager, Guid transactionId,
        string operationSummary, bool readOnly = false)
    {
        _workspace = workspace;
        _tempManager = tempManager;
        _transactionId = transactionId;
        _readOnly = readOnly;
        InitializeComponent();
        OperationLabel.Text = operationSummary;
        AddBtn.IsEnabled = !readOnly;
        Closed += (_, _) =>
        {
            _closed = true;
            _refreshCts?.Cancel();
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
        _ = RefreshAsync();
    }

    public void ForceCloseForLock()
    {
        _closed = true;
        try { _refreshCts?.Cancel(); } catch (ObjectDisposedException) { }
        try { _lifetime.Cancel(); } catch (ObjectDisposedException) { }
        FilesGrid.ItemsSource = null;
        try { Close(); } catch (InvalidOperationException) { }
    }

    private async Task RefreshAsync(string? overrideStatus = null)
    {
        if (_closed || _workspace.IsLocked) return;
        _refreshCts?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _refreshCts = request;
        var token = request.Token;
        try
        {
            var (items, cap) = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                var list = _workspace.GetAttachmentsForTransaction(_transactionId);
                token.ThrowIfCancellationRequested();
                var capacity = _workspace.GetAttachmentCapacity();
                return (list, capacity);
            }, token);
            if (_closed || !ReferenceEquals(_refreshCts, request) || token.IsCancellationRequested || _workspace.IsLocked)
                return;
            var selectedId = Selected?.Item.Id;
            var rows = items.Select(i => new RowItem(i,
                i.IsStagedRemove ? L.Get("Attachments.StatusPendingRemove")
                : i.IsStagedAdd ? L.Get("Attachments.StatusPendingAdd")
                : i.IsStagedRename ? L.Get("Attachments.StatusPendingRename")
                : L.Get("Attachments.StatusSaved"))).ToArray();
            FilesGrid.ItemsSource = rows;
            if (selectedId is { } id)
                FilesGrid.SelectedItem = rows.FirstOrDefault(r => r.Item.Id == id);
            CapacityText.Text = L.Format("Attachments.CapacitySummary",
                AttachmentCapacity.FormatBytes(cap.TotalAttachmentBytes),
                AttachmentCapacity.FormatBytes(cap.MaxAttachmentBytes),
                cap.TotalCount, cap.MaxCount);
            FileLimitText.Text = cap.IsProtected
                ? L.Format("Attachments.FileEstimate", AttachmentCapacity.FormatBytes(cap.EstimatedFileBytes), AttachmentCapacity.FormatBytes(cap.MaxFileBytes))
                : L.Format("Attachments.MaxSingle", AttachmentCapacity.FormatBytes(MonetaFile.MaxAttachmentBytes));
            CapacityBar.Value = cap.MaxAttachmentBytes > 0 ? Math.Min(100d, 100d * cap.TotalAttachmentBytes / cap.MaxAttachmentBytes) : 0;
            CapacityBar.SetResourceReference(ForegroundProperty, cap.NearLimit ? "NegativeBrush" : "AccentBrush");
            StatusText.Text = overrideStatus ?? (cap.NearLimit ? L.Get("Security.CapacityNearLimit") : L.Get("Attachments.SaveWithTransactionNotice"));
            UpdateButtons();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is DocumentException or IOException or InvalidOperationException)
        {
            if (!_closed && ReferenceEquals(_refreshCts, request))
                StatusText.Text = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_refreshCts, request)) _refreshCts = null;
        }
    }

    private RowItem? Selected => FilesGrid.SelectedItem as RowItem;

    private void Selection_Changed(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Cursor = busy ? Cursors.Wait : null;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var row = Selected;
        var has = row is not null;
        var pending = row?.Item is { IsStagedAdd: true } or { IsStagedRename: true } or { IsStagedRemove: true };
        AddBtn.IsEnabled = !_busy && !_readOnly;
        RenameBtn.IsEnabled = !_busy && !_readOnly && has && row!.Item.IsStagedRemove == false;
        RemoveBtn.IsEnabled = !_busy && !_readOnly && has && row!.Item.IsStagedRemove == false;
        UndoBtn.IsEnabled = !_busy && !_readOnly && has && pending;
        ExportBtn.IsEnabled = !_busy && has && row!.Item.IsStagedRemove == false;
        OpenBtn.IsEnabled = !_busy && has && row!.Item.IsStagedRemove == false;
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _closed) return;
        var dialog = new OpenFileDialog
        {
            Title = L.Get("Attachments.ChooseFiles"),
            Filter = L.Get("Attachments.FileFilter"),
            Multiselect = true,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true || _closed) return;
        var files = dialog.FileNames;
        SetBusy(true);
        int added = 0;
        string? failedFile = null;
        string? failedMessage = null;
        try
        {
            var token = _lifetime.Token;
            await Task.Run(() =>
            {
                foreach (var file in files)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        var content = AttachmentCapacity.ReadBoundedFile(file);
                        try { _workspace.StageAttachmentAdd(_transactionId, Path.GetFileName(file), content); added++; }
                        catch { PasswordPolicy.ZeroBytes(content); throw; }
                    }
                    catch (Exception ex) when (ex is DocumentException or IOException or UnauthorizedAccessException or ArgumentException)
                    {
                        failedFile = Path.GetFileName(file);
                        failedMessage = ex.Message;
                        break;
                    }
                }
            }, token);
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (!_closed) SetBusy(false);
        }
        if (_closed) return;
        if (failedFile is not null)
            MonetaDialog.Show(this, $"{failedFile}: {failedMessage}", Title, DialogButtons.Ok, DialogKind.Warning);
        await RefreshAsync(added > 0 ? L.Format("Attachments.AddedCount", added) : null);
    }

    private async void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || Selected?.Item is not { } item) return;
        var nextName = PromptWindow.Ask(this, L.Get("Attachments.RenameTitle"), L.Get("Attachments.RenamePrompt"), item.Name);
        if (nextName is null) return;
        try
        {
            _workspace.StageAttachmentRename(item.Id, _transactionId, nextName);
            await RefreshAsync();
        }
        catch (Exception ex) when (ex is DocumentException or ArgumentException)
        {
            MonetaDialog.Show(this, ex.Message, Title, DialogButtons.Ok, DialogKind.Warning);
        }
    }

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || Selected?.Item is not { } item) return;
        _workspace.StageAttachmentRemove(item.Id, _transactionId);
        await RefreshAsync();
    }

    private async void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || Selected?.Item is not { } item) return;
        _workspace.UndoStagedAttachmentEdit(item.Id);
        await RefreshAsync();
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || Selected?.Item is not { } item) return;
        var warning = _workspace.DisclosureWarning(Disclosure.Attachment) ?? L.Get("Attachments.ExportWarning");
        if (MonetaDialog.Show(this, warning, Title, DialogButtons.ConfirmCancel, DialogKind.Warning) != DialogChoice.Confirm)
            return;
        var ext = Path.GetExtension(item.Name);
        var dialog = new SaveFileDialog
        {
            Title = L.Get("Attachments.Export"),
            FileName = item.Name,
            DefaultExt = ext,
            OverwritePrompt = false,
            CheckPathExists = true
        };
        if (dialog.ShowDialog(this) != true || _closed) return;
        var destination = dialog.FileName;
        if (File.Exists(destination))
        {
            MonetaDialog.Show(this, L.Get("Attachments.DestinationExists"), Title, DialogButtons.Ok, DialogKind.Warning);
            return;
        }
        SetBusy(true);
        var created = false;
        try
        {
            var token = _lifetime.Token;
            await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                created = true;
                _workspace.CopyAttachmentTo(item.Id, output);
                output.Flush(flushToDisk: true);
            }, token);
            if (!_closed) StatusText.Text = L.Get("Attachments.Exported");
        }
        catch (OperationCanceledException)
        {
            if (created) try { File.Delete(destination); } catch { }
        }
        catch (Exception ex) when (ex is DocumentException or IOException or UnauthorizedAccessException)
        {
            if (created) try { File.Delete(destination); } catch { }
            if (!_closed) MonetaDialog.Show(this, ex.Message, Title, DialogButtons.Ok, DialogKind.Warning);
        }
        finally
        {
            if (!_closed) SetBusy(false);
        }
    }

    private async void OpenExternal_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || Selected?.Item is not { } item) return;
        var warning = L.Get("Attachments.ExternalOpenWarning");
        if (_workspace.DisclosureWarning(Disclosure.Attachment) is { } disclosure)
            warning = disclosure + "\n\n" + warning;
        if (MonetaDialog.Show(this, warning, Title, DialogButtons.ConfirmCancel, DialogKind.Warning) != DialogChoice.Confirm)
            return;
        SetBusy(true);
        try
        {
            var token = _lifetime.Token;
            var tempFile = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                return _tempManager.StageForExternalOpen(item.Name, stream => _workspace.CopyAttachmentTo(item.Id, stream));
            }, token);
            if (_closed) return;
            Process.Start(new ProcessStartInfo(tempFile) { UseShellExecute = true });
            StatusText.Text = L.Get("Attachments.OpenedExternally");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is DocumentException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            if (!_closed) MonetaDialog.Show(this, ex.Message, Title, DialogButtons.Ok, DialogKind.Warning);
        }
        finally
        {
            if (!_closed) SetBusy(false);
        }
    }
}
