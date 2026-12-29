using System.IO;
using System.Text.Json;
using Moneta.Core;
using Moneta.Core.Presentation;
using Moneta.Core.Imports;
using Moneta.Infrastructure.Storage;
using Moneta.Localization;

namespace Moneta.App;

/// <summary>Local presentation preferences only; never contains accounts, balances or rates.</summary>
public sealed record CategoryFilterPreference(bool All, IReadOnlyList<Guid> Ids);

public sealed record SavedLedgerFilter(Guid Id, string Name, LedgerSearchCriteria Criteria);

public sealed record ChartTemplate(Guid Id, string Name, ReportCriteria Criteria, ReportComparisonMode Comparison, int Plot);

public sealed record RegisterColumnPreference(string Key, bool Visible, double Width, string Unit, int DisplayIndex);

public sealed record CheckNumberingPreference(bool Enabled, int StartNumber, string PaymentMethod);

public sealed record ProtectedMetadataScrubReport(
    int RegisterLayoutsRemoved,
    int RegisterExtraColumnsRemoved,
    int ReportCategoryFiltersRemoved,
    int SavedLedgerFiltersRemoved,
    int ChartTemplatesRemoved,
    int CheckNumberingRemoved,
    int BankImportProfileReferencesRemoved)
{
    public int TotalRemoved =>
        RegisterLayoutsRemoved +
        RegisterExtraColumnsRemoved +
        ReportCategoryFiltersRemoved +
        SavedLedgerFiltersRemoved +
        ChartTemplatesRemoved +
        CheckNumberingRemoved +
        BankImportProfileReferencesRemoved;
}

public sealed record LocalSettings
{
    public string Theme { get; init; } = "Light";
    public string Language { get; init; } = L.French;
    public string RegionalFormat { get; init; } = L.AutoRegionalFormat;
    public bool CompactRegister { get; init; }
    public bool SignedRegisterAmount { get; init; }
    public bool RegisterNewestFirst { get; init; }
    public bool CheckUpdatesAtStartup { get; init; } = true;
    public bool RefreshRatesAtStartup { get; init; } = true;
    // True once the user confirmed the checkbox in Options. Legacy files with a stored false
    // cannot distinguish the old default from a deliberate opt-out, so they stay untouched.
    public bool RefreshRatesAtStartupChosen { get; init; }
    public string RateSource { get; init; } = "NBRB";
    public IReadOnlyList<string> ActiveCurrencyCodes { get; init; } = CurrencyCatalog.DefaultCodes;
    public Dictionary<string, RatePairPreference> RatePairs { get; init; } = new(StringComparer.Ordinal);
    public IReadOnlyList<string> DisabledRateProviders { get; init; } = [];
    public IReadOnlyList<BankImportProfile> BankImportProfiles { get; init; } = [];
    public BackupPolicy Backups { get; init; } = new();
    public int AutoLockMinutes { get; init; } = 10;
    public double? WindowLeft { get; init; }
    public double? WindowTop { get; init; }
    public double? WindowWidth { get; init; }
    public double? WindowHeight { get; init; }
    public bool WindowMaximized { get; init; }
    // Display preferences only, keyed by financial document identity; never part of the .moneta file.
    public Dictionary<string, CategoryFilterPreference> ReportCategoryFilters { get; init; } = new();
    public Dictionary<string, IReadOnlyList<SavedLedgerFilter>> SavedLedgerFilters { get; init; } = new();
    public Dictionary<string, IReadOnlyList<ChartTemplate>> ChartTemplates { get; init; } = new();
    public Dictionary<string, IReadOnlyList<RegisterColumnPreference>> RegisterLayouts { get; init; } = new();
    public Dictionary<string, IReadOnlyList<Guid>> RegisterExtraColumns { get; init; } = new();
    public Dictionary<string, CheckNumberingPreference> CheckNumbering { get; init; } = new();
}

public sealed class SettingsException : Exception
{
    public SettingsException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

/// <summary>Versioned, atomic storage independent of WPF and of financial data.</summary>
public sealed class SettingsStore
{
    private const int SchemaVersion = 8;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private bool _loaded;
    private SettingsException? _loadFailure;

    public SettingsStore(string? filePath = null)
    {
        FilePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Moneta", "settings.json");
    }

    public string FilePath { get; }
    public LocalSettings Current { get; private set; } = new();
    public string? LoadError => _loadFailure?.Message;

    /// <summary>
    /// Removes only plaintext metadata entries associated with a specific protected document ID
    /// (and any bank import reference rules targeting its catalog IDs), preserving all unrelated
    /// plain-document settings and global user preferences.
    /// </summary>
    public static LocalSettings ScrubProtectedDocumentMetadata(
        LocalSettings settings,
        Guid documentId,
        IReadOnlySet<Guid>? catalogIds,
        out ProtectedMetadataScrubReport report)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (documentId == Guid.Empty)
        {
            report = new ProtectedMetadataScrubReport(0, 0, 0, 0, 0, 0, 0);
            return settings;
        }

        var docKey = documentId.ToString("D");
        var checkPrefix = docKey + "|";

        static (Dictionary<string, TValue> Next, int Removed) ScrubByExactKey<TValue>(
            Dictionary<string, TValue> source, string targetKey)
        {
            var removed = 0;
            foreach (var k in source.Keys)
            {
                if (string.Equals(k, targetKey, StringComparison.OrdinalIgnoreCase))
                    removed++;
            }
            if (removed == 0) return (source, 0);
            var next = new Dictionary<string, TValue>(source.Count - removed);
            foreach (var (k, v) in source)
            {
                if (!string.Equals(k, targetKey, StringComparison.OrdinalIgnoreCase))
                    next[k] = v;
            }
            return (next, removed);
        }

        var (layouts, layoutsRemoved) = ScrubByExactKey(settings.RegisterLayouts, docKey);
        var (extraCols, extraColsRemoved) = ScrubByExactKey(settings.RegisterExtraColumns, docKey);
        var (catFilters, catFiltersRemoved) = ScrubByExactKey(settings.ReportCategoryFilters, docKey);
        var (savedFilters, savedFiltersRemoved) = ScrubByExactKey(settings.SavedLedgerFilters, docKey);
        var (chartTemplates, chartTemplatesRemoved) = ScrubByExactKey(settings.ChartTemplates, docKey);

        var checkRemoved = 0;
        foreach (var k in settings.CheckNumbering.Keys)
        {
            if (k.StartsWith(checkPrefix, StringComparison.OrdinalIgnoreCase))
                checkRemoved++;
        }
        var checkNumbering = settings.CheckNumbering;
        if (checkRemoved > 0)
        {
            checkNumbering = new Dictionary<string, CheckNumberingPreference>(settings.CheckNumbering.Count - checkRemoved);
            foreach (var (k, v) in settings.CheckNumbering)
            {
                if (!k.StartsWith(checkPrefix, StringComparison.OrdinalIgnoreCase))
                    checkNumbering[k] = v;
            }
        }

        var profileRefsRemoved = 0;
        var profiles = settings.BankImportProfiles;
        if (catalogIds is { Count: > 0 } && settings.BankImportProfiles.Count > 0)
        {
            List<BankImportProfile>? updatedProfiles = null;
            for (var i = 0; i < settings.BankImportProfiles.Count; i++)
            {
                var profile = settings.BankImportProfiles[i];
                if (profile.References is not { Count: > 0 } refs) continue;
                var removedHere = refs.Count(r => catalogIds.Contains(r.TargetId));
                if (removedHere == 0) continue;
                profileRefsRemoved += removedHere;
                updatedProfiles ??= [.. settings.BankImportProfiles];
                updatedProfiles[i] = profile with
                {
                    References = refs.Where(r => !catalogIds.Contains(r.TargetId)).ToArray()
                };
            }
            if (updatedProfiles is not null)
                profiles = updatedProfiles;
        }

        report = new ProtectedMetadataScrubReport(
            layoutsRemoved,
            extraColsRemoved,
            catFiltersRemoved,
            savedFiltersRemoved,
            chartTemplatesRemoved,
            checkRemoved,
            profileRefsRemoved);

        if (report.TotalRemoved == 0)
            return settings;

        return settings with
        {
            RegisterLayouts = layouts,
            RegisterExtraColumns = extraCols,
            ReportCategoryFilters = catFilters,
            SavedLedgerFilters = savedFilters,
            ChartTemplates = chartTemplates,
            CheckNumbering = checkNumbering,
            BankImportProfiles = profiles
        };
    }

    public void Load()
    {
        _loaded = true;
        _loadFailure = null;
        Current = new LocalSettings();
        try
        {
            Current = ReadSettings(FilePath);
        }
        catch (FileNotFoundException)
        {
            // First launch: detect Windows UI language if supported, keeping defaults in memory until an explicit save.
            Current = new LocalSettings { Language = L.DetectSystemLanguage() };
        }
        catch (DirectoryNotFoundException)
        {
            // The local preferences directory is created only when saving.
            Current = new LocalSettings { Language = L.DetectSystemLanguage() };
        }
        catch (Exception ex) when (ex is JsonException or SettingsException or IOException or UnauthorizedAccessException)
        {
            _loadFailure = new SettingsException(
                L.Format("SettingsStore.CouldNotLoadPreferences0File1", (ex.Message), (FilePath))
                + L.Get("SettingsStore.DefaultValuesAreUsedForThisSessionNo")
                + L.Get("SettingsStore.CorrectOrMoveTheFileThenRestartMoneta"), ex);
            throw _loadFailure;
        }
    }

    public void Save(LocalSettings settings)
    {
        if (!_loaded)
        {
            Load();
        }

        if (_loadFailure is not null)
        {
            throw new SettingsException(
                L.Get("SettingsStore.SaveBlockedToPreserveTheUnloadedPreferenceFile") + _loadFailure.Message,
                _loadFailure);
        }

        Validate(settings);
        string? temporaryPath = null;
        try
        {
            var fullPath = Path.GetFullPath(FilePath);
            var directory = Path.GetDirectoryName(fullPath)!;
            Directory.CreateDirectory(directory);
            temporaryPath = Path.Combine(directory, $".settings-{Guid.NewGuid():N}.tmp");
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write,
                       FileShare.None, 4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(stream, new SettingsDocument
                {
                    SchemaVersion = SchemaVersion,
                    Theme = settings.Theme,
                    Language = settings.Language,
                    RegionalFormat = settings.RegionalFormat,
                    CompactRegister = settings.CompactRegister,
                    SignedRegisterAmount = settings.SignedRegisterAmount,
                    RegisterNewestFirst = settings.RegisterNewestFirst,
                    CheckUpdatesAtStartup = settings.CheckUpdatesAtStartup,
                    RefreshRatesAtStartup = settings.RefreshRatesAtStartup,
                    RefreshRatesAtStartupChosen = settings.RefreshRatesAtStartupChosen,
                    RateSource = settings.RateSource,
                    ActiveCurrencyCodes = settings.ActiveCurrencyCodes,
                    RatePairs = settings.RatePairs,
                    DisabledRateProviders = settings.DisabledRateProviders,
                    BankImportProfiles = settings.BankImportProfiles,
                    Backups = settings.Backups,
                    AutoLockMinutes = settings.AutoLockMinutes,
                    WindowLeft = settings.WindowLeft,
                    WindowTop = settings.WindowTop,
                    WindowWidth = settings.WindowWidth,
                    WindowHeight = settings.WindowHeight,
                    WindowMaximized = settings.WindowMaximized,
                    ReportCategoryFilters = settings.ReportCategoryFilters,
                    SavedLedgerFilters = settings.SavedLedgerFilters,
                    ChartTemplates = settings.ChartTemplates,
                    RegisterLayouts = settings.RegisterLayouts,
                    RegisterExtraColumns = settings.RegisterExtraColumns,
                    CheckNumbering = settings.CheckNumbering
                }, JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(fullPath))
            {
                // A file edited since startup must not be silently replaced if it is invalid.
                _ = ReadSettings(fullPath);
                // Same-directory atomic rename; no unnecessary ACL/metadata merge by ReplaceFile.
                File.Move(temporaryPath, fullPath, overwrite: true);
            }
            else
            {
                File.Move(temporaryPath, fullPath);
            }

            temporaryPath = null;
            Current = settings;
        }
        catch (Exception ex) when (ex is JsonException or SettingsException or IOException or UnauthorizedAccessException
                                   or ArgumentException or NotSupportedException)
        {
            throw new SettingsException(
                L.Format("SettingsStore.PreferencesWereNotSaved0File1", (ex.Message), (FilePath)), ex);
        }
        finally
        {
            if (temporaryPath is not null)
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Preserve the original save error; an uncommitted temporary file is not loaded.
                }
            }
        }
    }

    private static LocalSettings ReadSettings(string path)
    {
        using var stream = File.OpenRead(path);
        var document = JsonSerializer.Deserialize<SettingsDocument>(stream, JsonOptions)
            ?? throw new JsonException(L.Get("SettingsStore.TheDocumentIsEmpty"));
        if (document.SchemaVersion is < 1 or > SchemaVersion)
        {
            throw new SettingsException(
                L.Format("SettingsStore.The0VersionOfThePreferencesFileIs", (document.SchemaVersion)));
        }

        var hasWindow = TryReadWindow(document, out var left, out var top, out var width, out var height);
        var settings = new LocalSettings
        {
            Theme = document.Theme,
            Language = L.ResolveLanguage(document.Language),
            RegionalFormat = L.ResolveRegionalFormat(document.RegionalFormat),
            CompactRegister = document.CompactRegister,
            SignedRegisterAmount = document.SignedRegisterAmount,
            RegisterNewestFirst = document.RegisterNewestFirst,
            CheckUpdatesAtStartup = document.CheckUpdatesAtStartup,
            RefreshRatesAtStartup = document.RefreshRatesAtStartup ?? true,
            RefreshRatesAtStartupChosen = document.SchemaVersion >= 5
                ? document.RefreshRatesAtStartupChosen
                : document.RefreshRatesAtStartup is not null,
            RateSource = document.SchemaVersion == 1 ? "NBRB" : document.RateSource
                ?? throw new SettingsException(L.Get("SettingsStore.TheRateProviderIsAbsentFromPreferences")),
            ActiveCurrencyCodes = document.ActiveCurrencyCodes ?? CurrencyCatalog.DefaultCodes,
            RatePairs = document.RatePairs ?? new(StringComparer.Ordinal),
            DisabledRateProviders = document.DisabledRateProviders ?? [],
            BankImportProfiles = document.BankImportProfiles ?? [],
            Backups = document.SchemaVersion < 3 ? new() : document.Backups
                ?? throw new SettingsException(L.Get("SettingsStore.TheSafeguardPolicyIsAbsentFromThePreferences")),
            AutoLockMinutes = document.SchemaVersion < 8 ? 10 : document.AutoLockMinutes,
            WindowLeft = hasWindow ? left : null,
            WindowTop = hasWindow ? top : null,
            WindowWidth = hasWindow ? width : null,
            WindowHeight = hasWindow ? height : null,
            WindowMaximized = hasWindow && document.WindowMaximized,
            ReportCategoryFilters = document.ReportCategoryFilters ?? new Dictionary<string, CategoryFilterPreference>(),
            SavedLedgerFilters = document.SavedLedgerFilters ?? new Dictionary<string, IReadOnlyList<SavedLedgerFilter>>(),
            ChartTemplates = document.ChartTemplates ?? new(),
            RegisterLayouts = document.RegisterLayouts ?? new Dictionary<string, IReadOnlyList<RegisterColumnPreference>>(),
            RegisterExtraColumns = document.RegisterExtraColumns ?? new(),
            CheckNumbering = document.CheckNumbering ?? new Dictionary<string, CheckNumberingPreference>()
        };
        Validate(settings);
        return settings;
    }

    private static bool TryReadWindow(SettingsDocument document, out double left, out double top, out double width, out double height)
    {
        left = top = width = height = 0;
        if (document.WindowLeft is not { } candidateLeft || document.WindowTop is not { } candidateTop
            || document.WindowWidth is not { } candidateWidth || document.WindowHeight is not { } candidateHeight)
            return false;
        if (!WindowPlacement.IsUsable(candidateLeft, candidateTop, candidateWidth, candidateHeight))
            return false;
        left = candidateLeft;
        top = candidateTop;
        width = candidateWidth;
        height = candidateHeight;
        return true;
    }

    private static void Validate(LocalSettings settings)
    {
        if (settings.Theme is not ("Light" or "Dark"))
        {
            throw new SettingsException(L.Get("SettingsStore.TheThemeMustBeLightOrDark"));
        }
        if (settings.RateSource is not ("NBRB" or "CBR"))
            throw new SettingsException(L.Get("SettingsStore.TheRateProviderMustBeNbrbOrCbr"));
        if (settings.ActiveCurrencyCodes is null ||
            settings.ActiveCurrencyCodes.Count > CurrencyCatalog.All.Count ||
            settings.ActiveCurrencyCodes.Any(code => code is null || !CurrencyCatalog.TryGet(code, out _)) ||
            settings.ActiveCurrencyCodes.Distinct(StringComparer.Ordinal).Count() != settings.ActiveCurrencyCodes.Count)
            throw new SettingsException(L.Get("SettingsStore.UnreadableDisplayPreference"));
        if (!L.IsSupportedLanguage(settings.Language))
            throw new SettingsException(L.Get("Settings.UnsupportedLanguage"));
        if (!L.IsSupportedRegionalFormat(settings.RegionalFormat))
            throw new SettingsException(L.Get("SettingsStore.UnreadableDisplayPreference"));
        if (settings.DisabledRateProviders is null ||
            settings.DisabledRateProviders.Count > RateProviders.All.Count ||
            settings.DisabledRateProviders.Any(id => string.IsNullOrWhiteSpace(id) || !RateProviders.TryGetById(id, out _)) ||
            settings.DisabledRateProviders.Distinct(StringComparer.OrdinalIgnoreCase).Count() != settings.DisabledRateProviders.Count)
            throw new SettingsException(L.Get("SettingsStore.UnreadableDisplayPreference"));
        try
        {
            OfficialRatePolicy.ValidatePreferences(settings.RatePairs);
            if (settings.BankImportProfiles.Count > 100)
                throw new ArgumentException(L.Get("BankImport.ProfileInvalid"));
            var ids = new HashSet<Guid>();
            var names = new HashSet<string>();
            foreach (var profile in settings.BankImportProfiles)
            {
                if (profile is null || profile.Id == Guid.Empty || !ids.Add(profile.Id) || string.IsNullOrWhiteSpace(profile.Name) ||
                    profile.Name.Length > 80 || profile.Name.Any(char.IsControl) || !names.Add(FinancialRules.NameKey(profile.Name)) ||
                    profile.Options is null || (profile.References?.Count ?? 0) > 500)
                    throw new ArgumentException(L.Get("BankImport.ProfileInvalid"));
                profile.Options.Validate();
                var ruleKeys = new HashSet<(ImportReferenceKind, string)>();
                foreach (var rule in profile.References ?? [])
                    if (rule is null || rule.TargetId == Guid.Empty || !Enum.IsDefined(rule.Kind) || string.IsNullOrWhiteSpace(rule.Source) ||
                        rule.Source.Length > 250 || rule.Source.Any(char.IsControl) ||
                        !ruleKeys.Add((rule.Kind, FinancialRules.NameKey(rule.Source))))
                        throw new ArgumentException(L.Get("BankImport.ProfileInvalid"));
            }
        }
        catch (ArgumentException error) { throw new SettingsException(error.Message, error); }
        try { settings.Backups.Validate(); }
        catch (ArgumentException error) { throw new SettingsException(error.Message, error); }
        if (settings.AutoLockMinutes is not (0 or 1 or 5 or 10 or 15 or 30))
            throw new SettingsException(L.Get("SettingsStore.UnreadableDisplayPreference"));
        foreach (var (key, value) in settings.ReportCategoryFilters)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > 80 || value is null || value.Ids is null || value.Ids.Count > 100_000 ||
                value.Ids.Any(id => id == Guid.Empty) || value.Ids.Distinct().Count() != value.Ids.Count)
                throw new SettingsException(L.Get("SettingsStore.UnreadableDisplayPreference"));
        }
        foreach (var (key, list) in settings.SavedLedgerFilters)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > 80 || list is null || list.Count > 500 ||
                list.Any(item => item is null || item.Id == Guid.Empty || string.IsNullOrWhiteSpace(item.Name) ||
                    item.Name.Length > 120 || item.Name.Contains('\0') || item.Criteria is null))
                throw new SettingsException(L.Get("SettingsStore.UnreadableDisplayPreference"));
            foreach (var item in list)
            {
                try { item.Criteria.Validate(); }
                catch (ArgumentException error) { throw new SettingsException(error.Message, error); }
            }
            if (list.Select(item => item.Id).Distinct().Count() != list.Count)
                throw new SettingsException(L.Get("SettingsStore.UnreadableDisplayPreference"));
        }
        foreach (var (key, list) in settings.RegisterLayouts)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > 80 || list is null || list.Count > 64 ||
                list.Any(item => item is null || string.IsNullOrWhiteSpace(item.Key) || item.Key.Length > 40 ||
                    double.IsNaN(item.Width) || double.IsInfinity(item.Width) || item.Width < 0 ||
                    item.Unit is not ("Pixel" or "Auto" or "Star") || item.DisplayIndex is < 0 or > 64))
                throw new SettingsException(L.Get("SettingsStore.UnreadableDisplayPreference"));
        }
        foreach (var (key, list) in settings.ChartTemplates)
        {
            if (!Guid.TryParseExact(key, "D", out var documentId) || documentId == Guid.Empty || list is null || list.Count > 100 ||
                list.Any(item => item is null || item.Id == Guid.Empty || string.IsNullOrWhiteSpace(item.Name) ||
                    item.Name.Length > 120 || item.Name.Any(char.IsControl) || item.Criteria?.Accounts is null ||
                    item.Criteria.Accounts.Count > 1000 || item.Criteria.Provider is not (RateProvider.Cbr or RateProvider.Nbrb) ||
                    !Enum.IsDefined(item.Comparison) || item.Plot is < 0 or > 5) ||
                list.Select(item => item.Id).Distinct().Count() != list.Count ||
                list.Select(item => FinancialRules.NameKey(item.Name)).Distinct().Count() != list.Count)
                throw new SettingsException(L.Get("SettingsStore.UnreadableDisplayPreference"));
            try { foreach (var item in list) item.Criteria.Validate(); }
            catch (ArgumentException error) { throw new SettingsException(error.Message, error); }
        }
        foreach (var (key, ids) in settings.RegisterExtraColumns)
        {
            if (!Guid.TryParseExact(key, "D", out var documentId) || documentId == Guid.Empty || ids is null ||
                ids.Count > ExtraFields.MaxDefinitions || ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Count)
                throw new SettingsException(L.Get("SettingsStore.UnreadableDisplayPreference"));
        }
        foreach (var (key, value) in settings.CheckNumbering)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > 260 || value is null || value.StartNumber is < 1 or > 99_999_999 ||
                value.PaymentMethod is null || value.PaymentMethod.Length > 80 || value.PaymentMethod.Contains('\0'))
                throw new SettingsException(L.Get("SettingsStore.UnreadableDisplayPreference"));
        }
    }

    private sealed class SettingsDocument
    {
        public SettingsDocument()
        {
        }

        public required int SchemaVersion { get; init; }
        public required string Theme { get; init; }
        public string? Language { get; init; }
        public string? RegionalFormat { get; init; }
        public bool CompactRegister { get; init; }
        public bool SignedRegisterAmount { get; init; }
        public bool RegisterNewestFirst { get; init; }
        public required bool CheckUpdatesAtStartup { get; init; }
        public bool? RefreshRatesAtStartup { get; init; }
        public bool RefreshRatesAtStartupChosen { get; init; }
        public string? RateSource { get; init; }
        public IReadOnlyList<string>? ActiveCurrencyCodes { get; init; }
        public Dictionary<string, RatePairPreference>? RatePairs { get; init; }
        public IReadOnlyList<string>? DisabledRateProviders { get; init; }
        public IReadOnlyList<BankImportProfile>? BankImportProfiles { get; init; }
        public BackupPolicy? Backups { get; init; }
        public int AutoLockMinutes { get; init; } = 10;
        public double? WindowLeft { get; init; }
        public double? WindowTop { get; init; }
        public double? WindowWidth { get; init; }
        public double? WindowHeight { get; init; }
        public bool WindowMaximized { get; init; }
        public Dictionary<string, CategoryFilterPreference>? ReportCategoryFilters { get; init; }
        public Dictionary<string, IReadOnlyList<SavedLedgerFilter>>? SavedLedgerFilters { get; init; }
        public Dictionary<string, IReadOnlyList<ChartTemplate>>? ChartTemplates { get; init; }
        public Dictionary<string, IReadOnlyList<RegisterColumnPreference>>? RegisterLayouts { get; init; }
        public Dictionary<string, IReadOnlyList<Guid>>? RegisterExtraColumns { get; init; }
        public Dictionary<string, CheckNumberingPreference>? CheckNumbering { get; init; }
    }
}
