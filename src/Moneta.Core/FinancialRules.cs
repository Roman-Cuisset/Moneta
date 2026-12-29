using System.Text;

namespace Moneta.Core;

public static class FinancialRules
{
    public static string NameKey(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Trim().Normalize(NormalizationForm.FormC).ToUpperInvariant();
    }

    public static decimal SignedAmount(Transaction value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Direction switch
        {
            TransactionDirection.Debit => -value.Amount,
            TransactionDirection.Credit => value.Amount,
            _ => throw new ArgumentException(L.Get("Common.UnknownSenseOfTransaction"), nameof(value))
        };
    }

    public static void ValidateCatalog(FinancialDocument metadata)
        => ValidateCatalog(metadata, baselineExtraDefinitions: null, allowLegacyFormulas: false);

    public static void ValidateCatalog(FinancialDocument metadata, bool allowLegacyFormulas)
        => ValidateCatalog(metadata, baselineExtraDefinitions: null, allowLegacyFormulas);

    public static void ValidateCatalog(FinancialDocument metadata, IReadOnlyList<ExtraFieldDefinition>? baselineExtraDefinitions, bool allowLegacyFormulas = false)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ExtraFields.ValidateDefinitions(metadata.ExtraFieldDefinitions, baselineExtraDefinitions, allowLegacyFormulas);
        var categories = new Dictionary<Guid, LedgerCategory>();
        var categoryNames = new HashSet<(Guid?, string)>();
        foreach (var category in metadata.Categories)
        {
            if (category.Id == Guid.Empty || !categories.TryAdd(category.Id, category))
                throw new ArgumentException(L.Get("FinancialRules.InvalidOrDuplicatedCategoryIdentifier"), nameof(metadata));
            ValidateName(category.Name, 120, L.Get("FinancialRules.Field.Category"));
            if (!categoryNames.Add((category.ParentId, NameKey(category.Name))))
                throw new ArgumentException(L.Get("FinancialRules.ACategoryOfTheSameNameAlreadyExists"), nameof(metadata));
        }
        foreach (var category in metadata.Categories)
        {
            if (category.ParentId is { } parent &&
                (!categories.TryGetValue(parent, out var root) || root.ParentId is not null || parent == category.Id))
                throw new ArgumentException(L.Get("FinancialRules.ASubcategoryMustDependOnARootCategory"), nameof(metadata));
        }
        ValidateReferences(metadata.Payees.Select(value => (value.Id, value.Name)), 120, L.Get("FinancialRules.Field.Payee"));
        ValidateReferences(metadata.PaymentMethods.Select(value => (value.Id, value.Name)), 80, L.Get("FinancialRules.Field.PaymentMethod"));
    }

    public static void ValidateTransaction(Transaction value, FinancialDocument metadata) =>
        ValidateTransaction(value, metadata, null);

    public static void ValidateTransactions(IEnumerable<Transaction> values, FinancialDocument metadata)
    {
        var index = new TransactionCatalog(metadata);
        foreach (var value in values) ValidateTransaction(value, metadata, index);
    }

    private sealed class TransactionCatalog(FinancialDocument metadata)
    {
        public readonly Dictionary<Guid, Account> Accounts = metadata.Accounts.ToDictionary(account => account.Id);
        public readonly HashSet<Currency> Currencies = metadata.Currencies.ToHashSet();
        public readonly Dictionary<Guid, LedgerPayee> Payees = metadata.Payees.ToDictionary(item => item.Id);
        public readonly Dictionary<Guid, LedgerCategory> Categories = metadata.Categories.ToDictionary(item => item.Id);
        public readonly Dictionary<Guid, PaymentMethod> Methods = metadata.PaymentMethods.ToDictionary(item => item.Id);
        public readonly Dictionary<Guid, ExtraFieldKind> Extra = metadata.ExtraFieldDefinitions.ToDictionary(item => item.Id, item => item.Kind);
    }

    private static void ValidateTransaction(Transaction value, FinancialDocument metadata, TransactionCatalog? index)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(metadata);
        if (value.ExtraValues is not null)
            ExtraFields.ValidateValues(value.ExtraValues, index?.Extra ?? metadata.ExtraFieldDefinitions.ToDictionary(item => item.Id, item => item.Kind));
        if (value.Id == Guid.Empty || value.AccountId == Guid.Empty || value.PayeeId == Guid.Empty ||
            value.CategoryId == Guid.Empty || value.SubcategoryId == Guid.Empty || value.PaymentMethodId == Guid.Empty)
            throw new ArgumentException(L.Get("FinancialRules.InvalidTransactionAccountOrReferenceIdentifier"), nameof(value));
        var account = (index is null ? metadata.Accounts.SingleOrDefault(account => account.Id == value.AccountId) : index.Accounts.GetValueOrDefault(value.AccountId))
            ?? throw new ArgumentException(L.Get("FinancialRules.TheAccountOfTheTransactionIsMissingFrom"), nameof(value));
        if (value.Currency != account.Currency || !(index?.Currencies.Contains(value.Currency) ?? metadata.Currencies.Contains(value.Currency)))
            throw new ArgumentException(L.Get("FinancialRules.TheNativeCurrencyOfTheTransactionDoesNot"), nameof(value));
        if (value.Amount < 0)
            throw new ArgumentOutOfRangeException(nameof(value), L.Get("FinancialRules.TheAmountMustBePositiveOrZero"));
        _ = ExactMoney.ToMinorUnits(value.Amount, value.Currency);
        if (value.Date == default || !Enum.IsDefined(value.Direction) || !Enum.IsDefined(value.Status))
            throw new ArgumentException(L.Get("FinancialRules.DateMeaningOrConditionOfTransactionInvalid"), nameof(value));
        if ((value.Status == ReconciliationStatus.Unmarked && value.MarkedOn is not null) ||
            value.MarkedOn == default(DateOnly) || value.ReconciliationId == Guid.Empty ||
            (value.ReconciliationId is not null && (value.Status != ReconciliationStatus.Reconciled || value.IsDeleted)))
            throw new ArgumentException(L.Get("FinancialRules.IncoherentDateOrReconciliationReference"), nameof(value));
        if (value.CreatedUtc == default || value.ModifiedUtc == default ||
            value.CreatedUtc.Offset != TimeSpan.Zero || value.ModifiedUtc.Offset != TimeSpan.Zero ||
            value.ModifiedUtc < value.CreatedUtc || value.Revision < 1)
            throw new ArgumentException(L.Get("FinancialRules.InvalidUtcDatesOrRevisionOfTransaction"), nameof(value));
        ValidateName(value.Label, 240, L.Get("FinancialRules.Field.Label"));
        if (value.Details is null || value.Details.Length > 2000)
            throw new ArgumentException(L.Get("FinancialRules.NotesAreLimitedTo2000Characters"), nameof(value));
        if (value.Valuation is not null)
            throw new ArgumentException(L.Get("FinancialRules.TheValuationIsNotSupportedForAReal"), nameof(value));
        var payee = value.PayeeId is { } payeeId
            ? (index is null ? metadata.Payees.SingleOrDefault(item => item.Id == payeeId) : index.Payees.GetValueOrDefault(payeeId))?.Name
                ?? throw new ArgumentException(L.Get("FinancialRules.PayeePartyMissingFromTheCatalogue"), nameof(value))
            : string.Empty;
        var category = value.CategoryId is { } categoryId
            ? (index is null ? metadata.Categories.SingleOrDefault(item => item.Id == categoryId) : index.Categories.GetValueOrDefault(categoryId))
                is { ParentId: null } root ? root.Name
                : throw new ArgumentException(L.Get("FinancialRules.RootCategoryAbsentFromTheCatalogue"), nameof(value))
            : null;
        var subcategory = value.SubcategoryId is { } subcategoryId
            ? (index is null ? metadata.Categories.SingleOrDefault(item => item.Id == subcategoryId) : index.Categories.GetValueOrDefault(subcategoryId))
                is { ParentId: { } parent } leaf && parent == value.CategoryId ? leaf.Name
                : throw new ArgumentException(L.Get("FinancialRules.SubcategoryIncompatibleWithTheChosenCategory"), nameof(value))
            : null;
        var method = value.PaymentMethodId is { } methodId
            ? (index is null ? metadata.PaymentMethods.SingleOrDefault(item => item.Id == methodId) : index.Methods.GetValueOrDefault(methodId))?.Name
                ?? throw new ArgumentException(L.Get("FinancialRules.PaymentMethodMissingFromTheCatalogue"), nameof(value))
            : null;
        if (value.PayeeId is not null) ValidateName(payee, 120, L.Get("FinancialRules.Field.Payee"));
        if (category is not null) ValidateName(category, 120, L.Get("FinancialRules.Field.Category"));
        if (subcategory is not null) ValidateName(subcategory, 120, L.Get("FinancialRules.Field.Subcategory"));
        if (method is not null) ValidateName(method, 80, L.Get("FinancialRules.Field.PaymentMethod"));
        if (value.Payee?.Name != payee || value.Category?.Name != (category ?? string.Empty) ||
            (value.Category?.Subcategory ?? string.Empty) != (subcategory ?? string.Empty) ||
            (value.PaymentMode ?? string.Empty) != (method ?? string.Empty))
            throw new ArgumentException(L.Get("FinancialRules.TheNamesOfTheTransactionMustComeFrom"), nameof(value));
    }

    internal static string CleanName(string name) => name.Trim().Normalize(NormalizationForm.FormC);

    private static void ValidateName(string? name, int maximum, string field)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > maximum)
            throw new ArgumentException(L.Format("FinancialRules.TheNameOf0IsMandatoryAndLimited", (field), (maximum)));
    }

    private static void ValidateReferences(IEnumerable<(Guid Id, string Name)> references, int maximum, string field)
    {
        var ids = new HashSet<Guid>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (id, name) in references)
        {
            ValidateName(name, maximum, field);
            if (id == Guid.Empty || !ids.Add(id) || !names.Add(NameKey(name)))
                throw new ArgumentException(L.Format("FinancialRules.NameOrIdentifierOf0DuplicatedOrInvalid", (field)));
        }
    }
}
