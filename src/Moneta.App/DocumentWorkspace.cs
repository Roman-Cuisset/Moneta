using System.ComponentModel;
using System.IO;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Core.Imports;
using Moneta.Infrastructure;
using Moneta.Infrastructure.Storage;

namespace Moneta.App;

// Owns one folder at a time; the view asks save/discard/cancel before replacing it.
public sealed class DocumentWorkspace : IDisposable
{
    private readonly Func<bool> _newestFirst;
    private readonly Func<IReadOnlyList<string>>? _activeCurrencyCodes;
    private MonetaFile? _file;
    public MainViewModel? Model { get; private set; }
    public string? FilePath => _file?.FilePath;
    internal FinancialDocument? SavedSnapshot => _file?.Snapshot;
    public bool CanSave => Model is { IsDemo: false };
    public bool HasUnsavedChanges => CanSave && (_file is null || Model!.IsDirty);
    public bool CanBackup => _file is not null && CanSave;
    public event EventHandler? Changed;

    public DocumentWorkspace() : this(() => false) { }

    internal DocumentWorkspace(Func<bool> newestFirst, Func<IReadOnlyList<string>>? activeCurrencyCodes = null)
    {
        _newestFirst = newestFirst;
        _activeCurrencyCodes = activeCurrencyCodes;
    }

    public Task<BankImportPreview> PreviewBankImportAsync(BankImportStatement statement,
        IReadOnlyList<BankImportDestination> mapping, CancellationToken token)
    {
        var model = Model ?? throw new InvalidOperationException(L.Get("BankImport.Unavailable"));
        var accounts = model.AccountsForBankImport(mapping);
        var pending = model.PendingChanges.ToArray();
        var document = model.CaptureDocument();
        var reader = FilePath is { } path && SavedSnapshot is { } saved ? MonetaFile.ImportLedger(path, saved) : null;
        return Task.Run(() => BankImportPlanner.Preview(statement, mapping, accounts, pending, reader, token, document), token);
    }

    public int StageBankImport(BankImportPreview preview, IReadOnlySet<Guid> selected)
    {
        var model = Model ?? throw new InvalidOperationException(L.Get("BankImport.Unavailable"));
        var reader = FilePath is { } path && SavedSnapshot is { } saved ? MonetaFile.ImportLedger(path, saved) : null;
        return model.StageBankImport(preview, selected, reader);
    }

    public async Task<BalanceInput[]> ReadBalancesAsync(DateOnly today, CancellationToken token)
    {
        var model = Model ?? throw new InvalidOperationException();
        var balances = model.Accounts.Select(row => new BalanceInput(row.Account, row.Balance)).ToArray();
        var pending = model.PendingChanges.Select(change => change.Value).ToArray();
        var demo = model.DemoTransactions.ToArray();
        var future = FilePath is { } path && SavedSnapshot is { } saved
            ? await Task.Run(() => MonetaFile.ReadFutureAmounts(path, saved, today,
                pending.Select(row => row.Id).ToHashSet(), token), token) : new Dictionary<Guid, decimal>();
        foreach (var row in pending.Concat(demo).Where(row => !row.IsDeleted && row.Date > today))
            future[row.AccountId] = checked(future.GetValueOrDefault(row.AccountId) + FinancialRules.SignedAmount(row));
        return balances.Select(row => row with { Future = future.GetValueOrDefault(row.Account.Id) }).ToArray();
    }

    public void New(string name) => Replace(new MainViewModel(FinancialDocument.New(name), newestFirst: _newestFirst()), null);
    public void OpenDemo() => Replace(new MainViewModel(DemoData.Create(), newestFirst: _newestFirst()), null);
    public void Close() => Replace(null, null);

    public void Open(string path)
    {
        if (_file is not null && string.Equals(Path.GetFullPath(path), _file.FilePath, StringComparison.OrdinalIgnoreCase)) return;
        var candidate = MonetaFile.Open(path);
        try { Replace(CreateModel(candidate), candidate); }
        catch { candidate.Dispose(); throw; }
    }

    public void OpenMigratedCopy(string source, string destination)
    {
        var target = Path.GetFullPath(destination);
        var recovery = Path.Combine(Path.GetDirectoryName(target)!, Path.GetFileNameWithoutExtension(target) + ".avant-migration.moneta");
        var candidate = MonetaBackup.Migrate(source, target, recovery);
        try { Replace(CreateModel(candidate), candidate); }
        catch { candidate.Dispose(); throw; }
    }

    public void Save(string? newPath = null)
    {
        if (Model is not { IsDemo: false } model)
            throw new InvalidOperationException(L.Get("DocumentWorkspace.TheDemoModeCannotBeSavedCreateA"));
        var snapshot = model.CaptureDocument();
        if (_file is null || newPath is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(newPath);
            var candidate = _file is null
                ? MonetaFile.Create(newPath, snapshot, model.PendingChanges, model.PendingTransfers)
                : MonetaBackup.SaveAs(_file, newPath, snapshot, model.PendingChanges, model.PendingReconciliations,
                    model.PendingTransfers);
            try { _file?.Close(); }
            catch { candidate.Dispose(); throw; }
            _file = candidate;
        }
        else _file.Save(snapshot, model.PendingChanges, model.PendingReconciliations, model.PendingTransfers);
        model.SetLedgerSource(_file);
        model.AcceptSaved(_file.Snapshot);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public BackupResult Backup(string destination)
    {
        if (_file is null || HasUnsavedChanges)
            throw new InvalidOperationException(L.Get("DocumentWorkspace.SaveTheChangesBeforeSavingTheDocument"));
        return MonetaBackup.Create(_file, destination);
    }

    public static void Restore(string source, string destination)
    {
        // Restore returns a reopened, verified folder. The current workspace is untouched.
        using var restored = MonetaBackup.Restore(source, destination);
    }

    private MainViewModel CreateModel(MonetaFile file)
    {
        var model = new MainViewModel(file.Snapshot, file, _newestFirst());
        model.SelectedAccount ??= model.VisibleAccounts.FirstOrDefault();
        return model;
    }

    private void Replace(MainViewModel? model, MonetaFile? file)
    {
        _file?.Close();
        if (Model is not null)
        {
            Model.PropertyChanged -= ModelChanged;
            Model.DiscardDraftHistory();
        }
        _file = file;
        Model = model;
        if (_activeCurrencyCodes is not null) model?.SetActiveCurrencies(_activeCurrencyCodes());
        if (Model is not null) Model.PropertyChanged += ModelChanged;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsDirty)) Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        _file?.Close();
        Model?.DiscardDraftHistory();
    }
}
