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

    internal static void CrashMigration()
    {
        var cases = new (string Mode, string Phase)[]
        {
            ("plain", "before-backup"),
            ("plain", "after-backup"),
            ("plain", "during-migrate"),
            ("plain", "before-swap"),
            ("plain", "during-swap"),
            ("plain", "mid-two-step-swap"),
            ("plain", "after-swap"),
            ("plain", "during-cleanup"),
            ("protected", "before-backup"),
            ("protected", "after-backup"),
            ("protected", "before-swap"),
            ("protected", "during-swap"),
            ("protected", "mid-two-step-swap"),
            ("protected", "after-swap"),
            ("protected", "during-cleanup")
        };

        foreach (var (mode, phase) in cases)
        {
            var dir = Directory.CreateTempSubdirectory("M58-migcrash-").FullName;
            try
            {
                var source = Path.Combine(dir, "source.moneta");
                var passBytes = RandomNumberGenerator.GetBytes(32);
                var key = Convert.ToHexString(passBytes).ToCharArray();

                // Build an authentic v14 SQLite (plain or protected) seed.
                var eur = new CurrencyRegistry().Get("EUR");
                var acc = new Account(Guid.NewGuid(), "Synthetic M58", eur, 500m);
                var doc = FinancialDocument.New("M58 Crash Seed") with { Accounts = [acc], SelectedAccountId = acc.Id };
                using (var created = MonetaFile.Create(source, doc)) { }
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                using (var conn = new Microsoft.Data.Sqlite.SqliteConnection(
                    new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = source, Pooling = false }.ToString()))
                {
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = """
                        DROP INDEX IF EXISTS Attachments_Transaction;
                        ALTER TABLE Transfers DROP COLUMN declared_rate;
                        ALTER TABLE Document DROP COLUMN backup_family_id;
                        UPDATE Document SET schema_version=14, min_reader=14, min_writer=14, creator_version='Moneta-14';
                        UPDATE MigrationHistory SET version=14, migration_id='create-v14', definition='native-accounts-v14' WHERE from_version=0;
                        DELETE FROM MigrationHistory WHERE version=15;
                        PRAGMA user_version=14;
                        PRAGMA wal_checkpoint(TRUNCATE);
                        PRAGMA journal_mode=DELETE;
                        """;
                    cmd.ExecuteNonQuery();
                }
                if (mode == "protected")
                {
                    var v14PlainBytes = File.ReadAllBytes(source);
                    using var pk = ProtectionKey.Derive(key);
                    File.WriteAllBytes(source, ProtectedEnvelope.Seal(pk, v14PlainBytes).Bytes);
                }

                var beforeHash = Hash(source);
                var info = new ProcessStartInfo(Environment.ProcessPath!)
                {
                    WorkingDirectory = dir, CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true
                };
                info.ArgumentList.Add("interrupt-migration");
                info.ArgumentList.Add(mode);
                info.ArgumentList.Add(phase);
                using var worker = Process.Start(info)!;
                worker.StandardInput.BaseStream.Write(passBytes);
                worker.StandardInput.Close();
                if (!worker.WaitForExit(60000)) { worker.Kill(); worker.WaitForExit(); }
                Require(worker.ExitCode == 42);

                var report = MigrationRecovery.Inspect(source);
                if (phase is "before-backup" or "after-backup" or "during-migrate")
                {
                    Require(report.Status == RecoveryStatus.CleanableBeforeSwap);
                    Require(Hash(source) == beforeHash);
                    var exec = MigrationRecovery.Execute(source, report.RecommendedAction);
                    Require(exec.Succeeded && MigrationRecovery.Inspect(source).Status == RecoveryStatus.None);
                    Require(Hash(source) == beforeHash);
                }
                else if (phase is "before-swap" or "during-swap")
                {
                    Require(report.Status == RecoveryStatus.InterruptedBeforeSwapWithVerifiedTemp);
                    Require(Hash(source) == beforeHash);
                    var exec = MigrationRecovery.Execute(source, report.RecommendedAction);
                    Require(exec.Succeeded && MigrationRecovery.Inspect(source).Status == RecoveryStatus.None);
                    Require(Hash(source) == beforeHash);
                }
                else if (phase == "mid-two-step-swap")
                {
                    Require(report.Status == RecoveryStatus.InterruptedDuringSwapTargetMissing);
                    Require(!File.Exists(source));
                    var exec = MigrationRecovery.Execute(source, RecoveryActionKind.RestoreOriginalFromSwapBackup);
                    Require(exec.Succeeded && MigrationRecovery.Inspect(source).Status == RecoveryStatus.None);
                    Require(Hash(source) == beforeHash);
                }
                else if (phase == "after-swap")
                {
                    Require(report.Status == RecoveryStatus.FinalizableAfterSwap);
                    var exec = MigrationRecovery.Execute(source, RecoveryActionKind.FinalizeMigratedFile,
                        mode == "protected" ? key : ReadOnlySpan<char>.Empty);
                    Require(exec.Succeeded && MigrationRecovery.Inspect(source).Status == RecoveryStatus.None);
                    using var check = mode == "protected" ? MonetaFile.OpenProtected(source, key) : MonetaFile.Open(source);
                    Require(check.Snapshot.SchemaVersion == 15 && check.Snapshot.Name == "M58 Crash Seed");
                }
                else if (phase == "during-cleanup")
                {
                    Require(report.Status == RecoveryStatus.FinalizableCleanup);
                    var exec = MigrationRecovery.Execute(source, RecoveryActionKind.FinalizeMigratedFile,
                        mode == "protected" ? key : ReadOnlySpan<char>.Empty);
                    Require(exec.Succeeded && MigrationRecovery.Inspect(source).Status == RecoveryStatus.None);
                    using var check = mode == "protected" ? MonetaFile.OpenProtected(source, key) : MonetaFile.Open(source);
                    Require(check.Snapshot.SchemaVersion == 15 && check.Snapshot.Name == "M58 Crash Seed");
                }
                Console.WriteLine($"crash-migration {mode}/{phase}: exited 42, detected {report.Status}, recovered cleanly");
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                Directory.Delete(dir, true);
            }
        }
    }

    internal static void InterruptMigration(string mode, string phase)
    {
        if (!Console.IsInputRedirected || !new DirectoryInfo(Environment.CurrentDirectory).Name.StartsWith("M58-migcrash-"))
            throw new InvalidOperationException();
        var passBytes = new byte[32];
        Console.OpenStandardInput().ReadExactly(passBytes);
        var key = Convert.ToHexString(passBytes).ToCharArray();
        var policy = new BackupPolicy { Enabled = true, DirectoryPath = Path.Combine(Environment.CurrentDirectory, "backups") };

        if (phase == "mid-two-step-swap")
            InPlaceMigration.ReplaceFileOverride.Value = (_, _, _) => false;
        InPlaceMigration.MigrationProbe.Value = p => { if (p == phase) Environment.Exit(42); };

        if (mode == "protected")
            InPlaceMigration.MigrateProtectedInPlace("source.moneta", key, policy);
        else
            InPlaceMigration.MigratePlainInPlace("source.moneta", policy);
        throw new InvalidOperationException();
    }
}
