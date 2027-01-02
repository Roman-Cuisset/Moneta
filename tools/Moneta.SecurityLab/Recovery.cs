using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Moneta.Core;
using Moneta.Infrastructure.Storage;

internal static class Recovery
{
    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    private static void Require(bool success)
    {
        if (!success) throw new InvalidDataException();
    }

    internal static void Historical(string folder)
    {
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToCharArray();
        foreach (var (file, archive, expected) in new[]
        {
            ("legacy-v10", "legacy-v10.bak", "7F959E7DDF3401186CAF82759D8A3FC29B26D568C72FFE8788D23499CB6C22B7"),
            ("migrated-v11", "v11.bak", "F1CF99223AF1933319E912156D61D24EB8D55DFAA46ADD13D59E0AF069B70BE2")
        })
        {
            var dir = Directory.CreateTempSubdirectory("M42-historical-").FullName;
            string P(string name) => Path.Combine(dir, name + ".moneta");
            try
            {
                var original = Path.Combine(folder, file + ".moneta");
                Require(Hash(original) == expected);
                File.Copy(original, P("source"));
                foreach (var suffix in new[] { "", ".manifest.json" })
                    File.Copy(Path.Combine(folder, archive + ".moneta" + suffix), P("archive") + suffix);
                using var plain = MonetaBackup.Migrate(P("source"), P("plain"));
                using var restored = MonetaBackup.Restore(P("archive"), P("legacy"));
                using var encrypted = MonetaFile.ProtectCopy(P("source"), P("secure"), key);
                var version = encrypted.BackupProtected(P("backup"));
                using var replay = MonetaFile.RestoreProtected(version.Path, P("replay"), key, version);
                var digest = MonetaBackup.Digest(plain.Snapshot);
                Require(encrypted.Snapshot.BackupFamilyId != plain.Snapshot.BackupFamilyId);
                Require(replay.Snapshot.BackupFamilyId == encrypted.Snapshot.BackupFamilyId);
                foreach (var current in new[] { plain, restored, encrypted, replay })
                {
                    var snapshot = current.Snapshot;
                    var normalized = current == encrypted || current == replay
                        ? snapshot with { BackupFamilyId = plain.Snapshot.BackupFamilyId }
                        : snapshot;
                    Require(MonetaBackup.Digest(normalized) == digest);
                    var frozen = snapshot.FrozenReports.Single();
                    _ = MonetaFile.ReadFrozenReport(current.Reader, snapshot.Id, frozen.Id);
                    var rows = MonetaFile.ReadExport(current.Reader, snapshot, new(new()));
                    Require(rows.Operations.Count == 7 && snapshot.TransferCount == 1 && snapshot.Allocations.Count == 2);
                    Require(snapshot.AccountBalances!.OrderBy(k => k.Key).SequenceEqual(plain.Snapshot.AccountBalances!.OrderBy(k => k.Key)));
                }
                Require(Hash(P("source")) == expected && Hash(original) == expected);
                Console.WriteLine($"{file} before=after={expected} digest12={digest}");
            }
            finally { Directory.Delete(dir, true); }
        }
    }

    internal static void Crash()
    {
        foreach (var task in new[] { "create", "protect", "rotate", "backup", "restore", "save", "transaction" })
        {
            var dir = Directory.CreateTempSubdirectory("M42-crash-").FullName;
            try
            {
                var source = Path.Combine(dir, "source.moneta");
                var target = Path.Combine(dir, "new.moneta");
                var archive = Path.Combine(dir, "archive.moneta");
                var pass = RandomNumberGenerator.GetBytes(32);
                var key = Convert.ToHexString(pass).ToCharArray();
                using (var file = task == "protect" ? MonetaFile.Create(source, FinancialDocument.New("Synthetic"))
                    : MonetaFile.CreateProtected(source, FinancialDocument.New("Synthetic"), key))
                    if (task == "restore") file.BackupProtected(archive);
                var before = Hash(source);
                var info = new ProcessStartInfo(Environment.ProcessPath!, "interrupt " + task)
                {
                    WorkingDirectory = dir, CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true
                };
                using var worker = Process.Start(info)!;
                worker.StandardInput.BaseStream.Write(pass);
                worker.StandardInput.Close();
                if (!worker.WaitForExit(60000)) { worker.Kill(); worker.WaitForExit(); }
                Require(worker.ExitCode == 42 && !File.Exists(target) && Hash(source) == before);
                using var check = task == "protect" ? MonetaFile.Open(source) : MonetaFile.OpenProtected(source, key);
                Require(check.Snapshot.Name == "Synthetic");
                if (task == "restore") _ = MonetaFile.InspectProtectedBackup(archive, key);
                foreach (var part in Directory.GetFiles(dir, "*.part"))
                {
                    Require(File.ReadAllBytes(part).AsSpan().IndexOf("Synthetic"u8) < 0);
                    Require(MonetaFile.Identify(part) == MonetaFormat.Invalid);
                }
                Console.WriteLine(task + " interrupted, original unchanged and reopened");
            }
            finally { Directory.Delete(dir, true); }
        }
    }

    internal static void CrashWal()
    {
        var directory = Directory.CreateTempSubdirectory("M42-crash-");
        var path = Path.Combine(directory.FullName, "source.moneta");
        try
        {
            var account = new Account(Guid.NewGuid(), "Synthetic account", new CurrencyRegistry().Get("EUR"), 10m);
            MonetaFile.Create(path, FinancialDocument.New("Original synthetic SQLite") with { Accounts = [account] }).Dispose();
            var info = new ProcessStartInfo(Environment.ProcessPath!, "interrupt wal")
            {
                WorkingDirectory = directory.FullName, CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true
            };
            using var worker = Process.Start(info)!;
            worker.StandardInput.Close();
            if (!worker.WaitForExit(30000)) { worker.Kill(); worker.WaitForExit(); }
            Require(worker.ExitCode == 42 && File.Exists(path + "-wal") && new FileInfo(path + "-wal").Length > 32);
            using (var recovered = MonetaFile.Open(path))
            {
                Require(recovered.Snapshot.Name == "Committed before synthetic exit");
                var page = recovered.ReadPage(recovered.Snapshot.Accounts.Single(), 0, 100, []);
                Require(page.Transactions.Single().Amount == 1.25m && page.AccountBalance == 8.75m);
                using var command = recovered.Connection.CreateCommand();
                command.CommandText = "PRAGMA quick_check;";
                Require(command.ExecuteScalar() is "ok");
            }
            Require(!File.Exists(path + "-wal") && !File.Exists(path + "-shm") &&
                (!OperatingSystem.IsWindows() || !File.Exists(path + ".lock")));
            Console.WriteLine("plain WAL survived process exit, committed data recovered and companions closed");
        }
        finally { directory.Delete(recursive: true); }
    }

    internal static void Interrupt(string task)
    {
        if (!Console.IsInputRedirected || !new DirectoryInfo(Environment.CurrentDirectory).Name.StartsWith("M42-crash-"))
            throw new InvalidOperationException();
        if (task == "wal")
        {
            using var file = MonetaFile.Open("source.moneta");
            var account = file.Snapshot.Accounts.Single();
            var entry = new Transaction(Guid.NewGuid(), account.Id, new(2026, 1, 1), "Committed synthetic debit",
                new(""), new(""), 1.25m, account.Currency, TransactionDirection.Debit, ReconciliationStatus.Unmarked, "");
            file.Save(file.Snapshot with { Name = "Committed before synthetic exit" }, [new(entry, 0)]);
            Environment.Exit(42);
        }
        var pass = new byte[32];
        Console.OpenStandardInput().ReadExactly(pass);
        var key = Convert.ToHexString(pass).ToCharArray();
        MonetaFile.PublicationProbe.Value = phase => { if (phase == "partial") Environment.Exit(42); };
        const string source = "source.moneta", target = "new.moneta";
        switch (task)
        {
            case "create": MonetaFile.CreateProtected(target, FinancialDocument.New("Synthetic"), key); break;
            case "protect": MonetaFile.ProtectCopy(source, target, key); break;
            case "rotate": MonetaFile.ChangePassword(source, key, Convert.ToHexString(RandomNumberGenerator.GetBytes(32))); break;
            case "restore": MonetaFile.RestoreProtected("archive.moneta", target, key); break;
            default:
                using (var file = MonetaFile.OpenProtected(source, key))
                {
                    if (task == "backup") file.BackupProtected(target);
                    if (task == "save") file.Save(file.Snapshot with { Name = "Not committed" });
                    if (task == "transaction")
                    {
                        using var transaction = file.Connection.BeginTransaction();
                        using var command = file.Connection.CreateCommand();
                        command.Transaction = transaction;
                        command.CommandText = "UPDATE Document SET name='Not committed'";
                        command.ExecuteNonQuery();
                        Environment.Exit(42);
                    }
                }
                break;
        }
        throw new InvalidOperationException();
    }
}
