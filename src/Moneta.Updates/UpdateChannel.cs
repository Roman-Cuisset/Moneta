using System.Runtime.InteropServices;

namespace Moneta.Updates;

/// <summary>
/// Selects which published GitHub release types may be offered during update discovery.
/// Both tracks always reject drafts, non-canonical tags, missing catalogs, and downgrades.
/// </summary>
public enum UpdateTrack
{
    /// <summary>Stable releases only (<c>prerelease: false</c>).</summary>
    Stable,
    /// <summary>Prerelease (Alpha/Beta) and Stable releases (<c>prerelease: true</c> or <c>false</c>).</summary>
    Prerelease
}

public sealed class UpdateChannel
{
    private const string Repository = "https://github.com/Roman-Cuisset/Moneta/releases/";
    private const string Loopback = "http://127.0.0.1:18761/";
    internal static readonly Uri AlphaReleaseIndex = new("https://api.github.com/repos/Roman-Cuisset/Moneta/releases?per_page=30");
    public const string HelperLanguageVariable = "MONETA_UPDATE_LANGUAGE";
#if MONETA_LAB
    public const string InstallName = "Moneta Lab";
    public const string RunningMutex = @"Local\Moneta.Lab.Running.v1";
    public static UpdateChannel Current { get; } = new(true, ReadKey());
#else
    public const string InstallName = "Moneta";
    public const string RunningMutex = @"Local\Moneta.Alpha.Running.v1";
    public static UpdateChannel Current { get; } = new(false, ReadKey());
#endif

    internal UpdateChannel(bool lab, byte[] publicKey)
    {
        Lab = lab;
        PublicKey = publicKey;
    }

    public bool Lab { get; }
    internal byte[] PublicKey { get; }

    /// <summary>
    /// Returns the default update track for an installed version: pre-1.0 versions (Alpha/Beta)
    /// follow prereleases and automatically upgrade to Stable once published; 1.0+ versions
    /// stay on Stable unless the user explicitly opts into prereleases.
    /// </summary>
    public static UpdateTrack DefaultTrackFor(Version installed) =>
        installed.Major >= 1 ? UpdateTrack.Stable : UpdateTrack.Prerelease;

    internal static bool IsEligibleRelease(bool draft, bool prerelease, string? tagName, bool hasCatalog,
        Version current, UpdateTrack track, out Version version)
    {
        version = new Version(0, 0, 0);
        if (draft || !hasCatalog || tagName is not { Length: > 1 } tag || tag[0] != 'v')
            return false;
        if (track == UpdateTrack.Stable && prerelease)
            return false;
        if (!UpdateManifest.TryVersion(tag[1..], out version))
            return false;
        return version > current;
    }

    internal Uri Catalog(Version version) => new((Lab ? Loopback : Repository + $"download/v{version.ToString(3)}/") + UpdateManifest.EnvelopeName);
    public Uri Installer(UpdateManifest manifest) => new((Lab ? Loopback : Repository + $"download/v{manifest.Version}/") + manifest.Installer);
    public static string InstallDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", InstallName);
    public static string InstalledExecutable => Path.Combine(InstallDirectory, "Moneta.App.exe");
    public static string StagingRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), InstallName, "Updates");
    public static bool SupportsInstall => OperatingSystem.IsWindows() && RuntimeInformation.OSArchitecture == Architecture.X64 &&
        string.Equals(Environment.ProcessPath, InstalledExecutable, StringComparison.OrdinalIgnoreCase);

    internal bool PermitsRedirect(Uri uri) =>
        uri.UserInfo.Length == 0 && (Lab
            ? uri.Scheme == Uri.UriSchemeHttp && uri.Host == "127.0.0.1" && uri.Port == 18761
            : uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
              uri.Host is "github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com");

    public UpdateManifest Verify(ReadOnlySpan<byte> envelope) => UpdateManifest.Verify(envelope, PublicKey);

    private static byte[] ReadKey()
    {
        using var stream = typeof(UpdateChannel).Assembly.GetManifestResourceStream("Moneta.UpdateKey")
            ?? throw new InvalidOperationException(L.Get("UpdateChannel.MonetaPublicKeyAbsent"));
        using var reader = new StreamReader(stream);
        return Convert.FromBase64String(reader.ReadToEnd().Trim());
    }
}
