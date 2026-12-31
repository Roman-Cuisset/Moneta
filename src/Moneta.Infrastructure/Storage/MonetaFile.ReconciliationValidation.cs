using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public sealed partial class MonetaFile
{
    private static (long Sessions, long Events) ValidateAndHashReconciliations(SqliteConnection connection,
        FinancialDocument metadata, LedgerLookup lookup, IncrementalHash digest, SqliteTransaction transaction)
    {
        long sessionCount = 0, eventCount = 0;
        var sessionsById = new Dictionary<Guid, ReconciliationSession>();
        var auditCounts = new Dictionary<Guid, (long Validated, long Reopened)>();
        using (var audits = connection.CreateCommand())
        {
            audits.Transaction = transaction;
            audits.CommandText = "SELECT session_id,kind,COUNT(*) FROM ReconciliationHistory WHERE session_id IS NOT NULL GROUP BY session_id,kind;";
            using var auditReader = audits.ExecuteReader();
            while (auditReader.Read())
            {
                var sid = ReadGuid(auditReader.GetString(0));
                var kind = auditReader.GetInt64(1);
                var count = auditReader.GetInt64(2);
                auditCounts.TryGetValue(sid, out var currentCounts);
                if (kind == 0) auditCounts[sid] = (count, currentCounts.Reopened);
                else if (kind == 1) auditCounts[sid] = (currentCounts.Validated, count);
                else throw new ArgumentException(L.Get("MonetaFile.InconsistentSurveyAudit"));
            }
        }
        ReconciliationSession? GetSessionCached(Guid id)
        {
            if (sessionsById.TryGetValue(id, out var cached)) return cached;
            var loaded = FindSession(connection, id, lookup, transaction);
            if (loaded is not null) sessionsById[id] = loaded;
            return loaded;
        }
        var hasExtra = lookup.HasExtraFields;
        var txColumnsPrefixed = string.Join(",", (hasExtra ? TransactionColumns13 : TransactionColumns).Split(',').Select(c => "t." + c));
        var entryColOffset = hasExtra ? 20 : 19;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction; command.CommandText = $"SELECT {SessionColumns} FROM Reconciliations ORDER BY session_id COLLATE BINARY;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var session = ReadSession(reader, lookup);
                sessionsById[session.Id] = session;
                var account = lookup.Accounts[session.AccountId];
                var previous = session.PreviousSessionId is { } previousId ? GetSessionCached(previousId) : null;
                // Validate headers with an empty, balanced projection; the actual exact sum is streamed below.
                ReconciliationRules.ValidateSession(session with { ExpectedClosingBalance = session.OpeningBalance, CalculatedBalance = session.OpeningBalance }, account, previous, Array.Empty<ReconciliationEntry>());
                if (previous is not null && (previous.ValidatedUtc > session.ValidatedUtc ||
                    (previous.ReopenedUtc is { } previousEnd && (previousEnd < session.ValidatedUtc ||
                    session.ReopenedUtc is null || session.ReopenedUtc > previousEnd))))
                    throw new ArgumentException(L.Get("MonetaFile.ChronologyOrOrderToReopenInvalidRecords"));
                var calculated = session.OpeningBalance;
                HashReader(digest, "session", reader);
                var sessionIdText = session.Id.ToString("D");
                using (var entriesCommand = connection.CreateCommand())
                {
                    entriesCommand.Transaction = transaction;
                    entriesCommand.CommandText = $"SELECT {txColumnsPrefixed},e.transaction_id,e.snapshot_version,e.snapshot_json FROM ReconciliationEntries e LEFT JOIN Transactions t ON t.transaction_id=e.transaction_id WHERE e.session_id=$id ORDER BY e.transaction_id COLLATE BINARY;";
                    entriesCommand.Parameters.AddWithValue("$id", sessionIdText);
                    using var entryReader = entriesCommand.ExecuteReader();
                    while (entryReader.Read())
                    {
                        if (entryReader.GetInt64(entryColOffset + 1) != 1) throw Error(DocumentError.Corrupt, L.Get("MonetaFile.UnknownInstantVersion"));
                        var entryTxIdText = entryReader.GetString(entryColOffset);
                        var json = entryReader.GetString(entryColOffset + 2);
                        var original = DecodeOperationSnapshot(json, metadata, lookup);
                        if (original.Id != ReadGuid(entryTxIdText)) throw Error(DocumentError.Corrupt, L.Get("MonetaFile.IdentityOfTheIncoherentInstant"));
                        HashValue(digest, "entry"); HashValue(digest, sessionIdText); HashValue(digest, entryTxIdText);
                        HashValue(digest, "1"); HashValue(digest, json);
                        if (original.AccountId != session.AccountId || original.Date > session.StatementDate || original.IsDeleted ||
                            original.Status is not (ReconciliationStatus.Unmarked or ReconciliationStatus.Marked) || original.ReconciliationId is not null ||
                            original.ModifiedUtc > session.ValidatedUtc)
                            throw new ArgumentException(L.Get("MonetaFile.MemberOfTheIneligibleList"));
                        calculated = checked(calculated + FinancialRules.SignedAmount(original));
                        if (entryReader.IsDBNull(0)) throw new ArgumentException(L.Get("MonetaFile.MemberOfTheMissingStatement"));
                        var current = ReadTransaction(entryReader, lookup, hasExtra);
                        if (current.AccountId != session.AccountId || current.CreatedUtc != original.CreatedUtc ||
                            current.Revision <= original.Revision || current.ModifiedUtc < original.ModifiedUtc)
                            throw new ArgumentException(L.Get("MonetaFile.IncoherentIdentityOrHistoricalRevision"));
                        if (session.State == ReconciliationSessionState.Validated &&
                            (!ReconciliationRules.FinancialPayloadEquals(current, original) || current.Status != ReconciliationStatus.Reconciled ||
                            current.ReconciliationId != session.Id || current.Revision != checked(original.Revision + 1) || current.MarkedOn is null ||
                            (original.MarkedOn is not null && current.MarkedOn != original.MarkedOn)))
                            throw new ArgumentException(L.Get("MonetaFile.TheActiveContentDoesNotCorrespondToIts"));
                        if (session.State == ReconciliationSessionState.Reopened && current.Revision < checked(original.Revision + 2))
                            throw new ArgumentException(L.Get("MonetaFile.ReviewOfReopeningAbsent"));
                    }
                }
                if (calculated != session.CalculatedBalance || calculated != session.ExpectedClosingBalance)
                    throw new ArgumentException(L.Get("MonetaFile.NonZeroHistoricalDeviation"));
                auditCounts.TryGetValue(session.Id, out var counts);
                if (counts.Validated != 1 || counts.Reopened != (session.State == ReconciliationSessionState.Reopened ? 1 : 0))
                    throw new ArgumentException(L.Get("MonetaFile.HistoryOfIncompleteValidationOrReopening"));
                sessionCount++;
            }
        }
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction; command.CommandText = $"SELECT {EventColumns} FROM ReconciliationHistory ORDER BY event_id COLLATE BINARY;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var audit = ReadEvent(reader, metadata, lookup); ValidateAuditShape(audit, metadata, lookup);
                if (audit.SessionId is { } id)
                {
                    var session = GetSessionCached(id) ?? throw new ArgumentException(L.Get("MonetaFile.AuditStatementMissing"));
                    if (audit.Kind == ReconciliationEventKind.Validated ? audit.OccurredUtc != session.ValidatedUtc :
                        session.State != ReconciliationSessionState.Reopened || audit.OccurredUtc != session.ReopenedUtc || audit.Reason != session.ReopenReason)
                        throw new ArgumentException(L.Get("MonetaFile.IncoherentSurveyAudit"));
                }
                else
                {
                    var before = audit.OperationBefore!;
                    var current = FindTransaction(connection, before.Id, lookup, transaction) ?? throw new ArgumentException(L.Get("MonetaFile.ReleasedTransactionAbsent"));
                    if (current.AccountId != before.AccountId || current.CreatedUtc != before.CreatedUtc ||
                        current.Revision <= before.Revision || current.ModifiedUtc < audit.OccurredUtc)
                        throw new ArgumentException(L.Get("MonetaFile.IncoherentReleaseAudit"));
                    using var duplicate = connection.CreateCommand(); duplicate.Transaction = transaction;
                    duplicate.CommandText = "SELECT COUNT(*) FROM ReconciliationHistory WHERE transaction_id=$id AND kind=2;";
                    duplicate.Parameters.AddWithValue("$id", before.Id.ToString("D"));
                    if ((long)duplicate.ExecuteScalar()! != 1) throw new ArgumentException(L.Get("MonetaFile.InheritedReleaseDuplicated"));
                }
                HashReader(digest, "event", reader); eventCount++;
            }
        }
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT 1 FROM Transactions t LEFT JOIN Reconciliations r ON r.session_id=t.reconciliation_id LEFT JOIN ReconciliationEntries e ON e.session_id=t.reconciliation_id AND e.transaction_id=t.transaction_id WHERE t.reconciliation_id IS NOT NULL AND (t.status<>2 OR t.is_deleted<>0 OR r.state<>0 OR r.account_id<>t.account_id OR e.transaction_id IS NULL) LIMIT 1;";
            if (command.ExecuteScalar() is not null) throw new ArgumentException(L.Get("MonetaFile.ReconciliationReferenceWithoutValidActiveMembership"));
            if (sessionCount > 0)
            {
                command.CommandText = "SELECT 1 FROM Transactions t WHERE t.account_id IN (SELECT DISTINCT account_id FROM Reconciliations) AND t.status=2 AND t.is_deleted=0 AND t.reconciliation_id IS NULL LIMIT 1;";
                if (command.ExecuteScalar() is not null) throw new ArgumentException(L.Get("MonetaFile.ActiveLegacyReconciliationIncompatibleWithSurveyHistory"));
            }
        }
        // Stream sibling lifetimes in order; parent lifetime/date containment above then
        // proves a single active chain. Memory is constant even for repeated historical roots.
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT account_id,previous_session_id,validated_utc,reopened_utc FROM Reconciliations ORDER BY account_id COLLATE BINARY,previous_session_id COLLATE BINARY,validated_utc,CASE WHEN reopened_utc=validated_utc THEN 0 ELSE 1 END,session_id COLLATE BINARY;";
            using var reader = command.ExecuteReader();
            string? lastAccount = null, lastPrevious = null;
            DateTimeOffset? lastEnd = null;
            while (reader.Read())
            {
                var account = reader.GetString(0); var previous = reader.IsDBNull(1) ? null : reader.GetString(1);
                var start = ReadTimestamp(reader.GetString(2));
                if (account == lastAccount && previous == lastPrevious && (lastEnd is null || start < lastEnd))
                    throw new ArgumentException(L.Get("MonetaFile.ForkInTheHistoricalSurveyChain"));
                lastAccount = account; lastPrevious = previous;
                lastEnd = reader.IsDBNull(3) ? null : ReadTimestamp(reader.GetString(3));
            }
        }
        return (sessionCount, eventCount);
    }

    private static void HashReader(IncrementalHash digest, string kind, SqliteDataReader reader)
    {
        HashValue(digest, kind);
        for (var index = 0; index < reader.FieldCount; index++)
            HashColumn(digest, reader, index);
    }
}
