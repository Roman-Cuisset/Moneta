using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Moneta.Core;
using SQLitePCL;

namespace Moneta.Infrastructure.Storage;

public sealed partial class MonetaFile
{
    private const string SearchFrom = """
        FROM Transactions t
        JOIN Accounts a ON a.account_id=t.account_id
        JOIN Currencies c ON c.code=t.native_code
        LEFT JOIN Payees p ON p.payee_id=t.payee_id
        LEFT JOIN Categories g ON g.category_id=t.category_id
        LEFT JOIN Categories s ON s.category_id=t.subcategory_id
        LEFT JOIN PaymentMethods m ON m.payment_method_id=t.payment_method_id
        LEFT JOIN TransferLegs l ON l.transaction_id=t.transaction_id
        LEFT JOIN Transfers x ON x.transfer_id=l.transfer_id AND x.is_deleted=0
        """;
    private const string SignedMinor = "(CASE t.direction WHEN 0 THEN -t.amount_minor ELSE t.amount_minor END)";
    private static readonly decimal[] SearchScales = Enumerable.Range(0, 29)
        .Select(places => 1m / ExactMoney.FromMinorUnits(1, new Currency("XXX", "Recherche", places))).ToArray();

    public static LedgerSearchPage SearchOperations(DocumentReader path, Guid documentId, LedgerSearchCriteria criteria, int index,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        criteria.Validate();
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        cancellationToken.ThrowIfCancellationRequested();
        using var lease = OpenSearchConnection(path, cancellationToken);
        var connection = lease.Connection;
        raw.sqlite3_progress_handler(connection.Handle!, 1000, _ => cancellationToken.IsCancellationRequested ? 1 : 0, null);
        try
        {
            using var transaction = connection.BeginTransaction(deferred: true);
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT document_id FROM Document WHERE singleton=1 AND format='Moneta' AND schema_version=$version;";
            command.Parameters.AddWithValue("$version", CurrentSchemaVersion);
            if (command.ExecuteScalar() is not string id || id != documentId.ToString("D"))
                throw Error(DocumentError.InvalidData, L.Get("MonetaFile.TheSearchDocumentIsNoLongerTheOpen"));
            command.Parameters.Clear();

            var hasAllocations = Integer(connection, "SELECT EXISTS(SELECT 1 FROM Allocations LIMIT 1);", transaction) != 0;
            var hasExtraValues = Integer(connection, "SELECT EXISTS(SELECT 1 FROM Transactions WHERE extra_values IS NOT NULL LIMIT 1);", transaction) != 0;
            var hasTransfers = Integer(connection, "SELECT EXISTS(SELECT 1 FROM Transfers WHERE is_deleted=0 LIMIT 1);", transaction) != 0;
            var filter = ConfigureSearch(connection, command, criteria, hasAllocations, hasExtraValues, hasTransfers, out var extraKind);
            var direction = criteria.Descending ? " DESC" : " ASC";
            var (sortSelect, sortOrder) = BuildSortSpec(connection, criteria, extraKind, direction);
            var matchedFrom = BuildMatchedFrom(criteria, hasTransfers);
            var categoryColumn = hasAllocations
                ? """
                  coalesce(g.name,CASE WHEN t.category_id IS NULL THEN (SELECT group_concat(r.name||coalesce(' › '||h.name,''),', ')
                      FROM Allocations b JOIN Categories r ON r.category_id=b.category_id LEFT JOIN Categories h ON h.category_id=b.subcategory_id
                      WHERE b.transaction_id=t.transaction_id) END)
                  """
                : "g.name";
            var pageSql = "WITH matched AS MATERIALIZED (SELECT t.rowid AS rid,t.transaction_id AS tid," + sortSelect + " " +
                matchedFrom + " WHERE " + filter + ") " +
                "SELECT t.transaction_id,t.account_id,a.name,a.ordinal,a.is_archived,t.date,t.label,t.notes," +
                "p.name," + categoryColumn + ",s.name,m.name,t.native_code,c.decimal_places,t.direction,t.status," +
                "x.transfer_id,l.role,x.reference," + SignedMinor + ",(SELECT COUNT(*) FROM matched) " +
                "FROM matched _m JOIN Transactions t ON t.rowid=_m.rid " +
                "JOIN Accounts a ON a.account_id=t.account_id " +
                "JOIN Currencies c ON c.code=t.native_code " +
                "LEFT JOIN Payees p ON p.payee_id=t.payee_id " +
                "LEFT JOIN Categories g ON g.category_id=t.category_id " +
                "LEFT JOIN Categories s ON s.category_id=t.subcategory_id " +
                "LEFT JOIN PaymentMethods m ON m.payment_method_id=t.payment_method_id " +
                "LEFT JOIN TransferLegs l ON l.transaction_id=t.transaction_id " +
                "LEFT JOIN Transfers x ON x.transfer_id=l.transfer_id AND x.is_deleted=0 " +
                "ORDER BY " + sortOrder + ",_m.tid ASC LIMIT $limit OFFSET $offset;";

            var clock = Stopwatch.StartNew();
            command.CommandText = pageSql;
            var limitParam = command.Parameters.AddWithValue("$limit", LedgerSearchCriteria.PageSize);
            var offsetParam = command.Parameters.AddWithValue("$offset", (long)index * LedgerSearchCriteria.PageSize);
            var rows = ReadSearchRows(command, cancellationToken, out var total);
            var pageIndex = index;
            if (rows.Count == 0)
            {
                if (index == 0)
                    return new([], 0, 0, clock.Elapsed, TimeSpan.Zero);
                command.CommandText = "SELECT COUNT(*) " + matchedFrom + " WHERE " + filter;
                total = (long)command.ExecuteScalar()!;
                var countElapsed = clock.Elapsed;
                if (total == 0) return new([], 0, 0, countElapsed, TimeSpan.Zero);
                pageIndex = checked((int)Math.Min(index, (total - 1) / LedgerSearchCriteria.PageSize));
                clock.Restart();
                command.CommandText = pageSql;
                limitParam.Value = LedgerSearchCriteria.PageSize;
                offsetParam.Value = (long)pageIndex * LedgerSearchCriteria.PageSize;
                rows = ReadSearchRows(command, cancellationToken, out total);
                return new(rows.AsReadOnly(), total, pageIndex, countElapsed, clock.Elapsed);
            }
            return new(rows.AsReadOnly(), total, pageIndex, TimeSpan.Zero, clock.Elapsed);
        }
        catch (SqliteException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (SqliteException error) { throw Translate(error); }
        finally
        {
            raw.sqlite3_progress_handler(connection.Handle!, 0, null, null);
            ClearSearchFunctions(connection);
        }
    }

    private static List<LedgerSearchRow> ReadSearchRows(SqliteCommand command, CancellationToken cancellationToken, out long total)
    {
        total = 0;
        var rows = new List<LedgerSearchRow>(LedgerSearchCriteria.PageSize);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (rows.Count == 0) total = reader.GetInt64(20);
            string Text(int i) => reader.IsDBNull(i) ? string.Empty : reader.GetString(i);
            var places = reader.GetInt32(13);
            var transfer = !reader.IsDBNull(16);
            if (!DateOnly.TryParseExact(Text(5), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) || date == default)
                throw Error(DocumentError.Corrupt, L.Get("MonetaFile.DateOfTransactionNotValid"));
            rows.Add(new(ReadGuid(Text(0)), ReadGuid(Text(1)), Text(2), reader.GetInt64(3), ReadBoolean(reader, 4),
                date, Text(6), Text(7), Text(8), Text(9),
                Text(10), Text(11), Text(12), places, reader.GetInt64(19) / SearchScales[places],
                (TransactionDirection)reader.GetInt32(14), (ReconciliationStatus)reader.GetInt32(15),
                transfer ? ReadGuid(Text(16)) : null, transfer ? (LedgerTransferLeg)reader.GetInt32(17) : null, Text(18)));
        }
        cancellationToken.ThrowIfCancellationRequested();
        return rows;
    }

    private static (string Select, string OrderBy) BuildSortSpec(SqliteConnection connection, LedgerSearchCriteria criteria,
        ExtraFieldKind? extraKind, string direction)
    {
        if (criteria.Extra?.Sort == true)
        {
            var kind = extraKind!.Value;
            if (kind == ExtraFieldKind.Number)
            {
                connection.CreateCollation("moneta_decimal", (left, right) => decimal.Parse(left, CultureInfo.InvariantCulture)
                    .CompareTo(decimal.Parse(right, CultureInfo.InvariantCulture)));
                return (ExtraProjection + " AS sk1", "_m.sk1 COLLATE moneta_decimal" + direction);
            }
            return (ExtraProjection + " AS sk1", "_m.sk1" + (kind == ExtraFieldKind.Text ? " COLLATE moneta_text" : "") + direction);
        }
        return criteria.Sort switch
        {
            LedgerSearchSort.Amount => ("t.native_code AS sk1," + SignedMinor + " AS sk2", "_m.sk1 ASC,_m.sk2" + direction),
            LedgerSearchSort.Label => ("t.label AS sk1", "_m.sk1 COLLATE moneta_text" + direction),
            LedgerSearchSort.Account => ("a.name AS sk1", "_m.sk1 COLLATE moneta_text" + direction),
            LedgerSearchSort.Category => ("g.name AS sk1", "_m.sk1 COLLATE moneta_text" + direction),
            LedgerSearchSort.Payee => ("p.name AS sk1", "_m.sk1 COLLATE moneta_text" + direction),
            LedgerSearchSort.Status => ("t.status AS sk1", "_m.sk1" + direction),
            _ => ("t.date AS sk1", "_m.sk1" + direction)
        };
    }

    private static void ClearSearchFunctions(SqliteConnection connection)
    {
        try
        {
            connection.CreateFunction("moneta_words", (string _) => false, isDeterministic: true);
            connection.CreateFunction("moneta_words_extra", (string _, string? _) => false, isDeterministic: true);
            connection.CreateFunction("moneta_amount", (long _, int _) => false, isDeterministic: true);
            connection.CreateFunction("moneta_contains", (string? _, string _) => false, isDeterministic: true);
        }
        catch (ObjectDisposedException) { }
    }

    private static DocumentReadLease OpenSearchConnection(DocumentReader path, CancellationToken cancellationToken)
    {
        try { return path.Acquire(); }
        catch (SqliteException error)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw Translate(error, DocumentError.AccessDenied);
        }
    }

    private static string BuildMatchedFrom(LedgerSearchCriteria query, bool hasTransfers)
    {
        var hasWords = !string.IsNullOrWhiteSpace(query.Text);
        var needAccount = query.Sort == LedgerSearchSort.Account || (query.AccountId is null && query.AccountIds is null && !query.IncludeArchived);
        var needCurrency = query.Exact.HasValue || query.Minimum.HasValue || query.Maximum.HasValue;
        var needPayee = hasWords || query.Sort == LedgerSearchSort.Payee || !string.IsNullOrWhiteSpace(query.Payee);
        var needCategory = hasWords || query.Sort == LedgerSearchSort.Category || !string.IsNullOrWhiteSpace(query.Category);
        var needSubcategory = hasWords || !string.IsNullOrWhiteSpace(query.Subcategory);
        var needMethod = hasWords || !string.IsNullOrWhiteSpace(query.PaymentMethod);
        var needTransfers = hasTransfers && (hasWords || query.Kind != LedgerSearchKind.All);
        var from = "FROM Transactions t";
        if (needAccount) from += " JOIN Accounts a ON a.account_id=t.account_id";
        if (needCurrency) from += " JOIN Currencies c ON c.code=t.native_code";
        if (needPayee) from += " LEFT JOIN Payees p ON p.payee_id=t.payee_id";
        if (needCategory) from += " LEFT JOIN Categories g ON g.category_id=t.category_id";
        if (needSubcategory) from += " LEFT JOIN Categories s ON s.category_id=t.subcategory_id";
        if (needMethod) from += " LEFT JOIN PaymentMethods m ON m.payment_method_id=t.payment_method_id";
        if (needTransfers) from += " LEFT JOIN TransferLegs l ON l.transaction_id=t.transaction_id LEFT JOIN Transfers x ON x.transfer_id=l.transfer_id AND x.is_deleted=0";
        return from;
    }

    // Characters whose case-insensitive substring matching under standard non-Turkish cultures
    // is 1-to-1 identical to OrdinalIgnoreCase (no ligatures, no combining marks, no ignorables).
    private static readonly SearchValues<char> SafeFastChars = SearchValues.Create(
        "\n !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~" +
        "ÀÁÂÃÄÅÇÈÉÊËÌÍÎÏÑÒÓÔÕÖØÙÚÛÜÝàáâãäåçèéêëìíîïñòóôõöøùúûüý" +
        "АБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдежзийклмнопрстуфхцчшщъыьэюяЁё");

    internal static bool IsSafeFastCulture(CompareInfo compare)
    {
        var name = compare.Name;
        if (name.Length == 0) return true;
        var dash = name.IndexOf('-');
        var lang = dash < 0 ? name : name[..dash];
        return lang is "en" or "fr" or "de" or "es" or "it" or "pt" or "nl" or "pl" or "ru" or "uk" or "be" or "zh" or "ja" or "ko" or "ar";
    }

    internal static bool FastContains(CompareInfo compare, bool safeCulture, string haystack, string needle, bool needleIsSafe)
    {
        if (safeCulture && needleIsSafe && haystack.AsSpan().IndexOfAnyExcept(SafeFastChars) < 0)
            return haystack.AsSpan().IndexOf(needle.AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0;
        return compare.IndexOf(EnsureNormalized(haystack), needle, CompareOptions.IgnoreCase) >= 0;
    }

    private static string EnsureNormalized(string value) => value.IsNormalized() ? value : value.Normalize();

    private static string ConfigureSearch(SqliteConnection connection, SqliteCommand command, LedgerSearchCriteria query)
    {
        var hasAllocations = Integer(connection, "SELECT EXISTS(SELECT 1 FROM Allocations LIMIT 1);", command.Transaction) != 0;
        var hasExtraValues = Integer(connection, "SELECT EXISTS(SELECT 1 FROM Transactions WHERE extra_values IS NOT NULL LIMIT 1);", command.Transaction) != 0;
        var hasTransfers = Integer(connection, "SELECT EXISTS(SELECT 1 FROM Transfers WHERE is_deleted=0 LIMIT 1);", command.Transaction) != 0;
        return ConfigureSearch(connection, command, query, hasAllocations, hasExtraValues, hasTransfers, out _);
    }

    private const string ExtraProjection = "json_extract(t.extra_values,$extraPath)";

    private static string ExtraSort(SqliteConnection connection, ExtraFieldKind kind)
    {
        if (kind == ExtraFieldKind.Number)
        {
            connection.CreateCollation("moneta_decimal", (left, right) => decimal.Parse(left, CultureInfo.InvariantCulture)
                .CompareTo(decimal.Parse(right, CultureInfo.InvariantCulture)));
            return ExtraProjection + " COLLATE moneta_decimal";
        }
        return ExtraProjection + (kind == ExtraFieldKind.Text ? " COLLATE moneta_text" : "");
    }

    private static string ConfigureSearch(SqliteConnection connection, SqliteCommand command, LedgerSearchCriteria query,
        bool hasAllocations, bool hasExtraValues, bool hasTransfers, out ExtraFieldKind? extraKind)
    {
        var clauses = new List<string> { "t.is_deleted=0" };
        extraKind = null;
        if (query.Extra is { } extra)
        {
            using var lookup = connection.CreateCommand();
            lookup.Transaction = command.Transaction;
            lookup.CommandText = "SELECT kind FROM ExtraFieldDefinitions WHERE field_id=$id;";
            lookup.Parameters.AddWithValue("$id", extra.FieldId.ToString("D"));
            if (lookup.ExecuteScalar() is not long kind) throw new ArgumentException(L.Get("ExtraFields.Invalid"));
            extraKind = (ExtraFieldKind)kind;
            if (!LedgerExtraSearch.Supports(extra.Mode, extraKind.Value))
                throw new ArgumentException(L.Get("ExtraFields.Invalid"));
            command.Parameters.AddWithValue("$extraPath", "$.\"" + extra.FieldId.ToString("D") + "\"");
            switch (extra.Mode)
            {
                case ExtraFilterMode.Present: clauses.Add(ExtraProjection + " IS NOT NULL"); break;
                case ExtraFilterMode.Missing: clauses.Add(ExtraProjection + " IS NULL"); break;
                case ExtraFilterMode.Equal:
                case ExtraFilterMode.AtLeast:
                case ExtraFilterMode.AtMost:
                case ExtraFilterMode.Contains:
                    var value = ExtraFields.Canonicalize(extraKind.Value, extra.Value!, CultureInfo.InvariantCulture);
                    command.Parameters.AddWithValue("$extraValue", value);
                    clauses.Add(extra.Mode switch
                    {
                        ExtraFilterMode.AtLeast => ExtraSort(connection, extraKind.Value) + ">=$extraValue",
                        ExtraFilterMode.AtMost => ExtraSort(connection, extraKind.Value) + "<=$extraValue",
                        ExtraFilterMode.Contains => "moneta_contains(" + ExtraProjection + ",$extraValue)",
                        _ => ExtraProjection + "=$extraValue"
                    });
                    break;
            }
        }
        void Add(string predicate, string name, object? value)
        {
            if (value is null) return;
            clauses.Add(predicate);
            command.Parameters.AddWithValue(name, value);
        }
        // The explicitly selected account remains searchable even when it is archived.
        if (query.AccountIds is { } accounts)
        {
            if (accounts.Count == 0) clauses.Add("0");
            else
            {
                var keys = accounts.Select((_, index) => "$acc" + index.ToString(CultureInfo.InvariantCulture)).ToArray();
                for (var index = 0; index < keys.Length; index++)
                    command.Parameters.AddWithValue(keys[index], accounts[index].ToString("D"));
                clauses.Add($"t.account_id IN ({string.Join(',', keys)})");
            }
        }
        if (query.AccountId is { } account) Add("t.account_id=$account", "$account", account.ToString("D"));
        else if (query.AccountIds is null && !query.IncludeArchived) clauses.Add("a.is_archived=0");
        Add("t.native_code=$currency", "$currency", query.CurrencyCode);
        Add("t.date >= $from", "$from", query.From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add("t.date <= $through", "$through", query.Through?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (query.Status != LedgerSearchStatus.All) Add("((1 << t.status) & $status)<>0", "$status", (int)query.Status);
        switch (query.Kind)
        {
            case LedgerSearchKind.Income: clauses.Add(hasTransfers ? "x.transfer_id IS NULL AND t.direction=1" : "t.direction=1"); break;
            case LedgerSearchKind.Expense: clauses.Add(hasTransfers ? "x.transfer_id IS NULL AND t.direction=0" : "t.direction=0"); break;
            case LedgerSearchKind.Transfers: clauses.Add(hasTransfers ? "x.transfer_id IS NOT NULL" : "0"); break;
            case LedgerSearchKind.Fees: clauses.Add(hasTransfers ? "x.transfer_id IS NOT NULL AND l.role=2" : "0"); break;
        }
        var compare = L.Culture.CompareInfo;
        var safeCulture = IsSafeFastCulture(compare);
        connection.CreateCollation("moneta_text", (left, right) =>
            compare.Compare(left is null ? null : EnsureNormalized(left), right is null ? null : EnsureNormalized(right), CompareOptions.IgnoreCase));
        connection.CreateFunction<string?, string, bool>("moneta_contains",
            (source, term) => source is not null && FastContains(compare, safeCulture, source, term, term.AsSpan().IndexOfAnyExcept(SafeFastChars) < 0),
            isDeterministic: true);
        void TextFilter(string column, string parameter, string? text)
        {
            if (!string.IsNullOrWhiteSpace(text))
                Add($"moneta_contains({column},{parameter})", parameter, EnsureNormalized(text.Trim()));
        }
        if (query.PayeeId is { } payeeId) Add("t.payee_id=$payeeId", "$payeeId", payeeId.ToString("D"));
        if (query.PaymentMethodId is { } methodId) Add("t.payment_method_id=$methodId", "$methodId", methodId.ToString("D"));
        TextFilter("p.name", "$payee", query.Payee);
        var categoryMatches = new List<(string Column, string Parameter, string Value, bool Exact)>();
        if (query.CategoryId is { } categoryId)
            categoryMatches.Add(("category_id", "$categoryId", categoryId.ToString("D"), true));
        else if (!string.IsNullOrWhiteSpace(query.Category))
            categoryMatches.Add(("category_id", "$category", EnsureNormalized(query.Category.Trim()), false));
        if (query.SubcategoryId is { } subcategoryId)
            categoryMatches.Add(("subcategory_id", "$subcategoryId", subcategoryId.ToString("D"), true));
        else if (!string.IsNullOrWhiteSpace(query.Subcategory))
            categoryMatches.Add(("subcategory_id", "$subcategory", EnsureNormalized(query.Subcategory.Trim()), false));
        if (categoryMatches.Count > 0)
        {
            // All category constraints must match the same allocation.
            string Match(string row, string root, string leaf) => string.Join(" AND ", categoryMatches.Select(criterion =>
                criterion.Exact ? $"{row}.{criterion.Column}={criterion.Parameter}"
                    : $"moneta_contains({(criterion.Column == "category_id" ? root : leaf)}.name,{criterion.Parameter})"));
            clauses.Add(hasAllocations
                ? $"(({Match("t", "g", "s")}) OR (t.category_id IS NULL AND EXISTS (SELECT 1 FROM Allocations b JOIN Categories r ON r.category_id=b.category_id LEFT JOIN Categories h ON h.category_id=b.subcategory_id WHERE b.transaction_id=t.transaction_id AND {Match("b", "r", "h")})))"
                : $"({Match("t", "g", "s")})");
            foreach (var criterion in categoryMatches) command.Parameters.AddWithValue(criterion.Parameter, criterion.Value);
        }
        TextFilter("m.name", "$method", query.PaymentMethod);

        var words = EnsureNormalized(query.Text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Create(L.Culture, ignoreCase: true)).ToArray();
        if (words.Length > 0)
        {
            var wordsSafe = words.Select(w => w.AsSpan().IndexOfAnyExcept(SafeFastChars) < 0).ToArray();
            // A term contains no whitespace, so it can never match across this field separator.
            var expr = """
                t.label||char(10)||t.notes||char(10)||coalesce(p.name,'')||char(10)||
                coalesce(g.name,'')||char(10)||coalesce(s.name,'')||char(10)||coalesce(m.name,'')
                """;
            if (hasTransfers)
                expr += "||char(10)||coalesce(x.reference,'')||char(10)||coalesce(x.notes,'')";
            if (hasAllocations)
                expr += """
                    ||char(10)||CASE WHEN t.category_id IS NULL THEN coalesce((SELECT group_concat(r.name||char(10)||coalesce(h.name,''),char(10))
                      FROM Allocations b JOIN Categories r ON r.category_id=b.category_id LEFT JOIN Categories h ON h.category_id=b.subcategory_id
                      WHERE b.transaction_id=t.transaction_id),'') ELSE '' END
                    """;
            if (hasExtraValues)
            {
                connection.CreateFunction<string, string?, bool>("moneta_words_extra", (fields, extraJson) =>
                    MatchesWordsWithExtra(compare, safeCulture, words, wordsSafe, fields, extraJson), isDeterministic: true);
                clauses.Add("moneta_words_extra(" + expr + ",t.extra_values)");
            }
            else
            {
                connection.CreateFunction("moneta_words", (string fields) =>
                    MatchesWordsFast(compare, safeCulture, words, wordsSafe, fields), isDeterministic: true);
                clauses.Add("moneta_words(" + expr + ")");
            }
        }
        if (query.Exact.HasValue || query.Minimum.HasValue || query.Maximum.HasValue)
        {
            connection.CreateFunction("moneta_amount", (long signed, int places) =>
            {
                var amount = signed / SearchScales[places];
                return (!query.Exact.HasValue || amount == query.Exact.Value) &&
                       (!query.Minimum.HasValue || amount >= query.Minimum.Value) &&
                       (!query.Maximum.HasValue || amount <= query.Maximum.Value);
            }, isDeterministic: true);
            clauses.Add($"moneta_amount({SignedMinor},c.decimal_places)");
        }
        return string.Join(" AND ", clauses);
    }

    private static bool MatchesWordsFast(CompareInfo compare, bool safeCulture, string[] words, bool[] wordsSafe, string fields)
    {
        var fieldsSafe = safeCulture && fields.AsSpan().IndexOfAnyExcept(SafeFastChars) < 0;
        string? normalized = null;
        for (var i = 0; i < words.Length; i++)
        {
            if (fieldsSafe && wordsSafe[i])
            {
                if (fields.AsSpan().IndexOf(words[i].AsSpan(), StringComparison.OrdinalIgnoreCase) < 0) return false;
            }
            else
            {
                normalized ??= EnsureNormalized(fields);
                if (compare.IndexOf(normalized, words[i], CompareOptions.IgnoreCase) < 0) return false;
            }
        }
        return true;
    }

    private static bool MatchesWordsWithExtra(CompareInfo compare, bool safeCulture, string[] words, bool[] wordsSafe, string fields, string? extraJson)
    {
        var fieldsSafe = safeCulture && fields.AsSpan().IndexOfAnyExcept(SafeFastChars) < 0;
        string? normalizedFields = null;
        List<int>? missing = null;
        for (var i = 0; i < words.Length; i++)
        {
            bool found;
            if (fieldsSafe && wordsSafe[i])
                found = fields.AsSpan().IndexOf(words[i].AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0;
            else
            {
                normalizedFields ??= EnsureNormalized(fields);
                found = compare.IndexOf(normalizedFields, words[i], CompareOptions.IgnoreCase) >= 0;
            }
            if (!found)
            {
                if (extraJson is null) return false;
                missing ??= new List<int>(words.Length - i);
                missing.Add(i);
            }
        }
        if (missing is null) return true;
        // Fast pre-filter: if extraJson has no JSON escape sequences, every value appears verbatim in it.
        var hasEscapes = extraJson!.Contains('\\');
        if (!hasEscapes)
        {
            var rawSafe = safeCulture && extraJson.AsSpan().IndexOfAnyExcept(SafeFastChars) < 0;
            string? normalizedRaw = null;
            for (var i = 0; i < missing.Count; i++)
            {
                var idx = missing[i];
                if (rawSafe && wordsSafe[idx])
                {
                    if (extraJson.AsSpan().IndexOf(words[idx].AsSpan(), StringComparison.OrdinalIgnoreCase) < 0) return false;
                }
                else
                {
                    normalizedRaw ??= EnsureNormalized(extraJson);
                    if (compare.IndexOf(normalizedRaw, words[idx], CompareOptions.IgnoreCase) < 0) return false;
                }
            }
        }
        try
        {
            using var doc = JsonDocument.Parse(extraJson, new JsonDocumentOptions { MaxDepth = 2 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            var remaining = missing.Count;
            Span<bool> matched = remaining <= 32 ? stackalloc bool[remaining] : new bool[remaining];
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var val = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() : prop.Value.GetRawText();
                if (string.IsNullOrEmpty(val)) continue;
                var valSafe = safeCulture && val.AsSpan().IndexOfAnyExcept(SafeFastChars) < 0;
                string? normalizedVal = null;
                for (var i = 0; i < missing.Count; i++)
                {
                    if (matched[i]) continue;
                    var idx = missing[i];
                    bool hit;
                    if (valSafe && wordsSafe[idx])
                        hit = val.AsSpan().IndexOf(words[idx].AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0;
                    else
                    {
                        normalizedVal ??= EnsureNormalized(val);
                        hit = compare.IndexOf(normalizedVal, words[idx], CompareOptions.IgnoreCase) >= 0;
                    }
                    if (hit)
                    {
                        matched[i] = true;
                        if (--remaining == 0) return true;
                    }
                }
            }
            return false;
        }
        catch (JsonException) { return false; }
    }
}
