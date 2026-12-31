namespace Moneta.Updates;

public sealed class UpdateStage
{
    public static readonly TimeSpan DefaultStaleAge = TimeSpan.FromDays(7);
    private readonly string _stagingRoot;

    public UpdateStage(Guid id) : this(id, UpdateChannel.StagingRoot) { }

    internal UpdateStage(Guid id, string stagingRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingRoot);
        GuidId = id;
        _stagingRoot = stagingRoot;
    }

    public Guid GuidId { get; }
    public string Id => GuidId.ToString("N");
    public string StagingRoot => _stagingRoot;
    public string Directory => Path.Combine(_stagingRoot, Id);
    public string Installer => Path.Combine(Directory, "setup.exe");
    public string Envelope => Path.Combine(Directory, UpdateManifest.EnvelopeName);
    public string Helper => Path.Combine(Directory, "Moneta.UpdateHost.exe");
    public string Started => Path.Combine(Directory, "started");
    public string Ready => Path.Combine(Directory, "ready");
    public string Result => Path.Combine(Directory, "result");
    public string Detail => Path.Combine(Directory, "detail");
    public string InstallerLog => Path.Combine(Directory, "inno.log");

    public static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.Exists(path) || System.IO.Directory.Exists(path)) &&
                File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public void Clean()
    {
        if (IsReparsePoint(_stagingRoot) || IsReparsePoint(Directory)) return;
        if (!System.IO.Directory.Exists(Directory)) return;
        foreach (var path in new[] { Installer, Envelope, Helper, Started, Ready, Result, Detail, InstallerLog })
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        try { System.IO.Directory.Delete(Directory); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static int SweepStale(TimeSpan? maxAge = null, Guid? excludeId = null) =>
        SweepStale(UpdateChannel.StagingRoot, maxAge ?? DefaultStaleAge, excludeId);

    internal static int SweepStale(string stagingRoot, TimeSpan maxAge, Guid? excludeId = null, DateTimeOffset? utcNow = null)
    {
        if (!System.IO.Directory.Exists(stagingRoot) || IsReparsePoint(stagingRoot)) return 0;
        var cutoff = (utcNow ?? DateTimeOffset.UtcNow) - maxAge;
        var removed = 0;
        IEnumerable<string> directories;
        try { directories = System.IO.Directory.EnumerateDirectories(stagingRoot); }
        catch (IOException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }

        foreach (var dir in directories)
        {
            var name = Path.GetFileName(dir);
            if (!Guid.TryParseExact(name, "N", out var candidateId)) continue;
            if (excludeId is { } active && candidateId == active) continue;
            if (IsReparsePoint(dir)) continue;

            DateTime lastWriteUtc;
            try
            {
                lastWriteUtc = System.IO.Directory.GetLastWriteTimeUtc(dir);
                foreach (var file in System.IO.Directory.EnumerateFiles(dir))
                {
                    var fileWrite = File.GetLastWriteTimeUtc(file);
                    if (fileWrite > lastWriteUtc) lastWriteUtc = fileWrite;
                }
            }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }

            if (new DateTimeOffset(DateTime.SpecifyKind(lastWriteUtc, DateTimeKind.Utc)) > cutoff) continue;

            // Never clean a stage if any file inside is currently locked by an active instance.
            var stage = new UpdateStage(candidateId, stagingRoot);
            stage.Clean();
            if (!System.IO.Directory.Exists(dir)) removed++;
        }
        return removed;
    }
}
