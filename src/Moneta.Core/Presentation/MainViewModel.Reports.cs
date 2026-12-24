using System.ComponentModel;

namespace Moneta.Core.Presentation;

public sealed partial class MainViewModel
{
    public IReadOnlyList<BudgetPlan> Budgets => _document?.Budgets ?? [];
    public IReadOnlyList<FrozenReport> FrozenReports => _document?.FrozenReports ?? [];

    public void PutBudget(BudgetPlan value)
    {
        var document = CaptureDocument();
        if (!document.Currencies.Any(currency => currency.Code == value.CurrencyCode) &&
            CurrencyChoicesForNewUse().FirstOrDefault(currency => currency.Code == value.CurrencyCode) is { } currency)
            document = document with { Currencies = [.. document.Currencies, currency] };
        value.Validate(document);
        value = value with
        {
            Accounts = Array.AsReadOnly(value.Accounts.Order().ToArray()),
            Categories = Array.AsReadOnly(value.Categories.Order().ToArray()),
            MonthlyAllocationsMinor = value.MonthlyAllocationsMinor is { } m ? Array.AsReadOnly(m.ToArray()) : null,
            AlertThresholds = value.AlertThresholds is { } t ? Array.AsReadOnly(t.ToArray()) : null
        };
        var previous = Budgets.FirstOrDefault(item => item.Id == value.Id);
        if (previous is not null &&
            (value with { Accounts = previous.Accounts, Categories = previous.Categories, MonthlyAllocationsMinor = previous.MonthlyAllocationsMinor, AlertThresholds = previous.AlertThresholds }) == previous &&
            value.Accounts.SequenceEqual(previous.Accounts) && value.Categories.SequenceEqual(previous.Categories) &&
            (value.MonthlyAllocationsMinor is null && previous.MonthlyAllocationsMinor is null ||
             value.MonthlyAllocationsMinor is not null && previous.MonthlyAllocationsMinor is not null && value.MonthlyAllocationsMinor.SequenceEqual(previous.MonthlyAllocationsMinor)) &&
            (value.AlertThresholds is null && previous.AlertThresholds is null ||
             value.AlertThresholds is not null && previous.AlertThresholds is not null && value.AlertThresholds.SequenceEqual(previous.AlertThresholds))) return;
        var before = DraftHistoryStart();
        _document = document with { Budgets = [.. Budgets.Where(item => item.Id != value.Id), value] };
        SynchronizePresentationCurrencies();
        CompleteDraft(before, previous is null ? "UndoRedo.AddBudget" : "UndoRedo.EditBudget");
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Budgets)));
    }

    public void RemoveBudget(Guid id)
    {
        var document = CaptureDocument();
        if (!Budgets.Any(item => item.Id == id)) throw new ArgumentException("Budget introuvable.", nameof(id));
        var before = DraftHistoryStart();
        _document = document with { Budgets = Budgets.Where(item => item.Id != id).ToArray() };
        SynchronizePresentationCurrencies();
        CompleteDraft(before, "UndoRedo.DeleteBudget");
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Budgets)));
    }

    public void AddFrozenReport(FrozenReport value)
    {
        var document = CaptureDocument();
        value.Validate();
        if (value.DraftPayload is null || FrozenReports.Any(item => item.Id == value.Id) ||
            value.PredecessorId is { } parent && !FrozenReports.Any(item => item.Id == parent))
            throw new ArgumentException(L.Get("MainViewModel.ProofOfNewReportOrPreviousVersionNot"));
        _document = document with { FrozenReports = [.. FrozenReports, value] };
        MarkDirty();
        SetHistoryBoundary("UndoRedo.FrozenBoundary");
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FrozenReports)));
    }
}
