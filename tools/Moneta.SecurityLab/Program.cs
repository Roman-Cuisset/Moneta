using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Moneta.Core;
using Moneta.Infrastructure.Storage;


if (args is ["historical", var folder]) { Recovery.Historical(folder); return; }
if (args is ["crash"]) { Recovery.Crash(); return; }
if (args is ["crash-wal"]) { Recovery.CrashWal(); return; }
if (args is ["crash-migration"]) { Recovery.CrashMigration(); return; }
if (args is ["interrupt", var task]) { Recovery.Interrupt(task); return; }
if (args is ["interrupt-migration", var mode, var phase]) { Recovery.InterruptMigration(mode, phase); return; }
if (args is not (["bench"] or ["smoke"])) throw new ArgumentException("bench | smoke | crash | crash-wal | crash-migration");

using var process = Process.GetCurrentProcess();
var pass = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToCharArray();
var replacement = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToCharArray();
var eur = new CurrencyRegistry().Get("EUR");
var usd = new Currency("USD", "Dollar US", 2);
foreach (var count in args[0] == "bench" ? new[] { 100, 10000, 50000, 100000 } : [100])
{
    var acc1 = new Account(Guid.NewGuid(), "Courant EUR", eur, 10_000m)
    { Coordinates = new(NationalAccount: "0000123", BankCode: "00101") };
    var acc2 = new Account(Guid.NewGuid(), "Épargne EUR", eur, 25_000m);
    var acc3 = new Account(Guid.NewGuid(), "Voyage USD", usd, 5_000m);
    var catFood = new LedgerCategory(Guid.NewGuid(), "Alimentation");
    var catRent = new LedgerCategory(Guid.NewGuid(), "Logement");
    var catIncome = new LedgerCategory(Guid.NewGuid(), "Revenus");
    var payee1 = new LedgerPayee(Guid.NewGuid(), "Marché");
    var payee2 = new LedgerPayee(Guid.NewGuid(), "Bailleur");
    var method = new PaymentMethod(Guid.NewGuid(), "Carte");
    var budget = new BudgetPlan(Guid.NewGuid(), "Alimentation Annuel", new(2026, 1, 1), "EUR", 600_000, [acc1.Id], [catFood.Id])
    {
        PeriodKind = BudgetPeriodKind.Annual,
        MonthlyAllocationsMinor = BudgetAllocation.SplitAnnualExact(600_000)
    };
    var rule = new CategoryRule(Guid.NewGuid(), "Marché", 0, true, new(LabelValue: "Marché"), catFood.Id, null, payee1.Id, method.Id);
    var doc = FinancialDocument.New($"Scale-{count}") with
    {
        Currencies = [eur, usd],
        Accounts = [acc1, acc2, acc3],
        SelectedAccountId = acc1.Id,
        Categories = [catFood, catRent, catIncome],
        Payees = [payee1, payee2],
        PaymentMethods = [method],
        Budgets = [budget],
        CategoryRules = [rule]
    };

    var now = DateTimeOffset.UtcNow;
    var startDay = new DateOnly(2024, 1, 1);
    var accounts = new[] { acc1, acc2, acc3 };
    var cats = new[] { (catFood, "Alimentation"), (catRent, "Logement"), (catIncome, "Revenus") };
    var changes = new TransactionChange[count];
    for (var i = 0; i < count; i++)
    {
        var a = accounts[i % 3];
        var (c, cname) = cats[i % 3];
        var isInc = i % 3 == 2;
        var tx = new Transaction(
            Guid.NewGuid(), a.Id, startDay.AddDays(i % 900),
            i % 5 == 0 ? $"Marché synthétique {i}" : $"Opération {i}",
            new Payee(i % 2 == 0 ? payee1.Name : payee2.Name),
            new Category(cname),
            10m + (i % 150),
            a.Currency,
            isInc ? TransactionDirection.Credit : TransactionDirection.Debit,
            ReconciliationStatus.Unmarked, "")
        {
            PayeeId = i % 2 == 0 ? payee1.Id : payee2.Id,
            CategoryId = c.Id,
            PaymentMethodId = method.Id,
            PaymentMode = method.Name,
            CreatedUtc = now, ModifiedUtc = now, Revision = 1
        };
        changes[i] = new TransactionChange(tx, 0);
    }
    var data = new[] { 4096, 256 * 1024, 4 * 1024 * 1024 }.Select(RandomNumberGenerator.GetBytes).ToArray();
    var ids = data.Select(_ => Guid.NewGuid()).ToArray();
    for (int trial = 1; trial <= (args[0] == "bench" ? 2 : 1); trial++)
    foreach (var encrypted in trial == 1 ? new[] { false, true } : [true, false])
    {
        var dir = Directory.CreateTempSubdirectory("Moneta42-lab-").FullName;
        string PathOf(string name) => Path.Combine(dir, name + ".moneta");
        var path = PathOf("db");
        var backup = PathOf("backup");
        void Measure(string action, Action test)
        {
            process.Refresh();
            var cpu = process.TotalProcessorTime;
            var allocated = GC.GetTotalAllocatedBytes(true);
            var watch = Stopwatch.StartNew();
            test();
            watch.Stop();
            var bytes = GC.GetTotalAllocatedBytes(true) - allocated;
            process.Refresh();
            Console.WriteLine(JsonSerializer.Serialize(new { count, trial, encrypted, action, ms = watch.Elapsed.TotalMilliseconds,
                cpu = (process.TotalProcessorTime - cpu).TotalMilliseconds, allocated = bytes,
                rss = process.WorkingSet64, peak = process.PeakWorkingSet64,
                disk = Directory.EnumerateFiles(dir, "db.moneta*").Sum(p => new FileInfo(p).Length) }));
        }
        try
        {
            if (encrypted) Measure("kdf", () => ProtectionKey.Derive(pass).Dispose());
            Measure("create", () => (encrypted ? MonetaFile.CreateProtected(path, doc, pass, changes)
                : MonetaFile.Create(path, doc, changes)).Dispose());
            MonetaFile? opened = null;
            Measure("open", () => opened = encrypted ? MonetaFile.OpenProtected(path, pass) : MonetaFile.Open(path));
            using var file = opened!;
            var snap = file.Snapshot;
            if (file.Connection.ServerVersion != "3.55.0") throw new InvalidOperationException(file.Connection.ServerVersion);
            Measure("first", () => file.ReadPage(acc1, 0, 100, []));
            Measure("page", () => file.ReadPage(acc1, Math.Min(200, count / 5), 100, []));
            Measure("search", () => MonetaFile.SearchOperations(file.Reader, snap.Id, new() { Text = "Marché" }, 0));
            Measure("filter", () => MonetaFile.SearchOperations(file.Reader, snap.Id, new() { CategoryId = catFood.Id }, 0));
            Measure("totals", () => MonetaFile.ReadNetWorthHistory(file.Reader, snap, [acc1.Id, acc2.Id, acc3.Id], false, [new(2026, 6, 30)]));
            var report = new ReportCriteria(new(2026, 1, 1), new(2026, 12, 31), [acc1.Id, acc2.Id], false, null, eur, RateProvider.Nbrb, new(2026, 12, 31));
            Measure("report", () => MonetaFile.ReadReport(file.Reader, snap, report));
            Measure("save", () => file.Save(snap with { Name = "Synthetic" }));
            var edits = data.Select((bytes, i) => new AttachmentEdit.Add(ids[i], changes[0].Value.Id, $"sample{i}.pdf", bytes.Length,
                new MemoryStream(bytes))).ToArray();
            Measure("write", () => file.Save(file.Snapshot, attachments: edits));
            Measure("read", () => { foreach (var id in ids) file.CopyAttachmentTo(id, Stream.Null); });
            Measure("backup", () => { if (encrypted) file.BackupProtected(backup); else MonetaBackup.Create(file, backup); });
            var digest = MonetaBackup.Digest(file.Snapshot);
            Measure("restore", () =>
            {
                using var restored = encrypted ? MonetaFile.RestoreProtected(backup, PathOf("restored"), pass)
                    : MonetaBackup.Restore(backup, PathOf("restored"));
                if (MonetaBackup.Digest(restored.Snapshot) != digest) throw new InvalidDataException();
            });
            if (encrypted)
            {
                using var session = new ProtectedSession(file, TimeSpan.FromMinutes(10), _ => { });
                session.Lock();
                Measure("unlock", () => session.Unlock(pass));
                session.Lock();
                Measure("rotate", () => MonetaFile.ChangePassword(path, pass, replacement));
                using var check = MonetaFile.OpenProtected(path, replacement);
                if (MonetaBackup.Digest(check.Snapshot) != digest) throw new InvalidDataException();
            }
            else
            {
                file.Close();
                Measure("protect", () => MonetaFile.ProtectCopy(path, PathOf("converted"), pass).Dispose());
            }
        }
        finally { Directory.Delete(dir, true); }
    }
}
