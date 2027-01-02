using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Resources;
using System.Text;

namespace Moneta.Localization;

public sealed record LanguageOption(string Code, string NativeName, string DefaultFormatCulture, string DatePattern, string DateHint);

public sealed record RegionalFormatOption(string Code, string DisplayKey, string? CultureName);

public sealed class L : INotifyPropertyChanged
{
    public const string French = "fr-FR";
    public const string English = "en-US";
    public const string Russian = "ru";
    public const string German = "de";
    public const string Spanish = "es";
    public const string Italian = "it";
    public const string Portuguese = "pt";
    public const string Polish = "pl";
    public const string Belarusian = "be";
    public const string Ukrainian = "uk";
    public const string Dutch = "nl";
    public const string Czech = "cs";
    public const string ChineseSimplified = "zh-Hans";
    public const string Japanese = "ja";
    public const string Turkish = "tr";

    public const string AutoRegionalFormat = "Auto";
    public const string SystemRegionalFormat = "System";

    public static IReadOnlyList<LanguageOption> SupportedLanguages { get; } = Array.AsReadOnly(new LanguageOption[]
    {
        new(French, "Français", "fr-FR", "dd/MM/yyyy", "jj/mm/aaaa"),
        new(English, "English", "en-US", "MM/dd/yyyy", "mm/dd/yyyy"),
        new(Russian, "Русский", "ru-RU", "dd.MM.yyyy", "дд.мм.гггг"),
        new(German, "Deutsch", "de-DE", "dd.MM.yyyy", "TT.MM.JJJJ"),
        new(Spanish, "Español", "es-ES", "dd/MM/yyyy", "dd/mm/aaaa"),
        new(Italian, "Italiano", "it-IT", "dd/MM/yyyy", "gg/mm/aaaa"),
        new(Portuguese, "Português", "pt-PT", "dd/MM/yyyy", "dd/mm/aaaa"),
        new(Polish, "Polski", "pl-PL", "dd.MM.yyyy", "dd.mm.rrrr"),
        new(Belarusian, "Беларуская", "be-BY", "dd.MM.yyyy", "дд.мм.гггг"),
        new(Ukrainian, "Українська", "uk-UA", "dd.MM.yyyy", "дд.мм.рррр"),
        new(Dutch, "Nederlands", "nl-NL", "dd-MM-yyyy", "dd-mm-jjjj"),
        new(Czech, "Čeština", "cs-CZ", "dd.MM.yyyy", "dd.mm.rrrr"),
        new(ChineseSimplified, "简体中文", "zh-CN", "yyyy-MM-dd", "yyyy-mm-dd"),
        new(Japanese, "日本語", "ja-JP", "yyyy/MM/dd", "yyyy/mm/dd"),
        new(Turkish, "Türkçe", "tr-TR", "dd.MM.yyyy", "gg.aa.yyyy")
    });

    public static IReadOnlyList<RegionalFormatOption> SupportedRegionalFormats { get; } = Array.AsReadOnly(new RegionalFormatOption[]
    {
        new(AutoRegionalFormat, "Settings.RegionalFormatAuto", null),
        new(SystemRegionalFormat, "Settings.RegionalFormatSystem", null),
        new("fr-FR", "", "fr-FR"),
        new("en-US", "", "en-US"),
        new("en-GB", "", "en-GB"),
        new("de-DE", "", "de-DE"),
        new("de-CH", "", "de-CH"),
        new("es-ES", "", "es-ES"),
        new("es-MX", "", "es-MX"),
        new("it-IT", "", "it-IT"),
        new("pt-PT", "", "pt-PT"),
        new("pt-BR", "", "pt-BR"),
        new("pl-PL", "", "pl-PL"),
        new("ru-RU", "", "ru-RU"),
        new("be-BY", "", "be-BY"),
        new("uk-UA", "", "uk-UA"),
        new("nl-NL", "", "nl-NL"),
        new("nl-BE", "", "nl-BE"),
        new("cs-CZ", "", "cs-CZ"),
        new("zh-CN", "", "zh-CN"),
        new("ja-JP", "", "ja-JP"),
        new("tr-TR", "", "tr-TR")
    });

    private static readonly Dictionary<string, LanguageOption> LanguageByCode =
        SupportedLanguages.ToDictionary(item => item.Code, StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> AllowedRegionalFormats =
        SupportedRegionalFormats.Select(item => item.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<string, CultureInfo> ConfiguredFormatCultures = new(StringComparer.OrdinalIgnoreCase);

    private static readonly CultureInfo OriginalCurrentCulture = CultureInfo.CurrentCulture;
    private static readonly CultureInfo OriginalCurrentUICulture = CultureInfo.CurrentUICulture;

    private static readonly ResourceManager Strings = new("Moneta.Localization.Resources.Strings", typeof(L).Assembly);
    private static readonly CultureInfo ReferenceCulture = CultureInfo.GetCultureInfo(French);
    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo(English);

    // BankPerfect provenance and historical report details keep their canonical text.
    private static readonly Lazy<Dictionary<string, string>> DiagnosticKeys = new(() =>
        Strings.GetResourceSet(ReferenceCulture, true, true)!
            .Cast<DictionaryEntry>()
            .Where(entry => entry.Key is string key && IsCanonicalDiagnostic(key))
            .GroupBy(entry => (string)entry.Value!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => (string)group.First().Key, StringComparer.Ordinal));

    private CultureInfo _culture = CultureInfo.GetCultureInfo(French);
    private string _regionalFormat = AutoRegionalFormat;
    private CultureInfo _formatCulture = BuildFormatCulture("fr-FR");

    private L() { }

    public static L Current { get; } = new();
    public static CultureInfo Culture => Volatile.Read(ref Current._culture);
    public static CultureInfo FormatCulture => Volatile.Read(ref Current._formatCulture);
    public static string RegionalFormat => Volatile.Read(ref Current._regionalFormat);
    public static string DatePattern => DatePatternFor(FormatCulture);
    public static string MonthPattern => "MM/yyyy";
    public string CultureName => Culture.Name;
    public string this[string key] => Get(key);
    public event PropertyChangedEventHandler? PropertyChanged;

    public static bool IsSupportedLanguage(string? language) =>
        !string.IsNullOrWhiteSpace(language) && LanguageByCode.ContainsKey(language.Trim());

    public static bool IsSupportedRegionalFormat(string? format) =>
        !string.IsNullOrWhiteSpace(format) && AllowedRegionalFormats.Contains(format.Trim());

    public static string ResolveLanguage(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return French;
        var trimmed = language.Trim();
        if (LanguageByCode.TryGetValue(trimmed, out var exact)) return exact.Code;
        var normalized = trimmed.Replace('_', '-');
        if (LanguageByCode.TryGetValue(normalized, out var dashed)) return dashed.Code;
        if (normalized.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("zh-CN", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("zh-SG", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("zh", StringComparison.OrdinalIgnoreCase))
            return ChineseSimplified;
        var dash = normalized.IndexOf('-');
        var primary = dash > 0 ? normalized[..dash] : normalized;
        if (primary.Equals("fr", StringComparison.OrdinalIgnoreCase)) return French;
        if (primary.Equals("en", StringComparison.OrdinalIgnoreCase)) return English;
        if (LanguageByCode.TryGetValue(primary, out var baseLang)) return baseLang.Code;
        return French;
    }

    public static string ResolveRegionalFormat(string? format)
    {
        if (string.IsNullOrWhiteSpace(format)) return AutoRegionalFormat;
        var trimmed = format.Trim();
        var match = SupportedRegionalFormats.FirstOrDefault(item => item.Code.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
        return match?.Code ?? AutoRegionalFormat;
    }

    public static string DetectSystemLanguage(CultureInfo? uiCulture = null)
    {
        var candidate = uiCulture ?? OriginalCurrentUICulture;
        if (TryMapLanguage(candidate.Name, out var mapped)) return mapped;
        if (candidate.Parent is { Name.Length: > 0 } parent && TryMapLanguage(parent.Name, out var parentMapped))
            return parentMapped;
        return French;
    }

    private static bool TryMapLanguage(string name, out string code)
    {
        var normalized = name.Replace('_', '-');
        if (LanguageByCode.TryGetValue(normalized, out var exact)) { code = exact.Code; return true; }
        if (normalized.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("zh-CN", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("zh-SG", StringComparison.OrdinalIgnoreCase))
        {
            code = ChineseSimplified;
            return true;
        }
        var dash = normalized.IndexOf('-');
        var primary = dash > 0 ? normalized[..dash] : normalized;
        if (primary.Equals("fr", StringComparison.OrdinalIgnoreCase)) { code = French; return true; }
        if (primary.Equals("en", StringComparison.OrdinalIgnoreCase)) { code = English; return true; }
        if (LanguageByCode.TryGetValue(primary, out var baseLang)) { code = baseLang.Code; return true; }
        code = French;
        return false;
    }

    public static string DatePatternFor(CultureInfo culture)
    {
        var name = culture.Name;
        if (name.Equals("en-US", StringComparison.OrdinalIgnoreCase)) return "MM/dd/yyyy";
        if (name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return "yyyy-MM-dd";
        if (name.StartsWith("ja", StringComparison.OrdinalIgnoreCase)) return "yyyy/MM/dd";
        if (name.Equals("nl-NL", StringComparison.OrdinalIgnoreCase) || name.Equals("nl", StringComparison.OrdinalIgnoreCase))
            return "dd-MM-yyyy";
        var two = culture.TwoLetterISOLanguageName;
        if (two is "de" or "ru" or "be" or "uk" or "pl" or "cs" or "tr") return "dd.MM.yyyy";
        if (two is "fr" or "es" or "it" or "pt" or "en" or "nl") return "dd/MM/yyyy";
        // Fallback for arbitrary Windows system cultures: derive unambiguous 10-char numeric pattern.
        var shortPattern = culture.DateTimeFormat.ShortDatePattern;
        if (shortPattern.StartsWith("yyyy", StringComparison.OrdinalIgnoreCase))
            return shortPattern.Contains('/') ? "yyyy/MM/dd" : "yyyy-MM-dd";
        if (shortPattern.StartsWith("M", StringComparison.Ordinal)) return "MM/dd/yyyy";
        if (shortPattern.Contains('.')) return "dd.MM.yyyy";
        if (shortPattern.Contains('-')) return "dd-MM-yyyy";
        return "dd/MM/yyyy";
    }

    public static void SetLanguage(string? language)
    {
        var resolved = ResolveLanguage(language);
        var culture = CultureInfo.GetCultureInfo(resolved);
        var regional = RegionalFormat;
        var formatCulture = ResolveFormatCulture(resolved, regional);
        if (Culture.Name == culture.Name && FormatCulture.Name == formatCulture.Name) return;
        Volatile.Write(ref Current._culture, culture);
        Volatile.Write(ref Current._formatCulture, formatCulture);
        Current.NotifyChanged();
    }

    public static void SetRegionalFormat(string? regionalFormat)
    {
        var resolved = ResolveRegionalFormat(regionalFormat);
        var formatCulture = ResolveFormatCulture(Culture.Name, resolved);
        if (RegionalFormat == resolved && FormatCulture.Name == formatCulture.Name) return;
        Volatile.Write(ref Current._regionalFormat, resolved);
        Volatile.Write(ref Current._formatCulture, formatCulture);
        Current.NotifyChanged();
    }

    public static void SetLocale(string? language, string? regionalFormat)
    {
        var resolvedLang = ResolveLanguage(language);
        var resolvedFmt = ResolveRegionalFormat(regionalFormat);
        var culture = CultureInfo.GetCultureInfo(resolvedLang);
        var formatCulture = ResolveFormatCulture(resolvedLang, resolvedFmt);
        if (Culture.Name == culture.Name && RegionalFormat == resolvedFmt && FormatCulture.Name == formatCulture.Name)
            return;
        Volatile.Write(ref Current._culture, culture);
        Volatile.Write(ref Current._regionalFormat, resolvedFmt);
        Volatile.Write(ref Current._formatCulture, formatCulture);
        Current.NotifyChanged();
    }

    private void NotifyChanged()
    {
        PropertyChanged?.Invoke(this, new(nameof(CultureName)));
        PropertyChanged?.Invoke(this, new("Item[]"));
    }

    private static CultureInfo ResolveFormatCulture(string languageCode, string regionalFormat)
    {
        if (regionalFormat == SystemRegionalFormat)
            return BuildFormatCulture(OriginalCurrentCulture.Name is { Length: > 0 } sys ? sys : French);
        if (regionalFormat != AutoRegionalFormat)
            return BuildFormatCulture(regionalFormat);
        var option = LanguageByCode.GetValueOrDefault(languageCode);
        return BuildFormatCulture(option?.DefaultFormatCulture ?? French);
    }

    private static CultureInfo BuildFormatCulture(string cultureName) =>
        ConfiguredFormatCultures.GetOrAdd(cultureName, static name =>
        {
            var clone = (CultureInfo)CultureInfo.GetCultureInfo(name).Clone();
            var pattern = DatePatternFor(clone);
            clone.DateTimeFormat.ShortDatePattern = pattern;
            clone.DateTimeFormat.ShortTimePattern = "HH:mm";
            return CultureInfo.ReadOnly(clone);
        });

    public static string Get(string key) => Get(key, Culture);

    public static string Get(string key, CultureInfo culture)
    {
        var value = LookupStrict(key, culture);
        if (!string.IsNullOrEmpty(value)) return value;
        if (!culture.Name.Equals(English, StringComparison.OrdinalIgnoreCase) &&
            !culture.Name.Equals(French, StringComparison.OrdinalIgnoreCase))
        {
            value = LookupStrict(key, EnglishCulture);
            if (!string.IsNullOrEmpty(value)) return value;
        }
        value = Strings.GetString(key, ReferenceCulture);
        if (!string.IsNullOrEmpty(value)) return value;
        throw new MissingManifestResourceException($"Missing Moneta resource: {key}.");
    }

    private static string? LookupStrict(string key, CultureInfo culture)
    {
        for (var c = culture; !string.IsNullOrEmpty(c.Name); c = c.Parent)
        {
            if (c.Name.Equals(French, StringComparison.OrdinalIgnoreCase) ||
                c.Name.Equals("fr", StringComparison.OrdinalIgnoreCase))
                return Strings.GetString(key, ReferenceCulture);
            var set = Strings.GetResourceSet(c, createIfNotExists: true, tryParents: false);
            if (set?.GetString(key) is { Length: > 0 } hit) return hit;
        }
        return null;
    }

    public static string Format(string key, params object?[] arguments)
    {
        var template = Get(key, Culture);
        return string.Format(FormatCulture, template, arguments);
    }

    public static string PluralCategory(long count, CultureInfo? culture = null)
    {
        var lang = (culture ?? Culture).Name;
        var n = Math.Abs(count);
        if (lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase) || lang.StartsWith("ja", StringComparison.OrdinalIgnoreCase))
            return "Other";
        if (lang.StartsWith("fr", StringComparison.OrdinalIgnoreCase))
            return n <= 1 ? "One" : "Other";
        if (lang.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ||
            lang.StartsWith("uk", StringComparison.OrdinalIgnoreCase) ||
            lang.StartsWith("be", StringComparison.OrdinalIgnoreCase))
        {
            var mod10 = n % 10;
            var mod100 = n % 100;
            if (mod10 == 1 && mod100 != 11) return "One";
            if (mod10 is >= 2 and <= 4 && mod100 is < 12 or > 14) return "Few";
            return "Many";
        }
        if (lang.StartsWith("pl", StringComparison.OrdinalIgnoreCase))
        {
            if (n == 1) return "One";
            var mod10 = n % 10;
            var mod100 = n % 100;
            if (mod10 is >= 2 and <= 4 && mod100 is < 12 or > 14) return "Few";
            return "Many";
        }
        if (lang.StartsWith("cs", StringComparison.OrdinalIgnoreCase))
        {
            if (n == 1) return "One";
            if (n is >= 2 and <= 4) return "Few";
            return "Many";
        }
        return n == 1 ? "One" : "Other";
    }

    public static string FormatPlural(string keyBase, long count, params object?[] extraArguments)
    {
        var culture = Culture;
        var category = PluralCategory(count, culture);
        var template = LookupStrict($"{keyBase}.{category}", culture)
            ?? LookupStrict($"{keyBase}.Other", culture)
            ?? LookupStrict($"{keyBase}.{category}", EnglishCulture)
            ?? LookupStrict($"{keyBase}.Other", EnglishCulture)
            ?? Get(keyBase, culture);
        if (extraArguments.Length == 0)
            return string.Format(FormatCulture, template, count);
        var all = new object?[extraArguments.Length + 1];
        all[0] = count;
        Array.Copy(extraArguments, 0, all, 1, extraArguments.Length);
        return string.Format(FormatCulture, template, all);
    }

    public static string Diagnostic(string canonicalMessage) =>
        Culture.Name != French && DiagnosticKeys.Value.TryGetValue(canonicalMessage, out var key)
            ? Get(key) : canonicalMessage;

    public static string GetCanonical(string key) => Get(key, ReferenceCulture);

    public static string FormatCanonical(string key, params object?[] arguments) =>
        string.Format(ReferenceCulture, GetCanonical(key), arguments);

    private static bool IsCanonicalDiagnostic(string key) =>
        key.Split('.')[0] is "BankPerfectDiagnostics" or "HistoricalRateResolver" or "OfficialRateClient"
            or "OfficialRateParsers" or "SqliteRateCache" or "RateRules" or "RateConverter" or "ExchangeRateSession";

    public static bool TryReadDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text?.Trim(), DatePattern, FormatCulture, DateTimeStyles.None, out date);

    public static string FormatRegionalOptionLabel(RegionalFormatOption option)
    {
        if (option.DisplayKey.Length > 0) return Get(option.DisplayKey);
        var culture = BuildFormatCulture(option.CultureName!);
        var sampleDate = new DateOnly(2026, 12, 31).ToString(DatePatternFor(culture), culture);
        var sampleNumber = 1234.56m.ToString("N2", culture);
        return $"{culture.NativeName} ({option.CultureName}) · {sampleDate} · {sampleNumber}";
    }

    public static IReadOnlyDictionary<string, string> ReadResourceCatalog(string languageCode)
    {
        var culture = CultureInfo.GetCultureInfo(languageCode);
        var set = Strings.GetResourceSet(culture, createIfNotExists: true, tryParents: false)
            ?? throw new MissingManifestResourceException($"Missing Moneta satellite catalog: {languageCode}.");
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in set)
            result[(string)entry.Key] = (string)entry.Value!;
        return result;
    }

    public static IReadOnlyList<string> ValidateAllResources()
    {
        var issues = new List<string>();
        var reference = ReadResourceCatalog(French);
        foreach (var lang in SupportedLanguages)
        {
            IReadOnlyDictionary<string, string> catalog;
            try { catalog = ReadResourceCatalog(lang.Code); }
            catch (Exception ex) { issues.Add($"{lang.Code}: {ex.Message}"); continue; }
            foreach (var (key, refText) in reference)
            {
                if (!catalog.TryGetValue(key, out var translated))
                {
                    issues.Add($"{lang.Code}: missing key {key}");
                    continue;
                }
                if (string.IsNullOrWhiteSpace(translated))
                {
                    issues.Add($"{lang.Code}: empty value for {key}");
                    continue;
                }
                if (translated.Contains('▁'))
                    issues.Add($"{lang.Code}: placeholder artifact in {key}");
                if (!translated.IsNormalized(NormalizationForm.FormC))
                    issues.Add($"{lang.Code}: non-NFC Unicode in {key}");
                if ((translated.Contains("\\n", StringComparison.Ordinal) && !refText.Contains("\\n", StringComparison.Ordinal)) ||
                    (translated.Contains("\\r", StringComparison.Ordinal) && !refText.Contains("\\r", StringComparison.Ordinal)) ||
                    (translated.Contains("\\t", StringComparison.Ordinal) && !refText.Contains("\\t", StringComparison.Ordinal)))
                    issues.Add($"{lang.Code}: literal escape sequence in {key}");
                var hasRefPlaceholder = HasFormatPlaceholder(refText);
                var hasTrPlaceholder = HasFormatPlaceholder(translated);
                if (hasRefPlaceholder != hasTrPlaceholder)
                {
                    issues.Add($"{lang.Code}: placeholder presence mismatch for {key}");
                    continue;
                }
                if (hasRefPlaceholder || translated.IndexOfAny(['{', '}']) >= 0)
                {
                    try
                    {
                        var trFmt = CompositeFormat.Parse(translated);
                        if (hasRefPlaceholder)
                        {
                            var refFmt = CompositeFormat.Parse(refText);
                            if (refFmt.MinimumArgumentCount != trFmt.MinimumArgumentCount)
                                issues.Add($"{lang.Code}: placeholder count mismatch ({trFmt.MinimumArgumentCount} vs {refFmt.MinimumArgumentCount}) for {key}");
                            var refIndices = ExtractPlaceholderIndices(refText);
                            var trIndices = ExtractPlaceholderIndices(translated);
                            if (!refIndices.SetEquals(trIndices))
                                issues.Add($"{lang.Code}: placeholder index set mismatch ({{{string.Join(",", trIndices.Order())}}} vs {{{string.Join(",", refIndices.Order())}}}) for {key}");
                        }
                    }
                    catch (FormatException ex)
                    {
                        issues.Add($"{lang.Code}: invalid format string in {key}: {ex.Message}");
                    }
                }
            }
            foreach (var extra in catalog.Keys.Except(reference.Keys))
                issues.Add($"{lang.Code}: unexpected extra key {extra}");
        }
        return issues;
    }

    private static readonly string[] DynamicKeyPrefixes =
    [
        "BankPerfectDiagnostics.",
        "RateSources.Bank.",
        "RateSources.Terms.",
        "RateSources.Country.",
        "RateSources.Kind.",
        "RateSources.Freq.",
        "Export.Column.",
        "BankCoordinates.",
        "BankImport.",
        "Dialog.Kind.",
        "Migration.Step.",
        "Recovery.Action.",
        "Recovery.Role."
    ];

    private static readonly string[] PluralSuffixes = [".One", ".Few", ".Many", ".Other"];

    public static IReadOnlyList<string> FindUnusedKeys(string sourceRootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRootDirectory);
        var reference = ReadResourceCatalog(French);
        var sb = new StringBuilder();
        foreach (var file in Directory.EnumerateFiles(sourceRootDirectory, "*.*", SearchOption.AllDirectories))
        {
            if (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
                file.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                    file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                    continue;
                sb.AppendLine(File.ReadAllText(file));
            }
        }
        var corpus = sb.ToString();
        var unused = new List<string>();
        foreach (var key in reference.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (IsKeyReferenced(corpus, key)) continue;
            if (DynamicKeyPrefixes.Any(prefix => key.StartsWith(prefix, StringComparison.Ordinal))) continue;
            var matchedPlural = false;
            foreach (var suffix in PluralSuffixes)
            {
                if (key.EndsWith(suffix, StringComparison.Ordinal))
                {
                    var baseKey = key[..^suffix.Length];
                    if (IsKeyReferenced(corpus, baseKey)) { matchedPlural = true; break; }
                }
            }
            if (!matchedPlural) unused.Add(key);
        }
        return unused;
    }

    private static bool IsKeyReferenced(string corpus, string key) =>
        corpus.Contains($"\"{key}\"", StringComparison.Ordinal) ||
        corpus.Contains($"LocalizedText {key}", StringComparison.Ordinal) ||
        corpus.Contains($"Key={key}", StringComparison.Ordinal) ||
        corpus.Contains($"'{key}'", StringComparison.Ordinal);

    private static bool HasFormatPlaceholder(string text)
    {
        for (var i = 0; i < text.Length - 1; i++)
        {
            if (text[i] == '{')
            {
                if (text[i + 1] == '{') { i++; continue; }
                if (text[i + 1] is >= '0' and <= '9') return true;
            }
        }
        return false;
    }

    private static HashSet<int> ExtractPlaceholderIndices(string text)
    {
        var indices = new HashSet<int>();
        for (var i = 0; i < text.Length - 1; i++)
        {
            if (text[i] == '{')
            {
                if (text[i + 1] == '{') { i++; continue; }
                var start = i + 1;
                var end = start;
                while (end < text.Length && text[end] is >= '0' and <= '9') end++;
                if (end > start && end < text.Length && text[end] is '}' or ',' or ':')
                {
                    if (int.TryParse(text.AsSpan(start, end - start), NumberStyles.None, CultureInfo.InvariantCulture, out var index))
                        indices.Add(index);
                }
                i = end;
            }
            else if (text[i] == '}' && text[i + 1] == '}')
            {
                i++;
            }
        }
        return indices;
    }
}
