using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

public partial class MainWindow : Window
{
    private readonly DocumentWorkspace _workspace;
    private readonly bool _persistWindowPreferences;
    private bool _busy;
    private bool _allowClose;
    private bool _closingPrompt;
    private string? _operation;

    public MainWindow()
        : this(new BackupLibrary(), () => App.Settings.Current.Backups)
    {
    }

    internal MainWindow(BackupLibrary backupLibrary, Func<BackupPolicy> backupPolicy,
        DocumentWorkspace? workspace = null, bool persistWindowPreferences = true,
        AttachmentTempManager? attachmentTemps = null)
    {
        _backupLibrary = backupLibrary;
        _readBackupPolicy = backupPolicy;
        _attachmentTemps = attachmentTemps ?? new AttachmentTempManager();
        _workspace = workspace ?? new DocumentWorkspace(
            () => App.Settings.Current.RegisterNewestFirst,
            () => App.Settings.Current.ActiveCurrencyCodes,
            () => TimeSpan.FromMinutes(App.Settings.Current.AutoLockMinutes),
            beforeInactivityLock: _ => CaptureAndStageDraftOnDispatcher());
        _persistWindowPreferences = persistWindowPreferences;
        InitializeComponent();
        InitializeRegisterColumns();
        InitializeSecurity();
        MonetaCaption.Attach(this);
        if (_persistWindowPreferences) RestoreWindowGeometry();
        WindowWorkArea.Attach(this);
        ApplyRegisterDensity();
        InitializeBackups();
        _workspace.Changed += (_, _) =>
        {
            if (Dispatcher.CheckAccess()) UpdateDocumentState();
            else Dispatcher.BeginInvoke(UpdateDocumentState);
        };
        App.Rates.Changed += Rates_Changed;
        Closed += (_, _) =>
        {
            _windowClosed = true;
            App.Rates.Changed -= Rates_Changed;
            _rateSelection?.Cancel();
            if (_columnSaveTimer.IsEnabled) { _columnSaveTimer.Stop(); SaveRegisterColumnLayout(); }
            DisposeRegisterColumns();
            if (_persistWindowPreferences) SaveWindowGeometry();
        };
        PropertyChangedEventManager.AddHandler(L.Current, LanguageChanged, nameof(L.CultureName));
        UpdateDocumentState();
    }

    private bool RestoreWindowGeometry()
    {
        var settings = App.Settings.Current;
        if (settings.WindowWidth is not { } width || settings.WindowHeight is not { } height ||
            settings.WindowLeft is not { } left || settings.WindowTop is not { } top ||
            !WindowPlacement.IsUsable(left, top, width, height)) return false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = left;
        Top = top;
        Width = width;
        Height = height;
        if (settings.WindowMaximized)
            Loaded += (_, _) => WindowState = WindowState.Maximized;
        return true;
    }

    private void SaveWindowGeometry()
    {
        var maximized = WindowState == WindowState.Maximized;
        var bounds = maximized || WindowState == WindowState.Minimized
            ? RestoreBounds
            : new Rect(Left, Top, ActualWidth, ActualHeight);
        if (!WindowPlacement.IsUsable(bounds.Left, bounds.Top, bounds.Width, bounds.Height)) return;
        App.SaveWindowGeometry(bounds.Left, bounds.Top, bounds.Width, bounds.Height, maximized);
    }

    private void LanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        ApplyRateState();
        _workspace.Model?.RefreshDisplayLanguage();
        QuickTransaction.RefreshLanguage();
        RefreshDocumentLabels();
        ApplySignedRegisterAmount();
        RefreshBackupUi();
        RefreshScheduleReminder();
    }

    private void UpdateDocumentState()
    {
        if (_workspace.IsLocked)
        {
            StartPanel.Visibility = Visibility.Collapsed;
            AccountRegisterLayout.Visibility = Visibility.Collapsed;
            ToolbarDocumentSelector.Visibility = Visibility.Collapsed;
            LockedOverlay.Visibility = Visibility.Visible;
            Title = "Moneta — " + L.Get("Security.LockedTitle");
            IsEnabled = !_busy && !_stopBackupRequests;
            RefreshBackupUi();
            CommandManager.InvalidateRequerySuggested();
            return;
        }
        UpdateRegisterSearch();
        if (!ReferenceEquals(DataContext, _workspace.Model))
        {
            if (DataContext is MainViewModel previous)
            {
                PropertyChangedEventManager.RemoveHandler(previous, DraftHistoryChanged, nameof(MainViewModel.UndoDraftDescription));
                PropertyChangedEventManager.RemoveHandler(previous, RateTarget_Changed, nameof(MainViewModel.DisplayCurrency));
                PropertyChangedEventManager.RemoveHandler(previous, RefreshExtraColumns, nameof(MainViewModel.ExtraFieldDefinitions));
            }
            DataContext = _workspace.Model;
            if (_workspace.Model is { } current)
            {
                PropertyChangedEventManager.AddHandler(current, DraftHistoryChanged, nameof(MainViewModel.UndoDraftDescription));
                PropertyChangedEventManager.AddHandler(current, RateTarget_Changed, nameof(MainViewModel.DisplayCurrency));
                PropertyChangedEventManager.AddHandler(current, RefreshExtraColumns, nameof(MainViewModel.ExtraFieldDefinitions));
                ScrubProtectedSettingsIfNeeded(current);
            }
            else
            {
                _lastScrubbedProtectedDocId = Guid.Empty;
            }
            RateTarget_Changed(this, new(nameof(MainViewModel.DisplayCurrency)));
            QuickTransaction.SetDocument(_workspace.Model, _workspace.IsProtected);
            RefreshExtraColumns();
            if (_workspace.Model is { IsDemo: false } opened && opened.Schedules.Any(x => x.Automatic))
                Dispatcher.InvokeAsync(() => OfferAutomatic(opened), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
        RefreshDocumentLabels();
        ApplyRegisterColumnLayoutForCurrentDocument();
        ApplyRateState();
        IsEnabled = !_busy && !_stopBackupRequests;
        UpdateBackupContext();
        RefreshScheduleReminder();
        CommandManager.InvalidateRequerySuggested();
    }

    private int _toolbarDensity = -1;
    private void Toolbar_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        int density = e.NewSize.Width switch { >= 1390 => 2, >= 1150 => 1, _ => 0 };
        if (_toolbarDensity == density) return;
        _toolbarDensity = density;
        Resources["ToolPadding"] = new Thickness(6 + density * 3, 3, 6 + density * 3, 3);
        Resources["ToolSpacing"] = new Thickness(1 + density, 0, 1 + density, 0);
    }

    private void RefreshDocumentLabels()
    {
        if (_workspace.IsLocked)
        {
            StartPanel.Visibility = Visibility.Collapsed;
            AccountRegisterLayout.Visibility = Visibility.Collapsed;
            ToolbarDocumentSelector.Visibility = Visibility.Collapsed;
            LockedOverlay.Visibility = Visibility.Visible;
            Title = "Moneta — " + L.Get("Security.LockedTitle");
            return;
        }
        var model = _workspace.Model;
        var caption = model is null ? L.Get("MainWindow.NoDocumentOpen") : model.IsDemo ? L.Get("MainWindow.DemonstrationInMemory") : model.DocumentName;
        var state = _workspace.HasUnsavedChanges ? L.Get("MainWindow.NotRegistered") : _workspace.FilePath is not null ? L.Get("MainWindow.Registered") : "";
        Title = $"Moneta — {caption}{(_workspace.HasUnsavedChanges ? " *" : "")}";
        var empty = model is null || model.Accounts.Count == 0;
        StartPanel.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        AccountRegisterLayout.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        StartTitle.Text = caption;
        StartNew.Visibility = model is null ? Visibility.Visible : Visibility.Collapsed;
        StartAccount.Visibility = model is null ? Visibility.Collapsed : Visibility.Visible;
        ToolbarDocumentSelector.Visibility = model is null ? Visibility.Collapsed : Visibility.Visible;
        var hasActivity = _busy && _operation is not null;
        DocumentActivityLabel.Text = _operation ?? "";
        DocumentActivityProgress.Visibility = DocumentActivityLabel.Visibility = hasActivity ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Visibility = DevelopmentNotice.Visibility = SecondaryActivityPanel.Visibility =
            hasActivity ? Visibility.Collapsed : Visibility.Visible;
        DocumentCaption.Text = caption + state;
        DocumentCaption.ToolTip = _workspace.FilePath ?? caption + state;
        AccountsSelector.ToolTip = L.Get("MainWindow.ChooseAnAccountOfTheDocumentDisplayed");
        DevelopmentNotice.Text = model is null ? L.Get("MainWindow.DevelopmentVersionOpenOrCreateADocument")
            : model.IsDemo ? L.Get("MainWindow.DevelopmentVersionFictitiousData")
            : model.DraftHistoryNotice is { Length: > 0 } notice ? notice
            : !model.PendingReconciliations.IsEmpty ? L.Get("MainWindow.DraftApproachCtrlSBeforeChangingTransactions")
            : _workspace.HasUnsavedChanges ? L.Get("MainWindow.DraftCtrlSForLongTermRecording")
            : L.Get("MainWindow.DevelopmentLocalDocumentRegistered");
        RefreshRegisterDateHeader();
    }

    private void Available_CanExecute(object sender, CanExecuteRoutedEventArgs e) { e.CanExecute = !_busy; e.Handled = true; }
    private void Save_CanExecute(object sender, CanExecuteRoutedEventArgs e) { e.CanExecute = !_busy && _workspace.CanSave; e.Handled = true; }
    private void AddAccount_CanExecute(object sender, CanExecuteRoutedEventArgs e) { e.CanExecute = !_busy && _workspace.Model is not null; e.Handled = true; }
    private void Backup_CanExecute(object sender, CanExecuteRoutedEventArgs e) { e.CanExecute = !_busy && _workspace.CanSave; e.Handled = true; }

    private bool CanEditLedger => !_busy && _workspace.Model is
        { IsDemo: false, SelectedAccount.Account.IsArchived: false, PendingReconciliations.IsEmpty: true };
    private void NewTransaction_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = CanEditLedger;
        e.Handled = true;
    }
    private void SelectedTransaction_CanExecute(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = CanEditLedger && SingleSelectedRow is { Transaction.Status: not ReconciliationStatus.Reconciled };
        e.Handled = true;
    }

    private void AccountSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_busy || _workspace.Model is not { IsApplyingDraftHistory: false } model ||
            sender is not System.Windows.Controls.Primitives.Selector selector || selector.SelectedItem is not AccountSummary selected ||
            ReferenceEquals(selected, model.SelectedAccount)) return;
        try { model.SelectedAccount = selected; }
        catch (Exception error) when (error is DocumentException or ArgumentException or InvalidOperationException or OverflowException)
        {
            // A failed binding setter must never leave one account's caption over another account's rows.
            selector.GetBindingExpression(System.Windows.Controls.Primitives.Selector.SelectedItemProperty)?.UpdateTarget();
            MonetaDialog.Show(this, error.Message, L.Get("MainWindow.MonetaAccountChangeInterrupted"), DialogButtons.Ok, DialogKind.Warning);
        }
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task<bool> RunIo(Action action, string operation)
    {
        _busy = true;
        _operation = operation;
        UpdateDocumentState();
        Cursor = Cursors.Wait;
        try
        {
            using (QuickTransaction.SuppressPrefill())
                await Task.Run(action);
            return true;
        }
        catch (Exception error) when (error is DocumentException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            var msg = error is DocumentException ? error.Message : L.Get("MainWindow.TheTransactionDidNotSucceedMemoryChangesAre");
            if (SaveErrorNotificationForTests is { } notify) notify(msg);
            else MonetaDialog.Show(this, msg, L.Get("MainWindow.MonetaTransactionInterrupted"), DialogButtons.Ok, DialogKind.Warning);
            return false;
        }
        finally
        {
            _busy = false;
            _operation = null;
            Cursor = null;
            UpdateDocumentState();
        }
    }

    private static SaveFileDialog Destination(string title, string? fileName = null) => new()
    {
        Title = title + L.Get("MainWindow.ChooseANewFile"),
        Filter = L.Get("Common.DocumentMonetaMonetaMoneta"),
        DefaultExt = ".moneta", AddExtension = true, OverwritePrompt = false,
        CheckPathExists = true, FileName = fileName ?? L.Get("MainWindow.DefaultFileName")
    };

    private async Task<bool> SaveAsync(bool saveAs = false, Window? dialogOwner = null)
    {
        if (!_workspace.CanSave) return false;
        string? path = null;
        char[]? newPassword = null;
        try
        {
            if (saveAs || _workspace.FilePath is null)
            {
                var dialog = Destination(saveAs ? L.Get("Common.SaveAs") : L.Get("MainWindow.SaveDocument"));
                if (dialog.ShowDialog(dialogOwner ?? this) != true) return false;
                path = dialog.FileName;
                if (_workspace.IsProtected)
                {
                    var pwdDialog = new PasswordDialog(PasswordDialogMode.Create,
                        heading: L.Get("Security.SaveProtectedAsTitle"),
                        description: L.Get("Security.SaveProtectedAsDescription")) { Owner = dialogOwner ?? this };
                    if (pwdDialog.ShowDialog() != true) return false;
                    newPassword = pwdDialog.TakePassword();
                }
            }
            var outcome = SaveState.Failed;
            var hadChanges = true;
            string? savedCopyName = null;
            var ok = await RunIo(() =>
            {
                var result = _workspace.SaveWithOutcome(path, newPassword);
                outcome = result.State;
                hadChanges = result.HadChanges;
                if (result.IsNewCopy && result.SavedPath is not null)
                    savedCopyName = Path.GetFileName(result.SavedPath);
            }, L.Get("MainWindow.Saving"));
            if (!ok) return false;
            if (outcome == SaveState.CommittedThenLocked)
            {
                NotifySaveCommittedBeforeLock(savedCopyName);
                return true;
            }
            if (outcome == SaveState.Committed && hadChanges)
                _ = RequestBackup(BackupKind.AfterSave);
            return outcome == SaveState.Committed;
        }
        finally { PasswordPolicy.ZeroChars(newPassword); }
    }

    internal Func<DialogChoice>? UnvalidatedQuickEntryPromptForTests { get; set; }
    internal Func<DialogChoice>? PendingChangesPromptForTests { get; set; }
    internal Func<Moneta.Updates.UpdateStage, Task<bool>>? StartUpdateHostForTests { get; set; }
    internal Func<Moneta.Updates.UpdateStage, bool>? AuthorizeUpdateForTests { get; set; }
    internal Action<string>? SaveErrorNotificationForTests { get; set; }
    internal Action<string>? LockedDraftWarningForTests { get; set; }

    private async Task<bool> ConfirmReplacement()
    {
        if (_workspace.IsLocked && _workspace.HasDraft)
        {
            if (LockedDraftWarningForTests is { } warn) warn(L.Get("Security.UnlockToResolveDraft"));
            else MonetaDialog.Show(this, L.Get("Security.UnlockToResolveDraft"), L.Get("Security.LockedTitle"), DialogButtons.Ok, DialogKind.Warning);
            return false;
        }
        if (QuickTransaction.HasUnvalidatedInput)
        {
            var quickChoice = UnvalidatedQuickEntryPromptForTests?.Invoke()
                ?? MonetaDialog.Show(this, L.Get("QuickEntry.DiscardBeforeClosing"), L.Get("QuickEntry.Name"), DialogButtons.YesNo, DialogKind.Question);
            if (quickChoice != DialogChoice.Yes) return false;
        }
        if (!_workspace.HasUnsavedChanges) return true;
        var answer = PendingChangesPromptForTests?.Invoke()
            ?? MonetaDialog.Show(this, L.Get("MainWindow.ThisDocumentContainsUnrecordedChangesDoYouWant"), L.Get("MainWindow.MonetaPendingChanges"), DialogButtons.SaveDiscardCancel, DialogKind.Question);
        if (answer == DialogChoice.No)
        {
            if (_workspace.IsProtected && !_workspace.IsLocked) _workspace.ConfirmDraftSavedOrDiscarded();
            return true;
        }
        return answer == DialogChoice.Yes && await SaveAsync();
    }

    private async void New_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        var dialog = new NewDocumentWindow { Owner = this };
        char[]? password = null;
        try
        {
            if (dialog.ShowDialog() != true || !await ConfirmReplacement()) return;
            var name = dialog.FolderName;
            if (!dialog.IsProtectedSelected)
            {
                await RunIo(() => _workspace.New(name), L.Get("MainWindow.NewDocument"));
                return;
            }
            password = dialog.TakePassword();
            var target = Destination(L.Get("Security.CreateProtectedDestinationTitle"), name + ".moneta");
            if (target.ShowDialog(this) != true) return;
            var ok = await RunIo(() => _workspace.NewProtected(name, target.FileName, password), L.Get("Security.CreatingProtected"));
            if (ok) _lockedFolderLabel = Path.GetFileName(target.FileName);
        }
        finally
        {
            PasswordPolicy.ZeroChars(password);
            dialog.ClearSensitiveState();
        }
    }

    private async void Open_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = L.Get("MainWindow.OpenAFinancialDocument"), Filter = L.Get("MainWindow.MonetaDocumentsMonetaMonetaBankperfectFilesBpBp"), CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        if (string.Equals(Path.GetExtension(dialog.FileName), ".bp", StringComparison.OrdinalIgnoreCase))
        {
            await ShowBankPerfectImportAsync(dialog.FileName);
            return;
        }
        await OpenMonetaAsync(dialog.FileName);
    }

    private Task OpenMonetaAsync(string path) => OpenIdentifiedAsync(path);

    private async Task OpenPlainMonetaAsync(string path)
    {
        if (string.Equals(path, _workspace.FilePath, StringComparison.OrdinalIgnoreCase) || !await ConfirmReplacement()) return;
        // Inspect the candidate without closing or merging the current folder.
        var migration = false;
        await RunIo(() =>
        {
            try { _workspace.Open(path); }
            catch (DocumentException error) when (error.Error == DocumentError.MigrationRequired) { migration = true; }
        }, L.Get("MainWindow.CheckingAndOpening"));
        if (!migration) return;

        var policy = _readBackupPolicy();
        MigrationAssessment? assessment = null;
        if (!await RunIo(() => assessment = InPlaceMigration.Assess(path, policy), L.Get("MainWindow.CheckingAndOpening")) || assessment is null)
            return;
        if (assessment.RequiresRecoveryFirst && assessment.Recovery is { } pendingRecovery)
        {
            var recDialog = new RecoveryDialog(pendingRecovery) { Owner = this };
            recDialog.ShowDialog();
            return;
        }

        var migDialog = new MigrationDialog(assessment, policy, async (progress, ct) =>
        {
            InPlaceMigrationResult? done = null;
            await Task.Run(() => done = _workspace.OpenMigratedInPlace(path, policy, progress, ct), ct);
            return done!;
        }) { Owner = this };

        if (migDialog.ShowDialog() != true) return;
        if (migDialog.Outcome == MigrationDialogOutcome.MigratedInPlace && migDialog.CompletedMigration is { } result)
        {
            UpdateDocumentState();
            DevelopmentNotice.Text = L.Format("Migration.CompletedNotice", result.PreMigrationBackup.ArchivePath);
            if (!string.IsNullOrWhiteSpace(result.CleanupWarning))
                MonetaDialog.Show(this, result.CleanupWarning, L.Get("Migration.Title"), DialogButtons.Ok, DialogKind.Warning);
            return;
        }
        if (migDialog.Outcome == MigrationDialogOutcome.FallbackToCopy)
        {
            var target = Destination(L.Get("MainWindow.MigratedCopy"), L.Get("MainWindow.FileMigratedMoneta"));
            if (target.ShowDialog(this) == true)
                await RunIo(() => _workspace.OpenMigratedCopy(path, target.FileName), L.Get("MainWindow.MigrationOnANewCopy"));
        }
    }

    private async void ImportBankPerfect_Executed(object sender, ExecutedRoutedEventArgs e)
        => await ShowBankPerfectImportAsync();

    private async Task ShowBankPerfectImportAsync(string? source = null)
    {
        var dialog = new BankPerfectImportWindow(source) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Result is { } result && await ConfirmReplacement())
            await RunIo(() => _workspace.Open(result.Destination), L.Get("MainWindow.OpeningOfTheImportedFile"));
    }

    private async void Save_Executed(object sender, ExecutedRoutedEventArgs e) => await SaveAsync();
    private async void SaveAs_Executed(object sender, ExecutedRoutedEventArgs e) => await SaveAsync(true);
    private async void Demo_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (await ConfirmReplacement()) await RunIo(_workspace.OpenDemo, L.Get("MainWindow.OpeningOfFictitiousData"));
    }
    private async void Backup_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_workspace.HasUnsavedChanges && !await SaveAsync()) return;
        var dialog = Destination(L.Get("Common.SaveDocument"), L.Get("MainWindow.BackupMoneta"));
        if (dialog.ShowDialog(this) != true) return;
        await _backupWork;
        if (_workspace.IsProtected)
        {
            if (await RunIo(() => _workspace.BackupProtected(dialog.FileName), L.Get("MainWindow.SqliteBackupAndVerification")))
                MonetaDialog.Show(this, L.Get("Security.ProtectedBackupCreated"), L.Get("MainWindow.MonetaBackup"), kind: DialogKind.Success);
            return;
        }
        if (await RunIo(() => _workspace.Backup(dialog.FileName), L.Get("MainWindow.SqliteBackupAndVerification")))
            MonetaDialog.Show(this, L.Get("MainWindow.CheckedConsistentBackupKeepTogetherTheMonetaFile"), L.Get("MainWindow.MonetaBackup"), kind: DialogKind.Success);
    }
    private async void Restore_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        var source = new OpenFileDialog { Title = L.Get("MainWindow.ChooseAMonetaBackupWithItsManifest"), Filter = L.Get("MainWindow.MonetaBackupMonetaMoneta"), CheckFileExists = true };
        if (source.ShowDialog(this) != true) return;
        MonetaFormat format;
        try { format = MonetaFile.Identify(source.FileName); }
        catch (Exception ex) when (ex is DocumentException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            MonetaDialog.Show(this, ex.Message, L.Get("MainWindow.MonetaTransactionInterrupted"), DialogButtons.Ok, DialogKind.Warning);
            return;
        }
        if (format == MonetaFormat.ProtectedBackup)
        {
            await RestoreProtectedAsync(source.FileName);
            return;
        }
        var target = Destination(L.Get("MainWindow.RestoreToANewDocument"), L.Get("Common.DocumentRestoredMoneta"));
        if (target.ShowDialog(this) != true) return;
        if (await RunIo(() => DocumentWorkspace.Restore(source.FileName, target.FileName), L.Get("MainWindow.RestorationReopeningAndComparison")))
            MonetaDialog.Show(this, L.Get("MainWindow.TheNewCopyHasBeenReopenedAndVerified"), L.Get("MainWindow.MonetaVerifiedRestoration"), kind: DialogKind.Success);
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (_allowClose) { base.OnClosing(e); return; }
        e.Cancel = true;
        base.OnClosing(e);
        if (_busy || _closingPrompt) return;
        _closingPrompt = true;
        var update = _pendingUpdate;
        var authorized = false;
        try
        {
            if (!await ConfirmReplacement()) return;
            _stopBackupRequests = true;
            _backupTimer.Stop();
            // Once the close decision is made, no new draft can be entered while waiting.
            IsEnabled = false;
            RefreshBackupUi();
            await _backupWork;
            ReportBackupFailuresOnExit();
            if ((update is null || await StartUpdateHostAsync(update)) && await RunIo(_workspace.Dispose, L.Get("MainWindow.ClosingTheDocument")))
            {
                authorized = update is not null && AuthorizeUpdate(update);
                _allowClose = true;
                // The original Closing event must return even when the awaited work completes inline.
                _ = Dispatcher.BeginInvoke(new Action(Close));
            }
            else
            {
                _stopBackupRequests = false;
                _backupTimer.Start();
                UpdateDocumentState();
            }
        }
        finally
        {
            _pendingUpdate = null;
            if (!authorized) update?.Clean();
            _closingPrompt = false;
        }
    }

    private void Close_Executed(object sender, ExecutedRoutedEventArgs e) => Close();
    private void About_Executed(object sender, ExecutedRoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();
    private void Settings_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        var window = new SettingsWindow(DescribeBackup, _workspace.SavedSnapshot is null ? null : ShowBackupHistory) { Owner = this };
        if (window.ShowDialog() == true) UpdateBackupContext();
    }
    private void AddAccount_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (DataContext is MainViewModel model) new AccountWindow(model) { Owner = this }.ShowDialog();
    }
    private void NewTransaction_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (CanEditLedger && _workspace.Model is { } model)
        {
            using (QuickTransaction.SuppressPrefill())
                new TransactionWindow(model, workspace: _workspace) { Owner = this }.ShowDialog();
        }
        QuickTransaction.RefreshSuggestions();
        CommandManager.InvalidateRequerySuggested();
    }
    private void EditTransaction_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (CanEditLedger && _workspace.Model is { } model &&
            SingleSelectedRow is { Transaction.Status: not ReconciliationStatus.Reconciled } row)
        {
            using (QuickTransaction.SuppressPrefill())
            {
                if (row.TransferId is { } id) OpenTransfer(id);
                else new TransactionWindow(model, row.Transaction, _workspace, _attachmentTemps) { Owner = this }.ShowDialog();
            }
            QuickTransaction.RefreshSuggestions();
        }
        CommandManager.InvalidateRequerySuggested();
    }
    private void Transaction_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        var origin = e.OriginalSource as DependencyObject;
        while (origin is not null && origin is not DataGridRow)
        {
            if (origin is Button) return;
            origin = origin is System.Windows.Media.Visual
                ? System.Windows.Media.VisualTreeHelper.GetParent(origin) : LogicalTreeHelper.GetParent(origin);
        }
        if (e.OriginalSource is DependencyObject element &&
            ItemsControl.ContainerFromElement(TransactionsGrid, element) is DataGridRow &&
            WindowCommands.EditTransaction.CanExecute(null, TransactionsGrid))
        {
            WindowCommands.EditTransaction.Execute(null, TransactionsGrid);
            e.Handled = true;
        }
    }
    private void PreviousPage_Click(object sender, RoutedEventArgs e) => ChangePage(next: false);
    private void NextPage_Click(object sender, RoutedEventArgs e) => ChangePage(next: true);
    private void ChangePage(bool next)
    {
        if (_busy || _workspace.Model is not { } model) return;
        try
        {
            using (QuickTransaction.SuppressPrefill())
            {
                if (next) model.NextPage(); else model.PreviousPage();
            }
            if (TransactionsGrid.Items.Count > 0) TransactionsGrid.ScrollIntoView(TransactionsGrid.Items[0]);
        }
        catch (Exception error) when (error is DocumentException or InvalidOperationException or OverflowException)
        {
            MonetaDialog.Show(this, error.Message, L.Get("MainWindow.MonetaRegisterUnavailable"), DialogButtons.Ok, DialogKind.Warning);
        }
    }
    private void Theme_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Parameter is string mode) App.ChangeTheme(mode);
        UpdateThemeChecks();
    }
    private void ThemeMenu_Opened(object sender, RoutedEventArgs e) => UpdateThemeChecks();
    private void UpdateThemeChecks()
    {
        LightThemeItem.IsChecked = App.ThemeController.CurrentMode == "Light";
        DarkThemeItem.IsChecked = App.ThemeController.CurrentMode == "Dark";
    }
    private void Unavailable_CanExecute(object sender, CanExecuteRoutedEventArgs e) { e.CanExecute = false; e.Handled = true; }
    private void TransactionSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_busy && e.Source == TransactionsGrid && _workspace.Model is { } model)
        {
            if (TransactionsGrid.SelectedItems.Count == 1 &&
                TransactionsGrid.CurrentItem is LedgerRow current && model.Rows.Contains(current) &&
                TransactionsGrid.SelectedItems.Contains(current))
            {
                model.SelectedRow = current;
                QuickTransaction.PrefillFromRow(current);
            }
            else if (TransactionsGrid.SelectedItems.Count == 1 &&
                     TransactionsGrid.SelectedItem is LedgerRow row && model.Rows.Contains(row))
            {
                model.SelectedRow = row;
                QuickTransaction.PrefillFromRow(row);
            }
            else if (TransactionsGrid.SelectedItems.Count > 1)
            {
                if (TransactionsGrid.SelectedItem is LedgerRow anchor && model.Rows.Contains(anchor))
                    model.SelectedRow = anchor;
                QuickTransaction.PrefillFromRow(null);
            }
            else if (model.SelectedRow is { } removed && e.RemovedItems.Contains(removed))
            {
                model.SelectedRow = null;
                QuickTransaction.PrefillFromRow(null);
            }
            // ItemsSource replacement removes old row objects. It must not clear the newly anchored selection.
        }
        DetailsText?.ScrollToHome();
        CommandManager.InvalidateRequerySuggested();
    }
}
