using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Moneta.Core;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class AttachmentsWindow : Window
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
        Refresh();
    }

    private void Refresh()
    {
        try
        {
            var items = _workspace.GetAttachmentsForTransaction(_transactionId);
            FilesGrid.ItemsSource = items.Select(i => new RowItem(i,
                i.IsStagedRemove ? L.Get("Attachments.StatusPendingRemove")
                : i.IsStagedAdd ? L.Get("Attachments.StatusPendingAdd")
                : i.IsStagedRename ? L.Get("Attachments.StatusPendingRename")
                : L.Get("Attachments.StatusSaved"))).ToArray();
            var cap = _workspace.GetAttachmentCapacity();
            CapacityText.Text = L.Format("Attachments.CapacitySummary",
                AttachmentCapacity.FormatBytes(cap.TotalAttachmentBytes),
                AttachmentCapacity.FormatBytes(cap.MaxAttachmentBytes),
                cap.TotalCount, cap.MaxCount);
            FileLimitText.Text = cap.IsProtected
                ? L.Format("Attachments.FileEstimate", AttachmentCapacity.FormatBytes(cap.EstimatedFileBytes), AttachmentCapacity.FormatBytes(cap.MaxFileBytes))
                : L.Format("Attachments.MaxSingle", AttachmentCapacity.FormatBytes(MonetaFile.MaxAttachmentBytes));
            CapacityBar.Value = cap.MaxAttachmentBytes > 0 ? Math.Min(100d, 100d * cap.TotalAttachmentBytes / cap.MaxAttachmentBytes) : 0;
            CapacityBar.SetResourceReference(ForegroundProperty, cap.NearLimit ? "NegativeBrush" : "AccentBrush");
            StatusText.Text = cap.NearLimit ? L.Get("Security.CapacityNearLimit") : L.Get("Attachments.SaveWithTransactionNotice");
            UpdateButtons();
        }
        catch (Exception ex) when (ex is DocumentException or IOException or InvalidOperationException)
        {
            StatusText.Text = ex.Message;
        }
    }

    private RowItem? Selected => FilesGrid.SelectedItem as RowItem;

    private void Selection_Changed(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void UpdateButtons()
    {
        var row = Selected;
        var has = row is not null;
        var pending = row?.Item is { IsStagedAdd: true } or { IsStagedRename: true } or { IsStagedRemove: true };
        RenameBtn.IsEnabled = !_readOnly && has && row!.Item.IsStagedRemove == false;
        RemoveBtn.IsEnabled = !_readOnly && has && row!.Item.IsStagedRemove == false;
        UndoBtn.IsEnabled = !_readOnly && has && pending;
        ExportBtn.IsEnabled = has && row!.Item.IsStagedRemove == false;
        OpenBtn.IsEnabled = has && row!.Item.IsStagedRemove == false;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = L.Get("Attachments.ChooseFiles"),
            Filter = L.Get("Attachments.FileFilter"),
            Multiselect = true,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        int added = 0;
        foreach (var file in dialog.FileNames)
        {
            try
            {
                var content = AttachmentCapacity.ReadBoundedFile(file);
                try { _workspace.StageAttachmentAdd(_transactionId, Path.GetFileName(file), content); added++; }
                catch { PasswordPolicy.ZeroBytes(content); throw; }
            }
            catch (Exception ex) when (ex is DocumentException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                MonetaDialog.Show(this, $"{Path.GetFileName(file)}: {ex.Message}", Title, DialogButtons.Ok, DialogKind.Warning);
                break;
            }
        }
        Refresh();
        if (added > 0) StatusText.Text = L.Format("Attachments.AddedCount", added);
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (Selected?.Item is not { } item) return;
        var nextName = PromptWindow.Ask(this, L.Get("Attachments.RenameTitle"), L.Get("Attachments.RenamePrompt"), item.Name);
        if (nextName is null) return;
        try
        {
            _workspace.StageAttachmentRename(item.Id, _transactionId, nextName);
            Refresh();
        }
        catch (Exception ex) when (ex is DocumentException or ArgumentException)
        {
            MonetaDialog.Show(this, ex.Message, Title, DialogButtons.Ok, DialogKind.Warning);
        }
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (Selected?.Item is not { } item) return;
        _workspace.StageAttachmentRemove(item.Id, _transactionId);
        Refresh();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (Selected?.Item is not { } item) return;
        _workspace.UndoStagedAttachmentEdit(item.Id);
        Refresh();
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (Selected?.Item is not { } item) return;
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
        if (dialog.ShowDialog(this) != true) return;
        if (File.Exists(dialog.FileName))
        {
            MonetaDialog.Show(this, L.Get("Attachments.DestinationExists"), Title, DialogButtons.Ok, DialogKind.Warning);
            return;
        }
        var created = false;
        try
        {
            using (var output = new FileStream(dialog.FileName, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                _workspace.CopyAttachmentTo(item.Id, output);
                output.Flush(flushToDisk: true);
            }
            StatusText.Text = L.Get("Attachments.Exported");
        }
        catch (Exception ex) when (ex is DocumentException or IOException or UnauthorizedAccessException)
        {
            if (created) try { File.Delete(dialog.FileName); } catch { }
            MonetaDialog.Show(this, ex.Message, Title, DialogButtons.Ok, DialogKind.Warning);
        }
    }

    private void OpenExternal_Click(object sender, RoutedEventArgs e)
    {
        if (Selected?.Item is not { } item) return;
        var warning = L.Get("Attachments.ExternalOpenWarning");
        if (_workspace.DisclosureWarning(Disclosure.Attachment) is { } disclosure)
            warning = disclosure + "\n\n" + warning;
        if (MonetaDialog.Show(this, warning, Title, DialogButtons.ConfirmCancel, DialogKind.Warning) != DialogChoice.Confirm)
            return;
        try
        {
            var tempFile = _tempManager.StageForExternalOpen(item.Name, stream => _workspace.CopyAttachmentTo(item.Id, stream));
            Process.Start(new ProcessStartInfo(tempFile) { UseShellExecute = true });
            StatusText.Text = L.Get("Attachments.OpenedExternally");
        }
        catch (Exception ex) when (ex is DocumentException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            MonetaDialog.Show(this, ex.Message, Title, DialogButtons.Ok, DialogKind.Warning);
        }
    }
}
