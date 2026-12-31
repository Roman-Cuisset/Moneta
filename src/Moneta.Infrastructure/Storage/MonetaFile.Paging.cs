using System.Globalization;
using Microsoft.Data.Sqlite;
using Moneta.Core;

namespace Moneta.Infrastructure.Storage;

public sealed partial class MonetaFile
{
    private readonly record struct LedgerLight(Guid Id, string CanonicalId, DateOnly Date, DateTimeOffset CreatedUtc, decimal SignedAmount, ReconciliationStatus Status);

    public LedgerPage ReadPage(Account account, int offset, int pageSize, IReadOnlyCollection<TransactionChange> pending,
        Guid? anchorId = null, bool newestFirst = false)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(pending);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, 100);
        try
        {
            var overlay = new Dictionary<Guid, Transaction>();
            foreach (var change in pending)
            {
                if (change?.Value is not { } value || !overlay.TryAdd(value.Id, value))
                    throw new ArgumentException(L.Get("MonetaFile.DraftTransactionAbsentOrDuplicated"));
                if (value.AccountId == account.Id && (value.Currency != account.Currency || value.Amount < 0 ||
                    !Enum.IsDefined(value.Direction) || !Enum.IsDefined(value.Status) || value.Date == default || value.CreatedUtc.Offset != TimeSpan.Zero))
                    throw new ArgumentException(L.Get("MonetaFile.IncoherentDraftValuesWithTheAccount"));
                if (value.AccountId == account.Id) _ = ExactMoney.ToMinorUnits(value.Amount, account.Currency);
            }
            var pendingRows = overlay.Values.Where(value => value.AccountId == account.Id && !value.IsDeleted)
                .Select(value => new LedgerLight(value.Id, value.Id.ToString("D"), value.Date, value.CreatedUtc, FinancialRules.SignedAmount(value), value.Status))
                .OrderBy(value => value.Date).ThenBy(value => value.CreatedUtc).ThenBy(value => value.CanonicalId, StringComparer.Ordinal).ToArray();
            using var transaction = Connection.BeginTransaction(deferred: true);
            long count = 0, anchorIndex = -1;
            var balance = account.OpeningBalance;
            var pointedBalance = account.OpeningBalance;
            decimal unmarkedAmount = 0;
            // Retain a bounded tail during the totals scan for the most recent pages,
            // or capture the chronological window directly when offset is known upfront.
            const int RecentWindowLimit = 1000;
            var tailLength = (long)offset + pageSize;
            var latestRows = newestFirst && tailLength <= RecentWindowLimit
                ? new (Guid Id, decimal PriorBalance)[(int)tailLength]
                : null;
            var captureChronological = !newestFirst && anchorId is null;
            var chronoPageIds = captureChronological ? new List<Guid>(pageSize) : null;
            var chronoBefore = account.OpeningBalance;
            var chronoCapturedBefore = false;
            foreach (var value in StreamEffectiveRows(account, overlay, pendingRows, transaction))
            {
                if (value.Id == anchorId) anchorIndex = count;
                if (latestRows is not null) latestRows[(int)(count % latestRows.Length)] = (value.Id, balance);
                if (chronoPageIds is not null)
                {
                    if (count == offset) { chronoBefore = balance; chronoCapturedBefore = true; }
                    if (count >= offset && chronoPageIds.Count < pageSize) chronoPageIds.Add(value.Id);
                }
                balance = checked(balance + value.SignedAmount);
                if (value.Status == ReconciliationStatus.Unmarked) unmarkedAmount = checked(unmarkedAmount + value.SignedAmount);
                else pointedBalance = checked(pointedBalance + value.SignedAmount);
                count = checked(count + 1);
            }
            if (newestFirst && anchorIndex >= 0) anchorIndex = count - 1 - anchorIndex;
            var requestedOffset = anchorIndex >= 0 ? anchorIndex / pageSize * pageSize : offset;
            var lastOffset = count == 0 ? 0 : (count - 1) / pageSize * pageSize;
            var actualOffset = checked((int)Math.Min(requestedOffset, lastOffset));
            var chronologicalStart = newestFirst ? Math.Max(0, count - actualOffset - pageSize) : actualOffset;
            var before = account.OpeningBalance;
            var pageLength = (int)Math.Min(pageSize, count - actualOffset);
            var pageIds = new List<Guid>(pageLength);
            if (latestRows is not null && pageLength > 0 && count - chronologicalStart <= latestRows.Length)
            {
                before = latestRows[(int)(chronologicalStart % latestRows.Length)].PriorBalance;
                for (var index = chronologicalStart; index < chronologicalStart + pageLength; index++)
                    pageIds.Add(latestRows[(int)(index % latestRows.Length)].Id);
            }
            else if (chronoPageIds is not null && pageLength > 0 && actualOffset == offset && chronoCapturedBefore && chronoPageIds.Count == pageLength)
            {
                before = chronoBefore;
                pageIds.AddRange(chronoPageIds);
            }
            else if (pageLength > 0)
            {
                long index = 0;
                foreach (var value in StreamEffectiveRows(account, overlay, pendingRows, transaction))
                {
                    if (index < chronologicalStart) before = checked(before + value.SignedAmount);
                    else if (pageIds.Count < pageLength) pageIds.Add(value.Id);
                    else break;
                    index++;
                }
            }
            if (newestFirst) pageIds.Reverse();
            var lookup = ledgerLookup;
            var rows = new List<Transaction>(pageIds.Count);
            var storedIds = new List<Guid>(pageIds.Count);
            foreach (var id in pageIds)
                if (!overlay.ContainsKey(id)) storedIds.Add(id);
            var storedById = FindTransactionsByIds(Connection, storedIds, lookup, transaction);
            foreach (var id in pageIds)
            {
                if (overlay.TryGetValue(id, out var draft)) rows.Add(draft);
                else
                {
                    if (!storedById.TryGetValue(id, out var value))
                        throw Error(DocumentError.Corrupt, L.Get("MonetaFile.AnTransactionOnThePageCouldNotBe"));
                    FinancialRules.ValidateTransaction(value, Snapshot, lookup.Catalog);
                    rows.Add(value);
                }
            }
            var transferIds = ReadPageTransferIds(pageIds, transaction);
            transaction.Commit();
            return new(rows.AsReadOnly(), before, balance, count, actualOffset)
            {
                NewestFirst = newestFirst, Totals = new(balance, pointedBalance, unmarkedAmount), TransferIds = transferIds
            };
        }
        catch (Exception exception) when (exception is not DocumentException) { throw Translate(exception, DocumentError.InvalidData); }
    }

    private IEnumerable<LedgerLight> StreamEffectiveRows(Account account, IReadOnlyDictionary<Guid, Transaction> overlay, LedgerLight[] pending, SqliteTransaction transaction)
    {
        using var command = Connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT transaction_id,date,created_utc,amount_minor,direction,native_code,status,reconciliation_id FROM Transactions WHERE account_id=$account AND is_deleted=0 ORDER BY date,created_utc,transaction_id COLLATE BINARY;";
        command.Parameters.AddWithValue("$account", account.Id.ToString("D"));
        using var reader = command.ExecuteReader();
        var nextPending = 0;
        while (reader.Read())
        {
            var canonicalId = reader.GetString(0);
            var id = ReadGuid(canonicalId);
            if (overlay.ContainsKey(id)) continue;
            if (!DateOnly.TryParseExact(reader.GetString(1), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) || date == default)
                throw Error(DocumentError.Corrupt, L.Get("MonetaFile.DateOfTransactionNotValid"));
            var created = ReadTimestamp(reader.GetString(2));
            var minor = reader.GetInt64(3);
            var direction = reader.GetInt64(4);
            if (minor < 0 || direction is not (0 or 1) || reader.GetString(5) != account.Currency.Code)
                throw Error(DocumentError.Corrupt, L.Get("MonetaFile.InvalidAmountOrCurrencyOfTheTransaction"));
            var amount = ExactMoney.FromMinorUnits(minor, account.Currency);
            var status = (ReconciliationStatus)checked((int)reader.GetInt64(6));
            if (!Enum.IsDefined(status) || (!reader.IsDBNull(7) && status != ReconciliationStatus.Reconciled))
                throw Error(DocumentError.Corrupt, L.Get("MonetaFile.IncoherentScoreState"));
            var value = new LedgerLight(id, canonicalId, date, created, direction == 0 ? -amount : amount, status);
            while (nextPending < pending.Length && CompareLight(pending[nextPending], value) < 0) yield return pending[nextPending++];
            yield return value;
        }
        while (nextPending < pending.Length) yield return pending[nextPending++];
    }

    private static int CompareLight(LedgerLight left, LedgerLight right)
    {
        var date = left.Date.CompareTo(right.Date);
        if (date != 0) return date;
        var created = left.CreatedUtc.CompareTo(right.CreatedUtc);
        return created != 0 ? created : string.CompareOrdinal(left.CanonicalId, right.CanonicalId);
    }
}
