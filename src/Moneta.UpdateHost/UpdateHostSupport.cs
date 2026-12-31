using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Moneta.Updates;

namespace Moneta.UpdateHost;

internal readonly record struct UpdateHostRequest(Guid Id, int ParentPid, long ParentStartTicks);

internal static class UpdateHostSupport
{
    internal const int MaximumDetailLength = 256;
    internal static readonly TimeSpan DefaultParentWaitTimeout = TimeSpan.FromSeconds(120);
    internal static readonly TimeSpan DefaultInstallerTimeout = TimeSpan.FromMinutes(10);

    internal static bool TryParseArgs(string[] args, out UpdateHostRequest request)
    {
        request = default;
        if (args.Length != 3 ||
            !Guid.TryParseExact(args[0], "N", out var id) ||
            !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var pid) || pid < 1 ||
            !long.TryParse(args[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var startTicks))
            return false;
        request = new UpdateHostRequest(id, pid, startTicks);
        return true;
    }

    internal static string[] BuildInstallerArguments(UpdateStage stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        return
        [
            "/SP-",
            "/SILENT",
            "/NORESTART",
            "/SUPPRESSMSGBOXES",
            "/RESTARTEXITCODE=3010",
            $"/LOG={stage.InstallerLog}"
        ];
    }

    /// <summary>
    /// Read-only inspection of the NTFS Zone.Identifier ADS for diagnostic purposes.
    /// Never modifies, creates, or removes the stream.
    /// </summary>
    internal static int? ReadZoneId(string installerPath)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var adsPath = installerPath + ":Zone.Identifier";
            if (!File.Exists(adsPath)) return null;
            using var stream = new FileStream(adsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            for (var i = 0; i < 32; i++)
            {
                var line = reader.ReadLine();
                if (line is null) break;
                var trimmed = line.Trim();
                if (trimmed.StartsWith("ZoneId=", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(trimmed[7..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var zone))
                    return zone;
            }
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Builds a compact, non-sensitive ASCII diagnostic token capped to <see cref="MaximumDetailLength"/> characters.
    /// </summary>
    internal static string BuildDiagnostics(
        string reason,
        UpdateStage stage,
        int parentPid,
        long elapsedMs,
        Process? installerProcess = null,
        int? zoneId = null,
        int? sessionId = null,
        int? hostPid = null)
    {
        var actualHostPid = hostPid ?? Environment.ProcessId;
        var actualSessionId = sessionId ?? TryGetCurrentSessionId();
        var sb = new StringBuilder(MaximumDetailLength);
        sb.Append(reason);
        sb.Append(";hp=").Append(actualHostPid);
        sb.Append(";pp=").Append(parentPid);
        if (actualSessionId >= 0) sb.Append(";s=").Append(actualSessionId);
        sb.Append(";ms=").Append(Math.Max(0, elapsedMs));
        sb.Append(";m=").Append(File.Exists(stage.Started) ? 'S' : '-')
            .Append(File.Exists(stage.Ready) ? 'R' : '-')
            .Append(File.Exists(stage.Result) ? 'O' : '-')
            .Append(File.Exists(stage.InstallerLog) ? 'L' : '-');
        if (zoneId is { } z) sb.Append(";z=").Append(z);
        if (installerProcess is not null)
        {
            try
            {
                sb.Append(";ip=").Append(installerProcess.Id);
                var exited = installerProcess.HasExited;
                sb.Append(";ie=").Append(exited ? '1' : '0');
                if (exited)
                    sb.Append(";ic=").Append(installerProcess.ExitCode);
                else
                    sb.Append(";w=").Append(installerProcess.MainWindowHandle != nint.Zero ? '1' : '0');
            }
            catch (Exception error) when (error is InvalidOperationException or Win32Exception or NotSupportedException)
            {
                sb.Append(";ip=?");
            }
        }
        return sb.Length > MaximumDetailLength ? sb.ToString(0, MaximumDetailLength) : sb.ToString();
    }

    internal static void WriteMarker(string path, string? content = null)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        if (!string.IsNullOrEmpty(content))
        {
            var bytes = Encoding.UTF8.GetBytes(content.Length > MaximumDetailLength ? content[..MaximumDetailLength] : content);
            stream.Write(bytes);
        }
        stream.Flush(flushToDisk: true);
    }

    private static int TryGetCurrentSessionId()
    {
        try
        {
            using var current = Process.GetCurrentProcess();
            return current.SessionId;
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return -1;
        }
    }
}
