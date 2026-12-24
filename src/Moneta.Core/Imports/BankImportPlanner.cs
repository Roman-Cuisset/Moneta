using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Moneta.Core.Imports;

public static class BankImportPlanner
{
    public static BankImportPreview Preview(BankImportStatement statement, IReadOnlyList<BankImportDestination> mapping,
        IReadOnlyList<Account> accounts, IReadOnlyList<TransactionChange> pending, IBankImportLedger? ledger = null,
        CancellationToken token = default, FinancialDocument? document = null)
    {
        var original = statement;
        if (document is not null) statement = BankImportReferenceMapping.Apply(statement, document);
        var mapped = mapping.ToDictionary(item => item.SourceKey, StringComparer.Ordinal);
        var accountById = accounts.ToDictionary(account => account.Id);
        var sourceAccounts = statement.Accounts.ToDictionary(account => account.Key, StringComparer.Ordinal);
        var working = new List<BankImportPreviewRow>(statement.Rows.Count);
        foreach (var row in statement.Rows)
        {
            token.ThrowIfCancellationRequested();
            var id = Guid.Empty;
            Account? account = null;
            var state = ImportDuplicate.Invalid;
            var detail = row.Issue;
            var resolvedRow = row;
            if (row.Draft is { } draft && detail is null)
            {
                if (!mapped.TryGetValue(row.AccountKey, out var destination))
                    state = ImportDuplicate.Excluded;
                else if (accountById.TryGetValue(destination.AccountId, out account) && !account.IsArchived)
                {
                    var currency = row.CurrencyCode ?? sourceAccounts.GetValueOrDefault(row.AccountKey)?.CurrencyCode;
                    if (currency is not null && currency != account.Currency.Code) detail = L.Get("BankImport.CurrencyMismatch");
                    else if (row.TransferReference is not null) detail = L.Format("BankImport.TransferUnresolved", row.TransferReference);
                    else
                    {
                        try
                        {
                            CheckDraft(draft, row.Splits, account.Currency);
                            if (document is { CategoryRules.Count: > 0 } && row.Splits is null)
                            {
                                var ruleMatch = RuleEngine.Match(document.CategoryRules, new RuleCandidate(
                                    account.Id, account.Currency.Code, draft.Direction,
                                    ExactMoney.ToMinorUnits(draft.Amount, account.Currency),
                                    draft.PayeeName, draft.Label, draft.PaymentMode));
                                if (ruleMatch is not null)
                                    resolvedRow = row with { Draft = RuleEngine.ApplyToDraft(draft, ruleMatch, document) };
                            }
                            id = Identity(statement, row, account.Id);
                            state = ImportDuplicate.New;
                        }
                        catch (Exception error) when (error is ArgumentException or OverflowException) { detail = error.Message; }
                    }
                }
                else detail = L.Get("BankImport.Account");
            }
            working.Add(new(resolvedRow, account, id, state, detail));
        }

        var eligible = working.Where(row => row.State == ImportDuplicate.New).ToArray();
        if (eligible.Length == 0) return new(original, mapping, working.AsReadOnly());
        var ids = eligible.Select(row => row.Id).ToHashSet();
        var repeatedIds = eligible.GroupBy(row => row.Id).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
        var accountsInUse = eligible.Select(row => row.Destination!.Id).ToHashSet();
        var min = eligible.Min(row => row.Source.Draft!.Date);
        var max = eligible.Max(row => row.Source.Draft!.Date);
        var stored = ledger?.ReadImportCandidates(ids, accountsInUse, min, max, token) ?? [];
        var previous = stored.ToDictionary(row => row.Id);
        foreach (var change in pending) previous[change.Value.Id] = change.Value;
        var peers = previous.Values.Where(row => !row.IsDeleted).ToLookup(row => (row.AccountId, row.Date, row.Amount, row.Direction));
        var inputPeers = eligible.ToLookup(row =>
            (row.Destination!.Id, row.Source.Draft!.Date, row.Source.Draft!.Amount, row.Source.Draft!.Direction));
        for (var index = 0; index < working.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var row = working[index];
            if (row.State != ImportDuplicate.New) continue;
            var draft = row.Source.Draft!;
            var accountId = row.Destination!.Id;
            var key = (accountId, draft.Date, draft.Amount, draft.Direction);
            if (repeatedIds.Contains(row.Id))
                working[index] = row with { State = ImportDuplicate.Invalid, Detail = L.Get("BankImport.DuplicateId") };
            else if (previous.TryGetValue(row.Id, out var match))
                working[index] = row with { State = ImportDuplicate.Certain, Detail = match.AccountId == accountId && match.Date == draft.Date &&
                    match.Amount == draft.Amount && match.Direction == draft.Direction
                    ? L.Get("BankImport.SameIdentity") : L.Get("BankImport.IdentityConflict") };
            else
            {
                var same = peers[key].Take(2).ToArray();
                var repeated = inputPeers[key].Skip(1).Any();
                if (same.Length == 0 && !repeated) continue;
                var probable = !repeated && same.Length == 1 && (FinancialRules.NameKey(same[0].Label) == FinancialRules.NameKey(draft.Label) ||
                    (!string.IsNullOrWhiteSpace(row.Source.BankReference) &&
                        same[0].Details.Split('\n').Contains(row.Source.BankReference, StringComparer.Ordinal)));
                working[index] = row with { State = probable ? ImportDuplicate.Probable : ImportDuplicate.Ambiguous,
                    Detail = L.Get(probable ? "BankImport.ProbableDetail" : "BankImport.AmbiguousDetail") };
            }
        }
        return new(original, mapping, working.AsReadOnly());
    }

    private static Guid Identity(BankImportStatement statement, BankImportRow row, Guid account)
    {
        var format = statement.Format.ToString();
        var token = row.ExternalId is { } external ? "id:" + external :
            "file:" + statement.Sha256 + ":" + row.Line.ToString(CultureInfo.InvariantCulture);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"Moneta.BankImport/{format}/{account:D}/{row.AccountKey.Length}:{row.AccountKey}/{token}"));
        // RFC 9562 custom UUID version, with the RFC variant.
        bytes[6] = (byte)((bytes[6] & 15) | 128);
        bytes[8] = (byte)((bytes[8] & 63) | 128);
        return new Guid(bytes.AsSpan(0, 16), bigEndian: true);
    }

    internal static void CheckDraft(TransactionDraft draft, IReadOnlyList<BankImportSplit>? parts, Currency currency)
    {
        static bool TooLong(string? value, int limit) => value?.Length > limit || value?.Contains('\0') == true;
        if (draft.Amount <= 0 || draft.Date == default || !Enum.IsDefined(draft.Direction) ||
            string.IsNullOrWhiteSpace(draft.Label) || TooLong(draft.Label, 240) || TooLong(draft.PayeeName, 120) ||
            TooLong(draft.CategoryName, 120) || TooLong(draft.SubcategoryName, 120) || TooLong(draft.PaymentMode, 80) ||
            TooLong(draft.Notes, 2_000) || string.IsNullOrWhiteSpace(draft.CategoryName) && !string.IsNullOrWhiteSpace(draft.SubcategoryName))
            throw new ArgumentException(L.Get("BankImport.FinancialFields"));
        _ = ExactMoney.ToMinorUnits(draft.Amount, currency);
        if (parts is null) return;
        var total = 0m;
        if (parts.Count is < 2 or > 100) throw new ArgumentException(L.Get("BankImport.Split"));
        var length = draft.Notes?.Length ?? 0;
        foreach (var part in parts)
        {
            if (string.IsNullOrWhiteSpace(part.Category) || TooLong(part.Category, 120) || TooLong(part.Subcategory, 120) ||
                part.SignedAmount == 0 || Math.Sign(part.SignedAmount) != (draft.Direction == TransactionDirection.Credit ? 1 : -1))
                throw new ArgumentException(L.Get("BankImport.Split"));
            var amount = decimal.Abs(part.SignedAmount);
            _ = ExactMoney.ToMinorUnits(amount, currency);
            total += amount;
            if (part.Memo is { Length: > 0 } memo) length += 1 + memo.Length;
        }
        if (total != draft.Amount || length > 2_000) throw new ArgumentException(L.Get("BankImport.Split"));
    }
}
