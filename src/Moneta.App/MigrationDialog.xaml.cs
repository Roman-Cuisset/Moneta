using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public enum MigrationDialogOutcome
{
    Cancel,
    MigratedInPlace,
    FallbackToCopy
}

public partial class MigrationDialog : Window
{
    private readonly MigrationAssessment _assessment;
    private readonly Func<Action<MigrationStep>, CancellationToken, Task<InPlaceMigrationResult>>? _executeInPlace;
    private CancellationTokenSource? _cts;
    private bool _running;

    public MigrationDialogOutcome Outcome { get; private set; } = MigrationDialogOutcome.Cancel;
    public InPlaceMigrationResult? CompletedMigration { get; private set; }

    public MigrationDialog(
        MigrationAssessment assessment,
        BackupPolicy policy,
        Func<Action<MigrationStep>, CancellationToken, Task<InPlaceMigrationResult>>? executeInPlace = null)
    {
        ArgumentNullException.ThrowIfNull(assessment);
        ArgumentNullException.ThrowIfNull(policy);
        _assessment = assessment;
        _executeInPlace = executeInPlace;

        InitializeComponent();
        SummaryText.Text = L.Format("Migration.Summary", assessment.SourceSchemaVersion, assessment.TargetSchemaVersion);
        TargetPathText.Text = assessment.TargetPath;
        BackupPathText.Text = policy.Destination;

        if (!assessment.CanMigrateInPlace)
        {
            HeaderBadge.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "WarningSurfaceBrush");
            HeaderIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "WarningBrush");
            HeaderIcon.Data = Geometry.Parse("M7,1 L13,13 H1 Z M7,5 V8 M7,10 V10.3");
            BlockedBanner.Visibility = Visibility.Visible;
            BlockedReasonText.Text = assessment.BlockingReason ?? L.Get("Migration.BlockedNotice");
            InPlaceButton.Visibility = Visibility.Collapsed;
            CopyButton.SetResourceReference(StyleProperty, "PrimaryButton");
            CopyButton.IsDefault = true;
            Loaded += (_, _) => CopyButton.Focus();
        }
        else
        {
            InPlaceButton.SetResourceReference(StyleProperty, "PrimaryButton");
            InPlaceButton.IsDefault = true;
            Loaded += (_, _) => InPlaceButton.Focus();
        }

        CopyButton.Visibility = assessment.CanFallbackToCopy ? Visibility.Visible : Visibility.Collapsed;

        var tech = BuildDetails(assessment, policy);
        if (!string.IsNullOrWhiteSpace(tech))
        {
            TechnicalDetailsText.Text = tech;
            DetailsExpander.Visibility = Visibility.Visible;
        }

        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
    }

    internal void SetRunningStepForDisplay(MigrationStep step)
    {
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressStepText.Text = FormatStep(step);
    }

    private static string FormatStep(MigrationStep step) => L.Get($"Migration.Step.{step}");

    private static string BuildDetails(MigrationAssessment assessment, BackupPolicy policy) =>
        string.Join(Environment.NewLine, new[]
        {
            $"Target: {assessment.TargetPath}",
            $"Format: {assessment.Format} | Schema: v{assessment.SourceSchemaVersion} -> v{assessment.TargetSchemaVersion}",
            $"InPlaceEligible: {assessment.CanMigrateInPlace} | CopyFallback: {assessment.CanFallbackToCopy}",
            $"BackupLibraryRoot: {policy.Destination}",
            $"TargetDriveFree: {assessment.AvailableTargetDriveBytes} B (required >= {assessment.RequiredTargetDriveBytes} B)",
            $"BackupDriveFree: {assessment.AvailableBackupDriveBytes} B (required >= {assessment.RequiredBackupDriveBytes} B)",
            string.IsNullOrWhiteSpace(assessment.TechnicalDetails) ? null : $"Diagnostic: {assessment.TechnicalDetails}"
        }.Where(line => line is not null));

    private async void InPlace_Click(object sender, RoutedEventArgs e)
    {
        if (_running || !_assessment.CanMigrateInPlace) return;
        if (_executeInPlace is null)
        {
            Outcome = MigrationDialogOutcome.MigratedInPlace;
            DialogResult = true;
            return;
        }

        _running = true;
        ErrorBanner.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressStepText.Text = FormatStep(MigrationStep.IdentifySource);
        InPlaceButton.IsEnabled = false;
        CopyButton.IsEnabled = false;
        CancelButton.IsEnabled = false;
        Cursor = Cursors.Wait;
        _cts = new CancellationTokenSource();

        try
        {
            var result = await _executeInPlace(step =>
            {
                _ = Dispatcher.BeginInvoke(() => ProgressStepText.Text = FormatStep(step));
            }, _cts.Token);
            CompletedMigration = result;
            Outcome = MigrationDialogOutcome.MigratedInPlace;
            _running = false;
            DialogResult = true;
        }
        catch (Exception ex) when (ex is Moneta.Core.DocumentException or System.IO.IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            _running = false;
            ProgressPanel.Visibility = Visibility.Collapsed;
            ErrorText.Text = ex.Message;
            ErrorBanner.Visibility = Visibility.Visible;
            TechnicalDetailsText.Text = (TechnicalDetailsText.Text + Environment.NewLine + Environment.NewLine + ex).Trim();
            DetailsExpander.Visibility = Visibility.Visible;
            InPlaceButton.IsEnabled = _assessment.CanMigrateInPlace;
            CopyButton.IsEnabled = _assessment.CanFallbackToCopy;
            CancelButton.IsEnabled = true;
            if (_assessment.CanFallbackToCopy) CopyButton.Focus();
        }
        finally
        {
            Cursor = null;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_running) return;
        Outcome = MigrationDialogOutcome.FallbackToCopy;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_running) return;
        Outcome = MigrationDialogOutcome.Cancel;
        DialogResult = false;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_running)
        {
            e.Handled = true;
            Outcome = MigrationDialogOutcome.Cancel;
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

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_running) e.Cancel = true;
        base.OnClosing(e);
    }
}
