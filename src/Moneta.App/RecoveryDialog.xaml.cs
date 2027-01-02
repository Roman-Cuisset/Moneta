using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Moneta.Core;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class RecoveryDialog : Window
{
    private sealed class ArtifactRow(RecoveryFileArtifact artifact)
    {
        public RecoveryFileArtifact Artifact { get; } = artifact;
        public string Role => L.Get($"Recovery.Role.{Artifact.Role}");
        public string Summary => Artifact.Summary;
        public string SizeText => Artifact.Length is { } len ? AttachmentCapacity.FormatBytes(len) : "—";
        public string FilePath => Artifact.FilePath;
        public string DisplayPath => FormatReadablePath(Artifact.FilePath);

        private static string FormatReadablePath(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath) || fullPath.Length <= 56) return fullPath;
            var fileName = Path.GetFileName(fullPath);
            var root = Path.GetPathRoot(fullPath) ?? string.Empty;
            var parentDir = Path.GetFileName(Path.GetDirectoryName(fullPath)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) ?? string.Empty);
            if (!string.IsNullOrEmpty(parentDir) && !string.IsNullOrEmpty(fileName))
                return $"{root}…\\{parentDir}\\{fileName}";
            return $"{fullPath[..20]}…{fileName}";
        }
    }

    private readonly RecoveryReport _report;
    private readonly Func<ReadOnlySpan<char>, RecoveryActionKind, string?, string?, RecoveryExecutionResult>? _executor;
    private RecoveryActionKind _selectedAction;

    public RecoveryExecutionResult? Result { get; private set; }

    public RecoveryDialog(
        RecoveryReport report,
        Func<ReadOnlySpan<char>, RecoveryActionKind, string?, string?, RecoveryExecutionResult>? executor = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        _report = report;
        _executor = executor;
        _selectedAction = report.RecommendedAction;

        InitializeComponent();
        HeadlineText.Text = report.Headline;
        ExplanationText.Text = report.Explanation;
        RisksText.Text = report.RisksAndNotes;
        RisksCard.Visibility = string.IsNullOrWhiteSpace(report.RisksAndNotes) ? Visibility.Collapsed : Visibility.Visible;
        TechnicalDetailsText.Text = report.TechnicalDetails;
        DetailsExpander.Visibility = string.IsNullOrWhiteSpace(report.TechnicalDetails) ? Visibility.Collapsed : Visibility.Visible;

        if (report.Status is RecoveryStatus.Ambiguous or RecoveryStatus.CorruptJournal or RecoveryStatus.NeedsRollback)
        {
            HeaderBadge.SetResourceReference(Border.BackgroundProperty, "DangerSurfaceBrush");
            HeaderIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "NegativeBrush");
            HeaderIcon.Data = Geometry.Parse("M2,2 L12,12 M12,2 L2,12");
        }

        var rows = report.PreservedFiles.Select(a => new ArtifactRow(a)).ToArray();
        FilesGrid.ItemsSource = rows;
        if (rows.Length > 0) FilesGrid.SelectedIndex = 0;

        BuildActionRadios(report);
        UpdateExecuteButtonStyle();
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        Loaded += (_, _) => ExecuteButton.Focus();
    }

    private void BuildActionRadios(RecoveryReport report)
    {
        ActionsHost.Children.Clear();
        foreach (var action in report.AvailableActions)
        {
            var radio = new RadioButton
            {
                GroupName = "RecoveryAction",
                Content = new TextBlock { Text = L.Get($"Recovery.Action.{action}"), TextWrapping = TextWrapping.Wrap },
                IsChecked = action == _selectedAction,
                Margin = new Thickness(0, 0, 0, 6),
                Tag = action
            };
            radio.Checked += (_, _) =>
            {
                _selectedAction = action;
                UpdateExecuteButtonStyle();
            };
            ActionsHost.Children.Add(radio);
        }
    }

    private void UpdateExecuteButtonStyle()
    {
        var destructive = _selectedAction == RecoveryActionKind.RollbackToOriginal;
        ExecuteButton.SetResourceReference(StyleProperty, destructive ? "DangerButton" : "PrimaryButton");
        ExecuteButton.IsDefault = !destructive;
        ExecuteButton.IsEnabled = _report.AvailableActions.Count > 0;
    }

    private async void Execute_Click(object sender, RoutedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        string? sourceArtifact = null;
        string? copyDest = null;

        if (_selectedAction == RecoveryActionKind.CopyArtifactToNewFile)
        {
            if (FilesGrid.SelectedItem is not ArtifactRow { Artifact.Exists: true } selected)
            {
                ErrorText.Text = L.Get("MonetaFile.TheRequestedFileDoesNotExist");
                ErrorBanner.Visibility = Visibility.Visible;
                return;
            }
            sourceArtifact = selected.FilePath;
            var save = new SaveFileDialog
            {
                Title = L.Get("Recovery.CopyDialogTitle"),
                Filter = L.Get("Common.DocumentMonetaMonetaMoneta"),
                DefaultExt = ".moneta",
                AddExtension = true,
                OverwritePrompt = false,
                CheckPathExists = true,
                FileName = Path.GetFileNameWithoutExtension(_report.TargetPath) + ".recuperation.moneta"
            };
            if (save.ShowDialog(this) != true) return;
            copyDest = save.FileName;
        }

        if (_selectedAction == RecoveryActionKind.RollbackToOriginal)
        {
            if (MonetaDialog.Show(this,
                L.Get("Recovery.Action.RollbackToOriginal") + Environment.NewLine + Environment.NewLine + _report.RisksAndNotes,
                L.Get("Recovery.Title"), DialogButtons.YesNo, DialogKind.Destructive) != DialogChoice.Yes)
                return;
        }

        char[]? password = null;
        try
        {
            if (_selectedAction == RecoveryActionKind.FinalizeMigratedFile && _report.Journal?.IsProtected == true)
            {
                var pwd = new PasswordDialog(PasswordDialogMode.Unlock,
                    heading: L.Get("Recovery.Title"),
                    description: L.Format("Security.UnlockFileDescription", Path.GetFileName(_report.TargetPath)))
                { Owner = this };
                if (pwd.ShowDialog() != true) return;
                password = pwd.TakePassword();
            }

            ExecuteButton.IsEnabled = false;
            CloseButton.IsEnabled = false;
            Cursor = Cursors.Wait;
            var capturedPwd = password;
            var result = await Task.Run(() =>
                _executor is not null
                    ? _executor(capturedPwd ?? ReadOnlySpan<char>.Empty, _selectedAction, sourceArtifact, copyDest)
                    : MigrationRecovery.Execute(_report.TargetPath, _selectedAction, capturedPwd ?? ReadOnlySpan<char>.Empty, sourceArtifact, copyDest));
            Result = result;
            DialogResult = true;
        }
        catch (Exception ex) when (ex is DocumentException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            ErrorText.Text = ex.Message;
            ErrorBanner.Visibility = Visibility.Visible;
            ExecuteButton.IsEnabled = true;
            CloseButton.IsEnabled = true;
        }
        finally
        {
            PasswordPolicy.ZeroChars(password);
            Cursor = null;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            DialogResult = false;
        }
    }

    private void CopyDetails_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(TechnicalDetailsText.Text);
            CopyStatusText.Text = L.Get("Dialog.Copied");
        }
        catch (ExternalException)
        {
            CopyStatusText.Text = L.Get("Dialog.CopyUnavailable");
        }
    }
}
