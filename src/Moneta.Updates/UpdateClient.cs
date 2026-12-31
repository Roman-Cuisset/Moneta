using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace Moneta.Updates;

public sealed record UpdateOffer(UpdateManifest Manifest, byte[] SignedEnvelope);

public sealed class UpdateClient : IDisposable
{
    private const int MaximumReleaseIndexBytes = 4 * 1024 * 1024;
    internal const long DiskSpaceMarginBytes = 32L * 1024 * 1024;
    private readonly UpdateChannel _channel;
    private readonly HttpClient _http;
    internal TimeSpan RetryDelay { get; init; } = TimeSpan.FromMilliseconds(250);
    internal Func<string, long?>? FreeSpaceProbe { get; init; }
    internal string? StagingRootOverride { get; init; }

    public UpdateClient(UpdateChannel channel) : this(channel, new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = !channel.Lab
    }) { }

    internal UpdateClient(UpdateChannel channel, HttpMessageHandler handler)
    {
        _channel = channel;
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Moneta-Updater/1");
    }

    public Task<UpdateOffer?> CheckAsync(Version installed, CancellationToken cancellationToken) =>
        CheckAsync(installed, cancellationToken, track: null);

    public async Task<UpdateOffer?> CheckAsync(Version installed, CancellationToken cancellationToken, UpdateTrack? track)
    {
        var effectiveTrack = track ?? UpdateChannel.DefaultTrackFor(installed);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var token = timeout.Token;
        var version = _channel.Lab ? installed : await FindEligibleVersionAsync(installed, effectiveTrack, token).ConfigureAwait(false);
        if (version is null) return null;
        using var response = await GetWithRetryAsync(_channel.Catalog(version), token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        var envelope = await ReadMetadataAsync(response, UpdateManifest.MaximumEnvelopeBytes, token).ConfigureAwait(false);
        var manifest = _channel.Verify(envelope);
        if (!_channel.Lab && manifest.Version != version.ToString(3))
            throw new InvalidDataException(L.Get("UpdateManifest.TheSignedCatalogueDoesNotDescribeACompatible"));
        return manifest.IsNewerThan(installed) ? new UpdateOffer(manifest, envelope) : null;
    }

    private async Task<Version?> FindEligibleVersionAsync(Version installed, UpdateTrack track, CancellationToken token)
    {
        using var response = await SendWithRetryAsync(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, UpdateChannel.AlphaReleaseIndex);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            return request;
        }, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var bytes = await ReadMetadataAsync(response, MaximumReleaseIndexBytes, token).ConfigureAwait(false);
        try
        {
            var releases = JsonSerializer.Deserialize(bytes, GitHubReleaseJson.Default.GitHubReleaseArray);
            if (releases is null) throw new InvalidDataException(L.Get("UpdateManifest.InvalidUpdateMetadata"));
            var current = new Version(installed.Major, installed.Minor, Math.Max(0, installed.Build));
            Version? newest = null;
            foreach (var release in releases)
            {
                // The public index is only a hint. It cannot supply a download URL or authorize installation.
                var hasCatalog = release?.Assets?.Any(asset =>
                    asset is { Name: UpdateManifest.EnvelopeName, State: "uploaded" }) == true;
                if (release is null ||
                    !UpdateChannel.IsEligibleRelease(
                        release.Draft == true,
                        release.Prerelease == true,
                        release.TagName,
                        hasCatalog,
                        current,
                        track,
                        out var version) ||
                    (newest is not null && version <= newest))
                    continue;
                newest = version;
            }
            return newest;
        }
        catch (JsonException error)
        {
            throw new InvalidDataException(L.Get("UpdateManifest.InvalidUpdateMetadata"), error);
        }
    }

    private static async Task<byte[]> ReadMetadataAsync(HttpResponseMessage response, int limit, CancellationToken token)
    {
        if (response.Content.Headers.ContentLength > limit)
            throw new InvalidDataException(L.Get("UpdateClient.TooLargeAnUpdateCatalog"));
        using var buffer = new MemoryStream();
        await using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await CopyBoundedAsync(body, buffer, limit, null, token).ConfigureAwait(false);
        return buffer.ToArray();
    }

    public async Task<UpdateStage> DownloadAsync(UpdateOffer offer, Version installed, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        var token = timeout.Token;
        var manifest = _channel.Verify(offer.SignedEnvelope);
        if (manifest != offer.Manifest || !manifest.IsNewerThan(installed))
            throw new InvalidDataException(L.Get("UpdateClient.TheUpdateOfferHasChangedOrWouldCause"));

        var stagingRoot = StagingRootOverride ?? UpdateChannel.StagingRoot;
        if (UpdateStage.IsReparsePoint(stagingRoot))
            throw new UnauthorizedAccessException("Update staging root must not be a reparse point.");
        EnsureAvailableDiskSpace(stagingRoot, manifest.Size);

        using var response = await GetWithRetryAsync(_channel.Installer(manifest), token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != manifest.Size)
            throw new InvalidDataException(L.Get("UpdateClient.TheAnnouncedSizeOfTheInstallerHasChanged"));

        var stage = new UpdateStage(Guid.NewGuid(), stagingRoot);
        Directory.CreateDirectory(stage.Directory);
        try
        {
            await using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using (var file = new FileStream(stage.Installer, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                await CopyBoundedAsync(body, file, manifest.Size, progress, token).ConfigureAwait(false);
            using (var file = OpenVerifiedInstaller(stage.Installer, manifest)) { }
            await File.WriteAllBytesAsync(stage.Envelope, offer.SignedEnvelope, token).ConfigureAwait(false);
            if (!_channel.Lab)
                await File.WriteAllTextAsync(stage.Installer + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n", token).ConfigureAwait(false);
            progress?.Report(100);
            return stage;
        }
        catch
        {
            stage.Clean();
            throw;
        }
    }

    private void EnsureAvailableDiskSpace(string directory, long installerSize)
    {
        var required = installerSize + DiskSpaceMarginBytes;
        long? available;
        if (FreeSpaceProbe is not null)
        {
            available = FreeSpaceProbe(directory);
        }
        else
        {
            try
            {
                var root = Path.GetPathRoot(Path.GetFullPath(directory));
                available = string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                available = null;
            }
        }
        if (available is long free && free < required)
            throw new IOException($"Insufficient disk space for update ({free} bytes available, {required} bytes required).");
    }

    public static FileStream OpenVerifiedInstaller(string path, UpdateManifest manifest)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (stream.Length != manifest.Size ||
                !CryptographicOperations.FixedTimeEquals(SHA256.HashData(stream), Convert.FromHexString(manifest.Sha256)))
                throw new InvalidDataException(L.Get("UpdateClient.TheInstallerSFootprintDoesNotMatchThe"));
            if (!UpdateManifest.TryVersion(manifest.Version, out var expected) ||
                !MatchesVersion(path, expected, requireInstaller: true))
                throw new InvalidDataException(L.Get("UpdateClient.TheWindowsVersionOfTheInstallerDoesNot"));
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public static async Task WaitForHelperReadyAsync(Process child, UpdateStage stage, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(child);
        ArgumentNullException.ThrowIfNull(stage);
        var deadline = Stopwatch.GetTimestamp() + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(stage.Started)) return;
            if (child.HasExited)
            {
                if (File.Exists(stage.Started)) return;
                throw new InvalidOperationException(L.Format("Updates.UpdatingProcessExitedEarly0", $"0x{child.ExitCode:X8}"));
            }
            if (Stopwatch.GetTimestamp() >= deadline)
            {
                try { child.Kill(entireProcessTree: true); }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
                throw new InvalidOperationException(L.Get("Updates.UpdatingProcessTimedOut"));
            }
            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
        }
    }

    public static bool MatchesVersion(string path, Version expected, bool requireInstaller = false)
    {
        if (!File.Exists(path)) return false;
        var info = FileVersionInfo.GetVersionInfo(path);
        return (!requireInstaller || info.ProductName?.TrimEnd() == "Moneta") &&
            info.FileMajorPart == expected.Major && info.FileMinorPart == expected.Minor &&
            info.FileBuildPart == expected.Build && info.FilePrivatePart == 0;
    }

    private static bool IsTransientStatus(HttpStatusCode status) =>
        status is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;

    private async Task<HttpResponseMessage> SendWithRetryAsync(Func<HttpRequestMessage> factory, CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var request = factory();
                var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                if (attempt == 0 && IsTransientStatus(response.StatusCode))
                {
                    response.Dispose();
                    if (RetryDelay > TimeSpan.Zero)
                        await Task.Delay(RetryDelay, token).ConfigureAwait(false);
                    continue;
                }
                return response;
            }
            catch (HttpRequestException) when (attempt == 0 && !token.IsCancellationRequested)
            {
                if (RetryDelay > TimeSpan.Zero)
                    await Task.Delay(RetryDelay, token).ConfigureAwait(false);
            }
        }
    }

    private async Task<HttpResponseMessage> GetWithRetryAsync(Uri uri, CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var response = await GetAsync(uri, token).ConfigureAwait(false);
                if (attempt == 0 && IsTransientStatus(response.StatusCode))
                {
                    response.Dispose();
                    if (RetryDelay > TimeSpan.Zero)
                        await Task.Delay(RetryDelay, token).ConfigureAwait(false);
                    continue;
                }
                return response;
            }
            catch (HttpRequestException) when (attempt == 0 && !token.IsCancellationRequested)
            {
                if (RetryDelay > TimeSpan.Zero)
                    await Task.Delay(RetryDelay, token).ConfigureAwait(false);
            }
        }
    }

    private async Task<HttpResponseMessage> GetAsync(Uri uri, CancellationToken token)
    {
        for (var redirects = 0; redirects < 5; redirects++)
        {
            if (!_channel.PermitsRedirect(uri)) throw new InvalidDataException(L.Get("UpdateClient.UnauthorizedUpdateAddress"));
            var reply = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if ((int)reply.StatusCode is not (301 or 302 or 303 or 307 or 308)) return reply;
            using (reply)
            {
                if (reply.Headers.Location is not { } location)
                    throw new InvalidDataException(L.Get("UpdateClient.IncompleteUpdateRedirection"));
                uri = new Uri(uri, location);
            }
        }
        throw new InvalidDataException(L.Get("UpdateClient.TooManyRedirectionsDuringTheUpdate"));
    }

    private static async Task CopyBoundedAsync(Stream input, Stream output, long limit, IProgress<int>? progress, CancellationToken token)
    {
        var buffer = new byte[81920];
        long total = 0;
        var lastPercent = -1;
        int count;
        while ((count = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            total += count;
            if (total > limit) throw new InvalidDataException(L.Get("UpdateClient.TheResponseIsGreaterThanTheAuthorizedSize"));
            await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            var percent = (int)(total * 99 / limit);
            if (progress is not null && percent != lastPercent) { lastPercent = percent; progress.Report(percent); }
        }
    }

    public void Dispose() => _http.Dispose();
}
