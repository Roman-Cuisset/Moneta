using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Moneta.Localization;
using Moneta.UpdateHost;
using Moneta.Updates;

if (!UpdateHostSupport.TryParseArgs(args, out var request))
    return 2;

var stage = new UpdateStage(request.Id);
if (!string.Equals(Environment.ProcessPath, stage.Helper, StringComparison.OrdinalIgnoreCase) ||
    !OperatingSystem.IsWindows() || RuntimeInformation.OSArchitecture != Architecture.X64)
    return 2;

if (UpdateStage.IsReparsePoint(stage.StagingRoot) || UpdateStage.IsReparsePoint(stage.Directory))
    return 6;

try
{
    using var started = new FileStream(stage.Started, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    started.Flush(flushToDisk: true);
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException)
{
    return 6;
}

if (!WaitForParentExit(request, stage, UpdateHostSupport.DefaultParentWaitTimeout))
    return 3;

if (!File.Exists(stage.Ready)) return 3;
var (result, detail) = Install(stage, request.ParentPid);
try
{
    UpdateHostSupport.WriteMarker(stage.Result, result);
    if (!string.IsNullOrWhiteSpace(detail))
    {
        try { UpdateHostSupport.WriteMarker(stage.Detail, detail); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
    var app = new ProcessStartInfo(UpdateChannel.InstalledExecutable)
    {
        UseShellExecute = true,
        WorkingDirectory = UpdateChannel.InstallDirectory
    };
    app.ArgumentList.Add("--update-result");
    app.ArgumentList.Add(stage.Id);
    using var restarted = Process.Start(app);
    if (restarted is null) throw new InvalidOperationException();
    return result == "installed" ? 0 : 4;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception)
{
    L.SetLanguage(Environment.GetEnvironmentVariable(UpdateChannel.HelperLanguageVariable));
    _ = MessageBoxW(nint.Zero, L.Get("Updates.CannotRestartMoneta"), L.Get("Updates.MonetaUpdate"), 0x30);
    return 5;
}

static bool WaitForParentExit(UpdateHostRequest request, UpdateStage stage, TimeSpan timeout)
{
    try
    {
        using var parent = FindParent(request.ParentPid);
        if (parent is null) return true;
        if (parent.HasExited) return true;
        if (parent.StartTime.ToUniversalTime().Ticks != request.ParentStartTicks) return true;
        return parent.WaitForExit((int)Math.Clamp(timeout.TotalMilliseconds, 1, int.MaxValue));
    }
    catch (Exception error) when (error is InvalidOperationException or Win32Exception)
    {
        // If parent access failed transiently, still require the explicit close authorization marker.
        return File.Exists(stage.Ready);
    }
}

static Process? FindParent(int pid)
{
    try { return Process.GetProcessById(pid); }
    catch (ArgumentException) { return null; }
}

static (string Result, string? Detail) Install(UpdateStage stage, int parentPid)
{
    var watch = Stopwatch.StartNew();
    int? zoneId = null;
    try
    {
        using var manifestFile = new FileStream(stage.Envelope, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (manifestFile.Length is <= 0 or > UpdateManifest.MaximumEnvelopeBytes)
            return ("invalid", "envelope-size");
        var envelope = new byte[manifestFile.Length];
        manifestFile.ReadExactly(envelope);
        var manifest = UpdateChannel.Current.Verify(envelope);
        var file = FileVersionInfo.GetVersionInfo(UpdateChannel.InstalledExecutable);
        var previous = new Version(file.FileMajorPart, file.FileMinorPart, file.FileBuildPart);
        if (!manifest.IsNewerThan(previous) || !UpdateManifest.TryVersion(manifest.Version, out var expected))
            return ("invalid", "manifest-version");

        // Open without write or delete sharing, keeping the authenticated bytes stable through launch.
        using var verified = UpdateClient.OpenVerifiedInstaller(stage.Installer, manifest);
        zoneId = UpdateHostSupport.ReadZoneId(stage.Installer);
        var installer = new ProcessStartInfo(stage.Installer)
        {
            UseShellExecute = true,
            WorkingDirectory = stage.Directory
        };
        foreach (var option in UpdateHostSupport.BuildInstallerArguments(stage))
            installer.ArgumentList.Add(option);
        using var process = Process.Start(installer);
        if (process is null)
            return ("failed", UpdateHostSupport.BuildDiagnostics("installer-null", stage, parentPid, watch.ElapsedMilliseconds, zoneId: zoneId));
        if (!process.WaitForExit((int)UpdateHostSupport.DefaultInstallerTimeout.TotalMilliseconds))
            return ("failed", UpdateHostSupport.BuildDiagnostics("installer-timeout", stage, parentPid, watch.ElapsedMilliseconds, process, zoneId));
        if (process.ExitCode == 3010) return ("restart", null);
        if (process.ExitCode != 0)
            return ("failed", UpdateHostSupport.BuildDiagnostics($"installer-exit={process.ExitCode}", stage, parentPid, watch.ElapsedMilliseconds, process, zoneId));
        return UpdateClient.MatchesVersion(UpdateChannel.InstalledExecutable, expected)
            ? ("installed", null)
            : ("failed", UpdateHostSupport.BuildDiagnostics("version-mismatch", stage, parentPid, watch.ElapsedMilliseconds, process, zoneId));
    }
    catch (Win32Exception error) when (error.NativeErrorCode == 1223)
    {
        return ("cancelled", "win32=1223");
    }
    catch (Win32Exception error)
    {
        return ("failed", UpdateHostSupport.BuildDiagnostics($"win32={error.NativeErrorCode}", stage, parentPid, watch.ElapsedMilliseconds, zoneId: zoneId));
    }
    catch (InvalidDataException) { return ("invalid", "integrity"); }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
    {
        return ("failed", UpdateHostSupport.BuildDiagnostics(error.GetType().Name, stage, parentPid, watch.ElapsedMilliseconds, zoneId: zoneId));
    }
}

[DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
static extern int MessageBoxW(nint window, string message, string caption, uint type);
