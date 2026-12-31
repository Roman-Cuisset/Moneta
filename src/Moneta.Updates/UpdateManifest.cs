using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Moneta.Updates;

public sealed record UpdateEnvelope(
    [property: JsonRequired] byte[] Payload,
    [property: JsonRequired] byte[] Signature);

public sealed record UpdateManifest(
    [property: JsonRequired] int Format,
    [property: JsonRequired] string Version,
    [property: JsonRequired] string Architecture,
    [property: JsonRequired] string Installer,
    [property: JsonRequired] long Size,
    [property: JsonRequired] string Sha256,
    [property: JsonRequired] string ReleaseNotes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<string, string>? LocalizedReleaseNotes = null)
{
    public const int MaximumEnvelopeBytes = 192 * 1024;
    public const long MaximumInstallerBytes = 300 * 1024 * 1024;
    public const int MaximumNoteLength = 24_000;
    public const string EnvelopeName = "moneta-update.json";
    public const string Target = "win-x64";

    public (string Notes, bool IsFallback) ResolveReleaseNotes(System.Globalization.CultureInfo? culture = null)
    {
        var target = L.ResolveLanguage((culture ?? L.Culture).Name);
        if (LocalizedReleaseNotes is { Count: > 0 } localized)
        {
            if (localized.TryGetValue(target, out var exact) && !string.IsNullOrWhiteSpace(exact))
                return (exact, false);
            var dash = target.IndexOf('-');
            if (dash > 0 && localized.TryGetValue(target[..dash], out var baseText) && !string.IsNullOrWhiteSpace(baseText))
                return (baseText, false);
            if (localized.TryGetValue(L.English, out var en) && !string.IsNullOrWhiteSpace(en))
                return (en, target != L.English);
            if (localized.TryGetValue(L.French, out var fr) && !string.IsNullOrWhiteSpace(fr))
                return (fr, target != L.French);
        }
        if (TryExtractLanguageSection(ReleaseNotes, target, out var extracted, out var extractedFallback))
            return (extracted, extractedFallback);
        return (ReleaseNotes, target is not (L.French or L.English));
    }

    private static bool TryExtractLanguageSection(string markdown, string targetLanguage, out string notes, out bool isFallback)
    {
        notes = string.Empty;
        isFallback = false;
        if (string.IsNullOrWhiteSpace(markdown)) return false;

        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var preamble = new List<string>();
        var sections = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        string? currentLang = null;
        var inCodeFence = false;

        foreach (var line in lines)
        {
            var trimmedStart = line.TrimStart();
            if (trimmedStart.StartsWith("```", StringComparison.Ordinal) || trimmedStart.StartsWith("~~~", StringComparison.Ordinal))
                inCodeFence = !inCodeFence;

            if (!inCodeFence && TryParseLanguageHeading(line, out var langCode))
            {
                currentLang = langCode;
                if (!sections.ContainsKey(langCode))
                    sections[langCode] = [];
                continue;
            }

            if (currentLang is null) preamble.Add(line);
            else sections[currentLang].Add(line);
        }

        if (sections.Count < 2) return false;

        string? chosenLang = null;
        var exactHit = false;
        if (sections.ContainsKey(targetLanguage))
        {
            chosenLang = targetLanguage;
            exactHit = true;
        }
        else
        {
            var dash = targetLanguage.IndexOf('-');
            if (dash > 0 && sections.ContainsKey(targetLanguage[..dash]))
            {
                chosenLang = targetLanguage[..dash];
                exactHit = true;
            }
            else if (sections.ContainsKey(L.English))
            {
                chosenLang = L.English;
                exactHit = string.Equals(targetLanguage, L.English, StringComparison.OrdinalIgnoreCase);
            }
            else if (sections.ContainsKey("en"))
            {
                chosenLang = "en";
                exactHit = targetLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase);
            }
            else if (sections.ContainsKey(L.French))
            {
                chosenLang = L.French;
                exactHit = string.Equals(targetLanguage, L.French, StringComparison.OrdinalIgnoreCase);
            }
            else if (sections.ContainsKey("fr"))
            {
                chosenLang = "fr";
                exactHit = targetLanguage.StartsWith("fr", StringComparison.OrdinalIgnoreCase);
            }
        }

        if (chosenLang is null) return false;

        var bodyLines = TrimSectionEdges(sections[chosenLang]);
        if (bodyLines.Count == 0) return false;

        var headerLines = TrimSectionEdges(preamble);
        notes = headerLines.Count > 0
            ? string.Join('\n', headerLines) + "\n\n" + string.Join('\n', bodyLines)
            : string.Join('\n', bodyLines);
        isFallback = !exactHit;
        return true;
    }

    private static List<string> TrimSectionEdges(List<string> lines)
    {
        var start = 0;
        var end = lines.Count - 1;
        while (start <= end && string.IsNullOrWhiteSpace(lines[start])) start++;
        while (end >= start && (string.IsNullOrWhiteSpace(lines[end]) || IsThematicBreak(lines[end]))) end--;
        var result = new List<string>(Math.Max(0, end - start + 1));
        for (var i = start; i <= end; i++) result.Add(lines[i]);
        return result;
    }

    private static bool IsThematicBreak(string line)
    {
        var trimmed = line.Trim();
        return trimmed.Length >= 3 && (trimmed.All(c => c == '-') || trimmed.All(c => c == '*') || trimmed.All(c => c == '_'));
    }

    private static bool TryParseLanguageHeading(string line, out string languageCode)
    {
        languageCode = string.Empty;
        if (!line.StartsWith("## ", StringComparison.Ordinal)) return false;
        var title = line[3..].Trim().TrimEnd('#').Trim();
        if (title.Length == 0 || title.Length > 40) return false;
        var normalized = title.ToLowerInvariant();
        languageCode = normalized switch
        {
            "english" or "en" or "en-us" or "en-gb" => L.English,
            "français" or "francais" or "french" or "fr" or "fr-fr" => L.French,
            "deutsch" or "german" or "de" or "de-de" => L.German,
            "español" or "espanol" or "spanish" or "es" or "es-es" => L.Spanish,
            "italiano" or "italian" or "it" or "it-it" => L.Italian,
            "português" or "portugues" or "portuguese" or "pt" or "pt-br" or "pt-pt" => L.Portuguese,
            "nederlands" or "dutch" or "nl" or "nl-nl" => L.Dutch,
            "čeština" or "cestina" or "czech" or "cs" or "cs-cz" => L.Czech,
            "polski" or "polish" or "pl" or "pl-pl" => L.Polish,
            "русский" or "russian" or "ru" or "ru-ru" => L.Russian,
            "українська" or "ukrainian" or "uk" or "uk-ua" => L.Ukrainian,
            "беларуская" or "belarusian" or "be" or "be-by" => L.Belarusian,
            "中文" or "简体中文" or "chinese" or "zh" or "zh-hans" or "zh-cn" => L.ChineseSimplified,
            "日本語" or "japanese" or "ja" or "ja-jp" => L.Japanese,
            "türkçe" or "turkce" or "turkish" or "tr" or "tr-tr" => L.Turkish,
            _ => string.Empty
        };
        return languageCode.Length > 0;
    }

    public static UpdateManifest Verify(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> publicKey)
    {
        if (bytes.IsEmpty || bytes.Length > MaximumEnvelopeBytes)
            throw new InvalidDataException(L.Get("UpdateManifest.SizeOfInvalidUpdateMetadata"));

        try
        {
            var envelope = JsonSerializer.Deserialize(bytes, UpdateJson.Default.UpdateEnvelope);
            if (envelope is not { Payload.Length: > 0, Signature.Length: 64 })
                throw new InvalidDataException(L.Get("UpdateManifest.SignatureOfUpdateAbsentOrInvalid"));

            using var verifier = ECDsa.Create();
            verifier.ImportSubjectPublicKeyInfo(publicKey, out var consumed);
            if (consumed != publicKey.Length || verifier.KeySize != 256 ||
                !verifier.VerifyData(envelope.Payload, envelope.Signature, HashAlgorithmName.SHA256))
                throw new InvalidDataException(L.Get("UpdateManifest.TheMetadataSignatureDoesNotMatchTheMoneta"));

            var manifest = JsonSerializer.Deserialize(envelope.Payload, UpdateJson.Default.UpdateManifest);
            if (manifest is null || manifest.Format != 1 || manifest.Architecture != Target ||
                !TryVersion(manifest.Version, out _) ||
                manifest.Installer != InstallerName(manifest.Version) ||
                manifest.Size is <= 0 or > MaximumInstallerBytes ||
                manifest.Sha256 is not { Length: 64 } || !manifest.Sha256.All(Uri.IsHexDigit) ||
                manifest.ReleaseNotes is not { Length: > 0 and <= MaximumNoteLength } ||
                string.IsNullOrWhiteSpace(manifest.ReleaseNotes) ||
                (manifest.LocalizedReleaseNotes is { } localized &&
                    (localized.Count > 32 || localized.Any(kv => string.IsNullOrWhiteSpace(kv.Key) || kv.Key.Length > 20 ||
                        string.IsNullOrWhiteSpace(kv.Value) || kv.Value.Length > MaximumNoteLength))))
                throw new InvalidDataException(L.Get("UpdateManifest.TheSignedCatalogueDoesNotDescribeACompatible"));
            return manifest;
        }
        catch (Exception error) when (error is JsonException or CryptographicException or FormatException)
        {
            throw new InvalidDataException(L.Get("UpdateManifest.InvalidUpdateMetadata"), error);
        }
    }

    public static bool TryVersion(string? text, out Version version)
    {
        if (System.Version.TryParse(text, out var parsed) && parsed is { Build: >= 0, Revision: -1 } &&
            parsed.Major <= 65535 && parsed.Minor <= 65535 && parsed.Build <= 65535 &&
            parsed.ToString(3) == text)
        {
            version = parsed;
            return true;
        }
        version = new Version(0, 0, 0);
        return false;
    }

    public static string InstallerName(string version) => $"Moneta-{version}-{Target}.exe";
    public bool IsNewerThan(Version installed) =>
        TryVersion(Version, out var version) && version > new Version(installed.Major, installed.Minor, Math.Max(0, installed.Build));
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(UpdateEnvelope))]
[JsonSerializable(typeof(UpdateManifest))]
public sealed partial class UpdateJson : JsonSerializerContext;
