using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moneta.Core;
using Moneta.Infrastructure.Storage;
using Moneta.UpdateHost;
using Moneta.Updates;

namespace Moneta.Tests;

[TestClass]
public sealed class Mission56UpdatesAndMigrationsTests
{
    private static readonly Currency Eur = new CurrencyRegistry().Get("EUR");
    private const string SynthPassword = "M56!Synth-Migration-Password#2026";

    private static string TempDir(string prefix = "MonetaM56-")
    {
        var dir = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // -------------------------------------------------------------------------
    // Section 4: Update channel & version transition matrix (AUD-018)
    // -------------------------------------------------------------------------

    [DataTestMethod]
    [DataRow("0.8.2", "0.9.0", true,  UpdateTrack.Prerelease, true)]  // Alpha -> Beta
    [DataRow("0.8.2", "1.0.0", false, UpdateTrack.Prerelease, true)]  // Alpha -> Stable (AUD-018)
    [DataRow("0.9.0", "0.9.1", true,  UpdateTrack.Prerelease, true)]  // Beta -> Beta
    [DataRow("0.9.0", "1.0.0", false, UpdateTrack.Prerelease, true)]  // Beta -> Stable (AUD-018)
    [DataRow("0.9.0", "0.9.1", true,  UpdateTrack.Stable,     false)] // Beta on Stable track ignores Beta
    [DataRow("0.9.0", "1.0.0", false, UpdateTrack.Stable,     true)]  // Beta on Stable track takes Stable
    [DataRow("1.0.0", "1.0.1", false, UpdateTrack.Stable,     true)]  // Stable -> Stable
    [DataRow("1.0.0", "1.1.0", true,  UpdateTrack.Stable,     false)] // Stable ignores prerelease by default
    [DataRow("1.0.0", "1.1.0", true,  UpdateTrack.Prerelease, true)]  // Stable opt-in takes prerelease
    [DataRow("0.9.0", "0.8.2", true,  UpdateTrack.Prerelease, false)] // Downgrade refused
    [DataRow("1.0.0", "0.9.9", false, UpdateTrack.Stable,     false)] // Downgrade refused
    [DataRow("1.0.0", "1.0.0", false, UpdateTrack.Stable,     false)] // Same version refused
    [DataRow("0.9.0", "0.9.0", true,  UpdateTrack.Prerelease, false)] // Same version refused
    public async Task ChannelTransitionMatrix_MatchesDocumentedPolicy(
        string installedText, string candidateText, bool prerelease, UpdateTrack track, bool shouldOffer)
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var channel = new UpdateChannel(false, signer.ExportSubjectPublicKeyInfo());
        var manifest = Manifest(candidateText, "Notes");
        var envelope = Pack(manifest, signer);
        using var client = new UpdateClient(channel, new Handler(req =>
            IsIndex(req) ? Index(Release("v" + candidateText, prerelease)) : Reply(envelope)));

        var offer = await client.CheckAsync(Version.Parse(installedText), default, track);

        Assert.AreEqual(shouldOffer, offer is not null,
            $"Transition {installedText} -> {candidateText} (prerelease={prerelease}, track={track})");
        if (shouldOffer) Assert.AreEqual(candidateText, offer!.Manifest.Version);
    }

    [TestMethod]
    public void DefaultUpdateTrack_UsesPrereleaseBefore1_0_AndStableFrom1_0()
    {
        Assert.AreEqual(UpdateTrack.Prerelease, UpdateChannel.DefaultTrackFor(new Version(0, 8, 2)));
        Assert.AreEqual(UpdateTrack.Prerelease, UpdateChannel.DefaultTrackFor(new Version(0, 9, 0)));
        Assert.AreEqual(UpdateTrack.Stable, UpdateChannel.DefaultTrackFor(new Version(1, 0, 0)));
        Assert.AreEqual(UpdateTrack.Stable, UpdateChannel.DefaultTrackFor(new Version(1, 2, 3)));
    }

    [TestMethod]
    public void CatalogFormat1_RemainsStrictlyCompatibleWithExisting08xClients()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var manifest = Manifest("0.9.0", "## English\nBeta.\n\n---\n\n## Français\nBêta.");
        var payload = JsonSerializer.SerializeToUtf8Bytes(manifest, UpdateJson.Default.UpdateManifest);
        using var doc = JsonDocument.Parse(payload);
        var allowedKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "format", "version", "architecture", "installer", "size", "sha256", "releaseNotes"
        };
        foreach (var prop in doc.RootElement.EnumerateObject())
            Assert.IsTrue(allowedKeys.Contains(prop.Name), $"Unexpected unmapped field '{prop.Name}' would break 0.8.0-0.8.2 clients.");
        Assert.AreEqual(1, doc.RootElement.GetProperty("format").GetInt32());
    }

    // -------------------------------------------------------------------------
    // Section 4: Network retry, disk space, interrupted download & stale sweep
    // -------------------------------------------------------------------------

    [TestMethod]
    public async Task TransientHttp503OnIndexAndCatalog_RetriesOnceAndSucceeds()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var channel = new UpdateChannel(false, signer.ExportSubjectPublicKeyInfo());
        var manifest = Manifest("1.0.0", "Stable");
        var envelope = Pack(manifest, signer);
        var indexCalls = 0;
        var catalogCalls = 0;
        using var client = new UpdateClient(channel, new Handler(req =>
        {
            if (IsIndex(req))
                return ++indexCalls == 1 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Index(Release("v1.0.0", prerelease: false));
            return ++catalogCalls == 1 ? new HttpResponseMessage(HttpStatusCode.BadGateway) : Reply(envelope);
        }))
        {
            RetryDelay = TimeSpan.Zero
        };

        var offer = await client.CheckAsync(new Version(0, 9, 0), default);
        Assert.IsNotNull(offer);
        Assert.AreEqual("1.0.0", offer.Manifest.Version);
        Assert.AreEqual(2, indexCalls);
        Assert.AreEqual(2, catalogCalls);
    }

    [TestMethod]
    public async Task InsufficientDiskSpace_RejectsDownloadBeforeCreatingStage()
    {
        var stagingRoot = TempDir("MonetaM56NoSpace-");
        try
        {
            using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var channel = new UpdateChannel(false, signer.ExportSubjectPublicKeyInfo());
            var payload = new byte[] { 1, 2, 3, 4 };
            var manifest = Manifest("0.9.0", "Notes") with
            {
                Size = payload.Length,
                Sha256 = Convert.ToHexString(SHA256.HashData(payload))
            };
            var offer = new UpdateOffer(manifest, Pack(manifest, signer));
            var handlerCalls = 0;
            using var client = new UpdateClient(channel, new Handler(_ => { handlerCalls++; return Reply(payload); }))
            {
                StagingRootOverride = stagingRoot,
                FreeSpaceProbe = _ => UpdateClient.DiskSpaceMarginBytes - 1
            };

            await Assert.ThrowsExceptionAsync<IOException>(() =>
                client.DownloadAsync(offer, new Version(0, 8, 2), null, default));
            Assert.AreEqual(0, handlerCalls, "No HTTP download should start when disk space is insufficient.");
            Assert.AreEqual(0, Directory.GetDirectories(stagingRoot).Length);
        }
        finally { Directory.Delete(stagingRoot, recursive: true); }
    }

    [TestMethod]
    public async Task InterruptedDownload_CleansStage_AndRetryCanProceed()
    {
        var stagingRoot = TempDir("MonetaM56Retry-");
        try
        {
            using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var channel = new UpdateChannel(false, signer.ExportSubjectPublicKeyInfo());
            var payload = new byte[] { 10, 20, 30, 40, 50 };
            var manifest = Manifest("0.9.0", "Notes") with
            {
                Size = payload.Length,
                Sha256 = Convert.ToHexString(SHA256.HashData(payload))
            };
            var offer = new UpdateOffer(manifest, Pack(manifest, signer));
            var attempt = 0;
            using var client = new UpdateClient(channel, new Handler(_ =>
            {
                if (++attempt == 1)
                {
                    var partial = new ByteArrayContent(payload[..2]);
                    partial.Headers.ContentLength = payload.Length;
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = partial };
                }
                return Reply(payload);
            }))
            {
                StagingRootOverride = stagingRoot,
                RetryDelay = TimeSpan.Zero,
                FreeSpaceProbe = _ => 1024L * 1024 * 1024
            };

            // First attempt: truncated installer -> InvalidDataException + stage cleaned
            await Assert.ThrowsExceptionAsync<InvalidDataException>(() =>
                client.DownloadAsync(offer, new Version(0, 8, 2), null, default));
            Assert.AreEqual(0, Directory.GetDirectories(stagingRoot).Length, "Failed attempt must leave zero leftover stage dirs.");

            // Second attempt: reaches full download and fails only on synthetic non-PE VersionInfo
            await Assert.ThrowsExceptionAsync<InvalidDataException>(() =>
                client.DownloadAsync(offer, new Version(0, 8, 2), null, default));
            Assert.AreEqual(2, attempt);
            Assert.AreEqual(0, Directory.GetDirectories(stagingRoot).Length);
        }
        finally { Directory.Delete(stagingRoot, recursive: true); }
    }

    [TestMethod]
    public void UpdateStage_SweepStale_RemovesOldOnly_AndProtectsActiveAndNonGuidDirs()
    {
        var root = TempDir("MonetaM56Sweep-");
        try
        {
            var now = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
            var oldId = Guid.NewGuid();
            var activeId = Guid.NewGuid();
            var freshId = Guid.NewGuid();
            var oldStage = new UpdateStage(oldId, root);
            var activeStage = new UpdateStage(activeId, root);
            var freshStage = new UpdateStage(freshId, root);
            var foreignDir = Path.Combine(root, "keep-me");

            foreach (var s in new[] { oldStage, activeStage, freshStage })
            {
                Directory.CreateDirectory(s.Directory);
                File.WriteAllText(s.InstallerLog, "log");
                File.WriteAllText(s.Detail, "detail");
            }
            Directory.CreateDirectory(foreignDir);

            var oldTime = now.AddDays(-10).UtcDateTime;
            foreach (var s in new[] { oldStage, activeStage })
            {
                foreach (var f in Directory.GetFiles(s.Directory)) File.SetLastWriteTimeUtc(f, oldTime);
                Directory.SetLastWriteTimeUtc(s.Directory, oldTime);
            }
            Directory.SetLastWriteTimeUtc(foreignDir, oldTime);

            var removed = UpdateStage.SweepStale(root, TimeSpan.FromDays(7), excludeId: activeId, utcNow: now);

            Assert.AreEqual(1, removed);
            Assert.IsFalse(Directory.Exists(oldStage.Directory));
            Assert.IsTrue(Directory.Exists(activeStage.Directory), "Active --update-result stage must never be deleted.");
            Assert.IsTrue(Directory.Exists(freshStage.Directory), "Recent stage must be kept.");
            Assert.IsTrue(Directory.Exists(foreignDir), "Non-GUID directories must never be deleted.");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    // -------------------------------------------------------------------------
    // Section 5 & 7: Moneta.UpdateHost support & non-sensitive diagnostics
    // -------------------------------------------------------------------------

    [TestMethod]
    public void UpdateHostSupport_ValidatesArgs_BuildsSilentArgsWithLog_AndDiagnostics()
    {
        var id = Guid.NewGuid();
        Assert.IsTrue(UpdateHostSupport.TryParseArgs([id.ToString("N"), "1234", "639000000000000000"], out var req));
        Assert.AreEqual(id, req.Id);
        Assert.AreEqual(1234, req.ParentPid);
        Assert.IsFalse(UpdateHostSupport.TryParseArgs(["bad"], out _));
        Assert.IsFalse(UpdateHostSupport.TryParseArgs(["not-a-guid", "1234", "1"], out _));
        Assert.IsFalse(UpdateHostSupport.TryParseArgs([id.ToString("N"), "0", "1"], out _));
        Assert.IsFalse(UpdateHostSupport.TryParseArgs([id.ToString("N"), "12", "abc"], out _));

        var root = TempDir("MonetaM56Host-");
        try
        {
            var stage = new UpdateStage(id, root);
            Directory.CreateDirectory(stage.Directory);
            File.WriteAllBytes(stage.Started, []);
            File.WriteAllBytes(stage.Ready, []);
            File.WriteAllText(stage.InstallerLog, "synthetic log");

            var installerArgs = UpdateHostSupport.BuildInstallerArguments(stage);
            CollectionAssert.Contains(installerArgs, "/SP-");
            CollectionAssert.Contains(installerArgs, "/SILENT");
            CollectionAssert.Contains(installerArgs, "/NORESTART");
            CollectionAssert.Contains(installerArgs, "/SUPPRESSMSGBOXES");
            CollectionAssert.Contains(installerArgs, "/RESTARTEXITCODE=3010");
            CollectionAssert.Contains(installerArgs, $"/LOG={stage.InstallerLog}");

            var diag = UpdateHostSupport.BuildDiagnostics("installer-timeout", stage, 4321, 600_123, zoneId: 3, sessionId: 1, hostPid: 9876);
            Assert.IsTrue(diag.Length <= UpdateHostSupport.MaximumDetailLength);
            StringAssert.Contains(diag, "installer-timeout");
            StringAssert.Contains(diag, "hp=9876");
            StringAssert.Contains(diag, "pp=4321");
            StringAssert.Contains(diag, "s=1");
            StringAssert.Contains(diag, "ms=600123");
            StringAssert.Contains(diag, "m=SR-L");
            StringAssert.Contains(diag, "z=3");

            if (OperatingSystem.IsWindows())
            {
                File.WriteAllBytes(stage.Installer, [1, 2, 3]);
                File.WriteAllText(stage.Installer + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
                Assert.AreEqual(3, UpdateHostSupport.ReadZoneId(stage.Installer));
                // Must NEVER remove Zone.Identifier!
                Assert.IsTrue(File.Exists(stage.Installer + ":Zone.Identifier"));
            }

            UpdateHostSupport.WriteMarker(stage.Result, "failed");
            Assert.AreEqual("failed", File.ReadAllText(stage.Result));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    // -------------------------------------------------------------------------
    // Section 8: Release notes resolution edge cases
    // -------------------------------------------------------------------------

    [TestMethod]
    public void ReleaseNotesResolution_CoversEnglishOnly_Bilingual_Fallback_Unicode_AndMarkdown()
    {
        var enOnly = Manifest("0.9.0", "### Highlights\n- Unicode: 日本語 / Привет / €123\n- **Bold** item");
        var (n1, fb1) = enOnly.ResolveReleaseNotes(System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
        Assert.IsFalse(fb1);
        StringAssert.Contains(n1, "日本語");
        StringAssert.Contains(n1, "Привет");

        var bilingual = Manifest("0.9.0", "## English\nEnglish notes.\n\n---\n\n## Français\nNotes françaises.");
        var (enText, enFb) = bilingual.ResolveReleaseNotes(System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        var (frText, frFb) = bilingual.ResolveReleaseNotes(System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
        var (deText, deFb) = bilingual.ResolveReleaseNotes(System.Globalization.CultureInfo.GetCultureInfo("de-DE"));
        Assert.IsFalse(enFb);
        StringAssert.Contains(enText, "English notes.");
        Assert.IsFalse(frFb);
        StringAssert.Contains(frText, "Notes françaises.");
        Assert.IsTrue(deFb);
        StringAssert.Contains(deText, "English notes.");

        var longNotes = Manifest("0.9.0", "## English\n" + string.Join('\n', Enumerable.Range(1, 120).Select(i => $"- Change {i}")) + "\n\n---\n\n## Français\n- Changement unique");
        var (longEn, _) = longNotes.ResolveReleaseNotes(System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        StringAssert.Contains(longEn, "Change 120");
        Assert.IsFalse(longEn.Contains("Changement unique", StringComparison.Ordinal));
    }

    // -------------------------------------------------------------------------
    // Section 9: Historical schema migration matrix (AUD-010)
    // Synthetic SQLite databases reconstructed via MonetaFile.SchemaSql(version)
    // (NOT binaries produced by archived historical executables).
    // -------------------------------------------------------------------------

    [DataTestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(4)]
    [DataRow(5)]
    [DataRow(6)]
    [DataRow(7)]
    [DataRow(8)]
    [DataRow(9)]
    [DataRow(10)]
    [DataRow(11)]
    [DataRow(12)]
    [DataRow(13)]
    [DataRow(14)]
    public void SyntheticLegacySchema_MigratesCleanlyToV14_PreservingSourceAndBalances(int sourceSchema)
    {
        var dir = TempDir($"MonetaM56MigV{sourceSchema}-");
        try
        {
            var src = Path.Combine(dir, $"synthetic-v{sourceSchema}.moneta");
            var preBak = Path.Combine(dir, $"pre-v{sourceSchema}.moneta");
            var dst = Path.Combine(dir, $"migrated-from-v{sourceSchema}.moneta");
            var stamp = new DateTimeOffset(2026, 3, 1, 8, 30, 0, TimeSpan.Zero);
            var acc = new Account(Guid.NewGuid(), "Principal", Eur, 1500.75m) { CreatedUtc = stamp, ModifiedUtc = stamp };
            var rows = sourceSchema >= 3
                ? new[]
                {
                    new Transaction(Guid.NewGuid(), acc.Id, new(2026, 3, 5), "Salaire",
                        new Payee(""), new Category(""), 2000m, Eur,
                        TransactionDirection.Credit, ReconciliationStatus.Unmarked, "Synth")
                    { CreatedUtc = stamp, ModifiedUtc = stamp, Revision = 1 },
                    new Transaction(Guid.NewGuid(), acc.Id, new(2026, 3, 6), "Courses",
                        new Payee(""), new Category(""), 125.25m, Eur,
                        TransactionDirection.Debit, ReconciliationStatus.Unmarked, "Synth")
                    { CreatedUtc = stamp, ModifiedUtc = stamp, Revision = 1 }
                }
                : Array.Empty<Transaction>();
            var doc = new FinancialDocument(Guid.NewGuid(), $"SynthV{sourceSchema}", stamp, stamp, [Eur], [acc])
            {
                SchemaVersion = sourceSchema,
                SelectedAccountId = acc.Id,
                OperationCount = rows.Length
            };

            BackupRestoreTests.BuildLegacy(src, doc, version: sourceSchema, rows: rows);
            var hashBefore = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(src)));

            var openErr = Assert.ThrowsException<DocumentException>(() => MonetaFile.Open(src));
            Assert.AreEqual(DocumentError.MigrationRequired, openErr.Error);

            using (var migrated = MonetaBackup.Migrate(src, dst, preBak))
            {
                Assert.AreEqual(MonetaFile.CurrentSchemaVersion, migrated.Snapshot.SchemaVersion);
                Assert.AreEqual(15, migrated.Snapshot.SchemaVersion);
                Assert.AreEqual(migrated.Snapshot.Id, migrated.Snapshot.BackupFamilyId);
                Assert.AreEqual(1, migrated.Snapshot.Accounts.Count);
                Assert.AreEqual(1500.75m, migrated.Snapshot.Accounts[0].OpeningBalance);
                Assert.AreEqual(rows.Length, migrated.Snapshot.OperationCount);
                if (rows.Length > 0)
                    Assert.AreEqual(3375.50m, migrated.ReadPage(acc, 0, 10, []).AccountBalance);
            }

            // Reopen and verify integrity check passes
            using (var reopened = MonetaFile.Open(dst))
                Assert.AreEqual(MonetaFile.CurrentSchemaVersion, reopened.Snapshot.SchemaVersion);

            Assert.AreEqual(hashBefore, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(src))),
                $"Source schema v{sourceSchema} file must stay byte-for-byte untouched.");
            Assert.IsTrue(File.Exists(preBak));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [DataTestMethod]
    [DataRow(16)]
    [DataRow(99)]
    public void FutureUnknownSchema_IsCleanlyRefused(int futureVersion)
    {
        var dir = TempDir("MonetaM56Future-");
        try
        {
            var path = Path.Combine(dir, $"future-v{futureVersion}.moneta");
            using (var conn = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = $"PRAGMA application_id={MonetaFile.ApplicationId}; PRAGMA user_version={futureVersion}; CREATE TABLE Dummy(x INTEGER);";
                cmd.ExecuteNonQuery();
            }
            var err = Assert.ThrowsException<DocumentException>(() => MonetaFile.Open(path));
            Assert.AreEqual(DocumentError.UnsupportedVersion, err.Error);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [TestMethod]
    public void ProtectedSyntheticV12_MigratesToV14_PreservingAttachmentAndEncryption()
    {
        var dir = TempDir("MonetaM56ProtMig-");
        try
        {
            var plainV12 = Path.Combine(dir, "plain-v12.moneta");
            var protV12 = Path.Combine(dir, "prot-v12.moneta");
            var migrated = Path.Combine(dir, "prot-v14.moneta");
            var stamp = new DateTimeOffset(2026, 2, 1, 9, 0, 0, TimeSpan.Zero);
            var acc = new Account(Guid.NewGuid(), "Protégé", Eur, 800m) { CreatedUtc = stamp, ModifiedUtc = stamp };
            var tx = new Transaction(Guid.NewGuid(), acc.Id, new(2026, 2, 2), "Facture",
                new Payee(""), new Category(""), 40m, Eur,
                TransactionDirection.Debit, ReconciliationStatus.Unmarked, "")
            { CreatedUtc = stamp, ModifiedUtc = stamp, Revision = 1 };
            var doc = new FinancialDocument(Guid.NewGuid(), "SynthProtV12", stamp, stamp, [Eur], [acc])
            {
                SchemaVersion = 12,
                SelectedAccountId = acc.Id,
                OperationCount = 1
            };

            BackupRestoreTests.BuildLegacy(plainV12, doc, version: 12, rows: [tx]);
            // Seal synthetic v12 SQLite bytes directly in a valid MONETASE v1 envelope (AES-256-GCM / PBKDF2 1.2M).
            var rawBytes = File.ReadAllBytes(plainV12);
            using var key = ProtectionKey.Derive(SynthPassword);
            var sealedEnvelope = ProtectedEnvelope.Seal(key, rawBytes);
            File.WriteAllBytes(protV12, sealedEnvelope.Bytes);
            var sourceHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(protV12)));

            var recoveryBak = Path.Combine(dir, "prot-v12-before-mig.moneta");
            using (var upgraded = MonetaFile.MigrateProtectedCopy(protV12, migrated, recoveryBak, SynthPassword))
            {
                Assert.AreEqual(MonetaFile.CurrentSchemaVersion, upgraded.Snapshot.SchemaVersion);
                Assert.AreEqual(760m, upgraded.ReadPage(upgraded.Snapshot.Accounts[0], 0, 10, []).AccountBalance);
            }

            Assert.AreEqual(sourceHash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(protV12))));
            var header = ProtectedEnvelope.ReadHeader(migrated);
            Assert.AreEqual(MonetaFormat.Protected, header.Format);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    private static UpdateManifest Manifest(string version, string notes) =>
        new(1, version, "win-x64", $"Moneta-{version}-win-x64.exe", 40, new string('a', 64), notes);

    private static bool IsIndex(HttpRequestMessage request) => request.RequestUri ==
        new Uri("https://api.github.com/repos/Roman-Cuisset/Moneta/releases?per_page=30");

    private static object Release(string tag, bool prerelease = true, bool draft = false, bool withCatalog = true) => new
    {
        tag_name = tag,
        prerelease,
        draft,
        assets = withCatalog
            ? new[] { new { name = "moneta-update.json", state = "uploaded", browser_download_url = "https://example.invalid/catalog" } }
            : []
    };

    private static HttpResponseMessage Index(params object[] releases) => Reply(JsonSerializer.SerializeToUtf8Bytes(releases));
    private static HttpResponseMessage Reply(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    private static byte[] Pack(UpdateManifest manifest, ECDsa signer)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(manifest, UpdateJson.Default.UpdateManifest);
        var signature = signer.SignData(payload, HashAlgorithmName.SHA256);
        return JsonSerializer.SerializeToUtf8Bytes(new UpdateEnvelope(payload, signature), UpdateJson.Default.UpdateEnvelope);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(handle(request));
        }
    }
}
