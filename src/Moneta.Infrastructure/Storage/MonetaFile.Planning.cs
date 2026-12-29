using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public sealed partial class MonetaFile
{
    private const string BudgetDefinitionsSql = """
        CREATE TABLE BudgetDefinitions (
            budget_id TEXT NOT NULL PRIMARY KEY REFERENCES Budgets(budget_id) ON DELETE CASCADE,
            kind INTEGER NOT NULL CHECK(kind IN (0,1)),
            period_kind INTEGER NOT NULL CHECK(period_kind IN (0,1,2)),
            end_date TEXT NOT NULL CHECK(length(end_date)=10),
            monthly_allocations TEXT,
            alert_thresholds TEXT,
            alerts_enabled INTEGER NOT NULL CHECK(alerts_enabled IN (0,1))
        ) STRICT
        """;

    private const string CategoryRulesSql = """
        CREATE TABLE CategoryRules (
            rule_id TEXT NOT NULL PRIMARY KEY,
            name TEXT NOT NULL CHECK(length(name) BETWEEN 1 AND 120),
            priority INTEGER NOT NULL CHECK(priority>=0),
            enabled INTEGER NOT NULL CHECK(enabled IN (0,1)),
            conditions_json TEXT NOT NULL CHECK(length(CAST(conditions_json AS BLOB)) BETWEEN 2 AND 16384),
            action_category_id TEXT REFERENCES Categories(category_id),
            action_subcategory_id TEXT REFERENCES Categories(category_id),
            action_payee_id TEXT REFERENCES Payees(payee_id),
            action_method_id TEXT REFERENCES PaymentMethods(payment_method_id),
            created_utc TEXT NOT NULL,
            modified_utc TEXT NOT NULL
        ) STRICT
        """;

    private const string LoansSql = """
        CREATE TABLE Loans (
            loan_id TEXT NOT NULL PRIMARY KEY,
            name TEXT NOT NULL CHECK(length(name) BETWEEN 1 AND 120),
            currency TEXT NOT NULL REFERENCES Currencies(code),
            principal_minor INTEGER NOT NULL CHECK(principal_minor>0),
            annual_rate_text TEXT NOT NULL,
            term_months INTEGER NOT NULL CHECK(term_months BETWEEN 1 AND 600),
            start_date TEXT NOT NULL CHECK(length(start_date)=10),
            frequency INTEGER NOT NULL CHECK(frequency IN (0,1,2,3)),
            amortization_kind INTEGER NOT NULL CHECK(amortization_kind IN (0,1,2)),
            fixed_payment_minor INTEGER CHECK(fixed_payment_minor IS NULL OR fixed_payment_minor>=0),
            fees_minor INTEGER NOT NULL CHECK(fees_minor>=0),
            insurance_per_period_minor INTEGER NOT NULL CHECK(insurance_per_period_minor>=0),
            debt_account_id TEXT REFERENCES Accounts(account_id),
            payment_account_id TEXT REFERENCES Accounts(account_id),
            notes TEXT,
            created_utc TEXT NOT NULL,
            modified_utc TEXT NOT NULL
        ) STRICT
        """;

    private const string PlanningSql = BudgetDefinitionsSql + ";" + CategoryRulesSql + ";" + LoansSql + ";";

    internal static void UpgradeV10(SqliteConnection connection)
    {
        var original = ReadValidated(connection, true);
        if (original.SchemaVersion != 10)
            throw Error(DocumentError.UnsupportedVersion, L.Get("MonetaFile.UnknownDiagram"));
        using var transaction = connection.BeginTransaction();
        Execute(connection,
            PlanningSql + "UPDATE Document SET schema_version=11,min_reader=11,min_writer=11; PRAGMA user_version=11;",
            transaction);
        InsertHistory(connection, transaction, 11, 10, "v10-to-v11", "planning-rules-loans-v11");
        VerifySnapshot(original with { SchemaVersion = 11 }, ReadWithinTransaction(connection, true, transaction));
        transaction.Commit();
    }

    private static void AddPlanningSchema(Dictionary<string, string> tables, Dictionary<string, string> indexes)
    {
        foreach (var (table, sql) in new[]
                 {
                     ("BudgetDefinitions", BudgetDefinitionsSql),
                     ("CategoryRules", CategoryRulesSql),
                     ("Loans", LoansSql)
                 })
        {
            tables.Add(table, sql);
            indexes.Add($"sqlite_autoindex_{table}_1", table);
        }
    }

    private const int MaxBudgetJsonBytes = 4096;
    private const int MaxRuleConditionsJsonBytes = 16384;
    private static readonly JsonSerializerOptions BoundedPlanningJson = new() { MaxDepth = 8 };

    private static void RemoveObsoleteLoans(SqliteConnection connection, SqliteTransaction transaction,
        FinancialDocument desired, FinancialDocument? previous)
    {
        if (previous is null || previous.Loans.Count == 0) return;
        var desiredIds = desired.Loans.Select(l => l.Id).ToHashSet();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM Loans WHERE loan_id=$id;";
        var id = command.Parameters.Add("$id", SqliteType.Text);
        foreach (var old in previous.Loans)
        {
            if (!desiredIds.Contains(old.Id))
            {
                id.Value = old.Id.ToString("D");
                command.ExecuteNonQuery();
            }
        }
    }

    private static FinancialDocument ReadPlanning(SqliteConnection connection, FinancialDocument snapshot, SqliteTransaction transaction)
    {
        using var query = connection.CreateCommand();
        query.Transaction = transaction;

        // Enforce strict byte bounds in SQLite before materializing JSON columns in managed memory.
        if (Integer(connection, $"SELECT EXISTS(SELECT 1 FROM BudgetDefinitions WHERE (monthly_allocations IS NOT NULL AND length(CAST(monthly_allocations AS BLOB)) > {MaxBudgetJsonBytes}) OR (alert_thresholds IS NOT NULL AND length(CAST(alert_thresholds AS BLOB)) > {MaxBudgetJsonBytes}));", transaction) != 0)
            throw Error(DocumentError.Corrupt, L.Get("MonetaFile.TheRecordedDataViolatesTheFileSInvariants"));
        if (Integer(connection, $"SELECT EXISTS(SELECT 1 FROM CategoryRules WHERE length(CAST(conditions_json AS BLOB)) > {MaxRuleConditionsJsonBytes});", transaction) != 0)
            throw Error(DocumentError.Corrupt, L.Get("Rules.InvalidOperator"));

        // 1. Extended budget definitions (optional per budget row; legacy budgets stay Monthly/Expense).
        var extended = new Dictionary<Guid, (BudgetKind Kind, BudgetPeriodKind PeriodKind, DateOnly EndDate, long[]? Allocs, decimal[]? Thresholds, bool AlertsEnabled)>();
        query.CommandText = "SELECT budget_id,kind,period_kind,end_date,monthly_allocations,alert_thresholds,alerts_enabled FROM BudgetDefinitions ORDER BY budget_id;";
        using (var reader = query.ExecuteReader())
        {
            while (reader.Read())
            {
                var id = ReadGuid(reader.GetString(0));
                var kind = (BudgetKind)reader.GetInt32(1);
                var periodKind = (BudgetPeriodKind)reader.GetInt32(2);
                var endDate = DateOnly.ParseExact(reader.GetString(3), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                long[]? allocs;
                decimal[]? thresholds;
                try
                {
                    allocs = reader.IsDBNull(4) ? null : JsonSerializer.Deserialize<long[]>(reader.GetString(4), BoundedPlanningJson);
                    thresholds = reader.IsDBNull(5) ? null : JsonSerializer.Deserialize<decimal[]>(reader.GetString(5), BoundedPlanningJson);
                }
                catch (JsonException ex)
                {
                    throw new DocumentException(DocumentError.Corrupt, L.Get("MonetaFile.TheRecordedDataViolatesTheFileSInvariants"), ex);
                }
                var alertsEnabled = ReadBoolean(reader, 6);
                extended[id] = (kind, periodKind, endDate, allocs, thresholds, alertsEnabled);
            }
        }

        var budgets = snapshot.Budgets.Select(b =>
        {
            if (!extended.TryGetValue(b.Id, out var ext))
            {
                b.Validate(snapshot);
                return b;
            }
            var updated = b with
            {
                Kind = ext.Kind,
                PeriodKind = ext.PeriodKind,
                EndDate = ext.PeriodKind == BudgetPeriodKind.Custom ? ext.EndDate : null,
                MonthlyAllocationsMinor = ext.Allocs is null ? null : Array.AsReadOnly(ext.Allocs),
                AlertThresholds = ext.Thresholds is null ? null : Array.AsReadOnly(ext.Thresholds),
                AlertsEnabled = ext.AlertsEnabled
            };
            updated.Validate(snapshot);
            return updated;
        }).ToArray();

        // 2. Categorization rules
        var rules = new List<CategoryRule>();
        query.CommandText = """
            SELECT rule_id,name,priority,enabled,conditions_json,
                   action_category_id,action_subcategory_id,action_payee_id,action_method_id,
                   created_utc,modified_utc
            FROM CategoryRules ORDER BY priority,rule_id;
            """;
        using (var reader = query.ExecuteReader())
        {
            while (reader.Read())
            {
                var id = ReadGuid(reader.GetString(0));
                RuleConditions conditions;
                try
                {
                    conditions = JsonSerializer.Deserialize<RuleConditions>(reader.GetString(4), BoundedPlanningJson)
                        ?? throw Error(DocumentError.Corrupt, L.Get("Rules.InvalidOperator"));
                }
                catch (JsonException ex)
                {
                    throw new DocumentException(DocumentError.Corrupt, L.Get("Rules.InvalidOperator"), ex);
                }
                var rule = new CategoryRule(
                    id,
                    reader.GetString(1),
                    checked((int)reader.GetInt64(2)),
                    ReadBoolean(reader, 3),
                    conditions,
                    NullableId(reader, 5),
                    NullableId(reader, 6),
                    NullableId(reader, 7),
                    NullableId(reader, 8),
                    ReadTimestamp(reader.GetString(9)),
                    ReadTimestamp(reader.GetString(10)));
                rule.Validate(snapshot);
                rules.Add(rule);
            }
        }

        // 3. Loans
        var loans = new List<LoanTerms>();
        query.CommandText = """
            SELECT loan_id,name,currency,principal_minor,annual_rate_text,term_months,start_date,
                   frequency,amortization_kind,fixed_payment_minor,fees_minor,insurance_per_period_minor,
                   debt_account_id,payment_account_id,notes,created_utc,modified_utc
            FROM Loans ORDER BY loan_id;
            """;
        using (var reader = query.ExecuteReader())
        {
            while (reader.Read())
            {
                var id = ReadGuid(reader.GetString(0));
                if (!decimal.TryParse(reader.GetString(4), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                        CultureInfo.InvariantCulture, out var rate))
                    throw Error(DocumentError.Corrupt, L.Get("Loan.InvalidRate"));
                var startDate = DateOnly.ParseExact(reader.GetString(6), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                var loan = new LoanTerms(
                    id,
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetInt64(3),
                    rate,
                    checked((int)reader.GetInt64(5)),
                    startDate,
                    (LoanFrequency)reader.GetInt32(7),
                    (LoanAmortizationKind)reader.GetInt32(8),
                    reader.IsDBNull(9) ? null : reader.GetInt64(9),
                    reader.GetInt64(10),
                    reader.GetInt64(11),
                    NullableId(reader, 12),
                    NullableId(reader, 13),
                    reader.IsDBNull(14) ? null : reader.GetString(14),
                    ReadTimestamp(reader.GetString(15)),
                    ReadTimestamp(reader.GetString(16)));
                loan.Validate(snapshot);
                loans.Add(loan);
            }
        }

        return snapshot with
        {
            Budgets = Array.AsReadOnly(budgets),
            CategoryRules = rules.AsReadOnly(),
            Loans = loans.AsReadOnly()
        };
    }

    private static void ValidatePlanning(FinancialDocument value)
    {
        if (value.CategoryRules.Select(r => r.Id).Distinct().Count() != value.CategoryRules.Count)
            throw new ArgumentException(L.Get("Rules.InvalidName"));
        foreach (var rule in value.CategoryRules) rule.Validate(value);

        if (value.Loans.Select(l => l.Id).Distinct().Count() != value.Loans.Count)
            throw new ArgumentException(L.Get("Loan.InvalidName"));
        foreach (var loan in value.Loans) loan.Validate(value);
    }

    private static bool SameConditions(RuleConditions a, RuleConditions b) =>
        a with { AccountIds = b.AccountIds, CurrencyCodes = b.CurrencyCodes } == b &&
        (a.AccountIds ?? []).Order().SequenceEqual((b.AccountIds ?? []).Order()) &&
        (a.CurrencyCodes ?? []).Order(StringComparer.Ordinal).SequenceEqual((b.CurrencyCodes ?? []).Order(StringComparer.Ordinal));

    private static bool SameRule(CategoryRule a, CategoryRule b) =>
        a with { Conditions = b.Conditions } == b && SameConditions(a.Conditions, b.Conditions);

    private static bool SamePlanning(FinancialDocument left, FinancialDocument right) =>
        left.CategoryRules.Count == right.CategoryRules.Count &&
        left.CategoryRules.OrderBy(r => r.Id).Zip(right.CategoryRules.OrderBy(r => r.Id), SameRule).All(eq => eq) &&
        left.Loans.Count == right.Loans.Count &&
        left.Loans.OrderBy(l => l.Id).SequenceEqual(right.Loans.OrderBy(l => l.Id));

    private static void WritePlanning(SqliteConnection connection, SqliteTransaction transaction,
        FinancialDocument desired, FinancialDocument? previous)
    {
        using var write = connection.CreateCommand();
        write.Transaction = transaction;

        void Run(string sql, params (string Name, object Value)[] values)
        {
            write.CommandText = sql;
            write.Parameters.Clear();
            foreach (var (name, value) in values) write.Parameters.AddWithValue(name, value);
            write.ExecuteNonQuery();
        }

        // 1. Extended budget definitions (BudgetDefinitions cascade-deletes when Budgets row is removed)
        var priorBudgets = (previous?.Budgets ?? []).ToDictionary(b => b.Id);
        foreach (var budget in desired.Budgets)
        {
            if (priorBudgets.TryGetValue(budget.Id, out var prior) && SameBudget(budget, prior))
                continue;
            Run("DELETE FROM BudgetDefinitions WHERE budget_id=$id;", ("$id", budget.Id.ToString("D")));
            if (budget.HasExtendedDefinition)
            {
                Run("""
                    INSERT INTO BudgetDefinitions(budget_id,kind,period_kind,end_date,monthly_allocations,alert_thresholds,alerts_enabled)
                    VALUES($id,$kind,$period,$end,$allocs,$thresholds,$alerts);
                    """,
                    ("$id", budget.Id.ToString("D")),
                    ("$kind", (int)budget.Kind),
                    ("$period", (int)budget.PeriodKind),
                    ("$end", budget.End.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                    ("$allocs", budget.MonthlyAllocationsMinor is { } allocs ? (object)JsonSerializer.Serialize(allocs) : DBNull.Value),
                    ("$thresholds", budget.AlertThresholds is { } thresh ? (object)JsonSerializer.Serialize(thresh) : DBNull.Value),
                    ("$alerts", budget.AlertsEnabled ? 1 : 0));
            }
        }

        // 2. Category rules (replace changed/removed rows cleanly)
        if (previous is not null)
        {
            var desiredRuleIds = desired.CategoryRules.Select(r => r.Id).ToHashSet();
            foreach (var old in previous.CategoryRules)
            {
                if (!desiredRuleIds.Contains(old.Id))
                    Run("DELETE FROM CategoryRules WHERE rule_id=$id;", ("$id", old.Id.ToString("D")));
            }
        }
        var priorRules = (previous?.CategoryRules ?? []).ToDictionary(r => r.Id);
        foreach (var rule in desired.CategoryRules)
        {
            if (priorRules.TryGetValue(rule.Id, out var old) && SameRule(rule, old)) continue;
            var created = rule.CreatedUtc == default ? desired.ModifiedUtc : rule.CreatedUtc;
            var modified = rule.ModifiedUtc == default ? desired.ModifiedUtc : rule.ModifiedUtc;
            Run("DELETE FROM CategoryRules WHERE rule_id=$id;", ("$id", rule.Id.ToString("D")));
            Run("""
                INSERT INTO CategoryRules(rule_id,name,priority,enabled,conditions_json,
                    action_category_id,action_subcategory_id,action_payee_id,action_method_id,created_utc,modified_utc)
                VALUES($id,$name,$prio,$enabled,$cond,$cat,$sub,$payee,$method,$created,$modified);
                """,
                ("$id", rule.Id.ToString("D")),
                ("$name", rule.Name),
                ("$prio", rule.Priority),
                ("$enabled", rule.Enabled ? 1 : 0),
                ("$cond", JsonSerializer.Serialize(rule.Conditions)),
                ("$cat", SqlId(rule.CategoryId)),
                ("$sub", SqlId(rule.SubcategoryId)),
                ("$payee", SqlId(rule.PayeeId)),
                ("$method", SqlId(rule.PaymentMethodId)),
                ("$created", created.ToString("O", CultureInfo.InvariantCulture)),
                ("$modified", modified.ToString("O", CultureInfo.InvariantCulture)));
        }

        // 3. Loans
        if (previous is not null)
        {
            var desiredLoanIds = desired.Loans.Select(l => l.Id).ToHashSet();
            foreach (var old in previous.Loans)
            {
                if (!desiredLoanIds.Contains(old.Id))
                    Run("DELETE FROM Loans WHERE loan_id=$id;", ("$id", old.Id.ToString("D")));
            }
        }
        var priorLoans = (previous?.Loans ?? []).ToDictionary(l => l.Id);
        foreach (var loan in desired.Loans)
        {
            if (priorLoans.TryGetValue(loan.Id, out var old) && old == loan) continue;
            var created = loan.CreatedUtc == default ? desired.ModifiedUtc : loan.CreatedUtc;
            var modified = loan.ModifiedUtc == default ? desired.ModifiedUtc : loan.ModifiedUtc;
            Run("DELETE FROM Loans WHERE loan_id=$id;", ("$id", loan.Id.ToString("D")));
            Run("""
                INSERT INTO Loans(loan_id,name,currency,principal_minor,annual_rate_text,term_months,start_date,
                    frequency,amortization_kind,fixed_payment_minor,fees_minor,insurance_per_period_minor,
                    debt_account_id,payment_account_id,notes,created_utc,modified_utc)
                VALUES($id,$name,$cur,$principal,$rate,$term,$start,$freq,$kind,$fixed,$fees,$ins,$debt,$pay,$notes,$created,$modified);
                """,
                ("$id", loan.Id.ToString("D")),
                ("$name", loan.Name),
                ("$cur", loan.CurrencyCode),
                ("$principal", loan.PrincipalMinor),
                ("$rate", loan.AnnualRate.ToString("G29", CultureInfo.InvariantCulture)),
                ("$term", loan.TermMonths),
                ("$start", loan.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                ("$freq", (int)loan.Frequency),
                ("$kind", (int)loan.Kind),
                ("$fixed", loan.FixedPaymentMinor.HasValue ? (object)loan.FixedPaymentMinor.Value : DBNull.Value),
                ("$fees", loan.FeesMinor),
                ("$ins", loan.InsurancePerPeriodMinor),
                ("$debt", SqlId(loan.DebtAccountId)),
                ("$pay", SqlId(loan.PaymentAccountId)),
                ("$notes", (object?)loan.Notes ?? DBNull.Value),
                ("$created", created.ToString("O", CultureInfo.InvariantCulture)),
                ("$modified", modified.ToString("O", CultureInfo.InvariantCulture)));
        }
    }
}
