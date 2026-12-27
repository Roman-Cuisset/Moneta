using System.Globalization;

namespace Moneta.Core;

public enum LedgerSearchSort { Date, Amount, Label, Account, Category, Payee, Status }
public enum LedgerSearchKind { All, Income, Expense, Transfers, Fees }
public enum LedgerTransferLeg { Debit, Credit, Fee }
public enum ExtraFilterMode { Any, Present, Missing, Equal, AtLeast, AtMost, Contains }
public sealed record LedgerExtraSearch(Guid FieldId, ExtraFilterMode Mode, string? Value = null, bool Sort = false)
{
    public static bool RequiresValue(ExtraFilterMode mode) =>
        mode is ExtraFilterMode.Equal or ExtraFilterMode.AtLeast or ExtraFilterMode.AtMost or ExtraFilterMode.Contains;

    public static bool Supports(ExtraFilterMode mode, ExtraFieldKind kind) => mode switch
    {
        ExtraFilterMode.AtLeast or ExtraFilterMode.AtMost => kind is ExtraFieldKind.Number or ExtraFieldKind.Date,
        ExtraFilterMode.Contains => kind == ExtraFieldKind.Text,
        _ => true
    };
}

[Flags]
public enum LedgerSearchStatus { Unmarked = 1, Marked = 2, Reconciled = 4, All = 7 }

public sealed record LedgerSearchCriteria
{
    public const int PageSize = 100;
    public Guid? AccountId { get; init; }
    // Null means the legacy scope (AccountId or every active account); an empty list matches nothing.
    public IReadOnlyList<Guid>? AccountIds { get; init; }
    public bool IncludeArchived { get; init; }
    public Guid? PayeeId { get; init; }
    public Guid? CategoryId { get; init; }
    public Guid? SubcategoryId { get; init; }
    public Guid? PaymentMethodId { get; init; }
    public string? Text { get; init; }
    public string? Payee { get; init; }
    public string? Category { get; init; }
    public string? Subcategory { get; init; }
    public string? PaymentMethod { get; init; }
    public string? CurrencyCode { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? Through { get; init; }
    public decimal? Exact { get; init; }
    public decimal? Minimum { get; init; }
    public decimal? Maximum { get; init; }
    public LedgerSearchStatus Status { get; init; } = LedgerSearchStatus.All;
    public LedgerSearchKind Kind { get; init; }
    public LedgerSearchSort Sort { get; init; }
    public bool Descending { get; init; } = true;
    public LedgerExtraSearch? Extra { get; init; }

    public bool HasFilters => From.HasValue || Through.HasValue || Exact.HasValue || Minimum.HasValue || Maximum.HasValue ||
        Status != LedgerSearchStatus.All || Kind != LedgerSearchKind.All || PayeeId is not null || CategoryId is not null ||
        SubcategoryId is not null || PaymentMethodId is not null || Extra is { Mode: not ExtraFilterMode.Any } ||
        new[] { Text, Payee, Category, Subcategory, PaymentMethod, CurrencyCode }.Any(value => !string.IsNullOrWhiteSpace(value));

    public void Validate()
    {
        if (From > Through) throw new ArgumentException(L.Get("LedgerSearch.TheStartDateMustPrecedeOrEqualThe"));
        if (Minimum > Maximum) throw new ArgumentException(L.Get("LedgerSearch.TheMinimumShallBeLessThanOrEqual"));
        if (Status == 0 || (Status & ~LedgerSearchStatus.All) != 0 || !Enum.IsDefined(Kind) || !Enum.IsDefined(Sort))
            throw new ArgumentException(L.Get("LedgerSearch.TheFilterOrSortingIsUnknown"));
        if (AccountIds is { } accounts && (accounts.Count > 10_000 || accounts.Contains(Guid.Empty) || accounts.Distinct().Count() != accounts.Count))
            throw new ArgumentException(L.Get("LedgerSearch.TheFilterOrSortingIsUnknown"));
        if (PayeeId == Guid.Empty || CategoryId == Guid.Empty || SubcategoryId == Guid.Empty || PaymentMethodId == Guid.Empty)
            throw new ArgumentException(L.Get("LedgerSearch.TheFilterOrSortingIsUnknown"));
        if (Extra is { } extra && (extra.FieldId == Guid.Empty || !Enum.IsDefined(extra.Mode) ||
            LedgerExtraSearch.RequiresValue(extra.Mode) != (extra.Value is not null) ||
            extra.Value?.Length > ExtraFields.MaxTextLength || extra.Value?.Contains('\0') == true))
            throw new ArgumentException(L.Get("ExtraFields.Invalid"));
        foreach (var field in new[] { Text, Payee, Category, Subcategory, PaymentMethod, CurrencyCode })
            if (field?.Length > 240 || field?.Contains('\0') == true)
                throw new ArgumentException(L.Get("LedgerSearch.EachTextSearchIsLimitedTo240Valid"));
    }

    public static decimal? ParseAmount(string text) => ParseAmount(text, L.FormatCulture);

    public static decimal? ParseAmount(string text, CultureInfo culture)
    {
        return string.IsNullOrWhiteSpace(text) ? null : MoneyInput.ParseFilter(text, culture);
    }
}

public sealed record LedgerSearchRow(
    Guid Id, Guid AccountId, string AccountName, long AccountOrdinal, bool Archived,
    DateOnly Date, string Label, string Notes, string Payee, string Category, string Subcategory,
    string PaymentMethod, string CurrencyCode, int DecimalPlaces, decimal SignedAmount,
    TransactionDirection Direction, ReconciliationStatus Status, Guid? TransferId, LedgerTransferLeg? TransferRole,
    string Reference);

public sealed record LedgerSearchPage(IReadOnlyList<LedgerSearchRow> Rows, long Total, int Index,
    TimeSpan CountElapsed, TimeSpan PageElapsed);
