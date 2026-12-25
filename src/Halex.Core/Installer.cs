using System.Text.Json;

namespace Halex.Core;

public sealed record InstallProgress(string Stage, long BytesDone, long BytesTotal, int PackagesDone, int PackagesTotal);

/// <summary>Transactional install: download (cached) → extract to .staging → marker → atomic rename (ARCHITECTURE §8).</summary>
public sealed class Installer(Paths paths, VersionStore store, PackageCache cache, Downloader dl,
    IReadOnlyDictionary<string, string>? mapOverride = null, Func<string, bool>? trusted = null)
{
    /// <returns>true if this call installed, false if the version was already complete (e.g. another process won the race).</returns>
    public async Task<bool> InstallAsync(string guid, string channelPrefix, IReadOnlyList<PackageRecord> records, int maxParallel,
        IProgress<InstallProgress>? progress, CancellationToken ct)
    {
        if (store.IsComplete(guid)) return false;
        Directory.CreateDirectory(Path.Combine(paths.Versions, ".locks"));
        using var installLock = await AcquireLockAsync(Path.Combine(paths.Versions, ".locks", guid + ".lock"), ct);
        if (store.IsComplete(guid)) return false; // someone else finished while we waited

        var pkgs = records.Where(r => !PackageMap.IsIgnored(r.Name)).ToList();
        foreach (var p in pkgs) PackageMap.Resolve(p.Name, mapOverride); // fail closed on unknown names BEFORE downloading anything

        var missing = pkgs.Where(p => cache.TryGet(p.Md5) is null).ToList();
        CheckDisk(missing.Sum(p => p.PackedSize) + pkgs.Sum(p => p.Size) * 11 / 10);

        long total = missing.Sum(p => p.PackedSize), done = 0; var pkgDone = 0;
        void Report(string stage) => progress?.Report(new(stage, Math.Max(0, Interlocked.Read(ref done)), total, pkgDone, pkgs.Count));
        var bytes = new Progress<long>(d => { Interlocked.Add(ref done, d); Report("Downloading"); });
        Report("Downloading");

        var tmp = Path.Combine(paths.Temp, "dl");
        // adaptive parallelism: the first 429/403/503 permanently drops this install to 2 concurrent downloads
        var degree = Math.Clamp(maxParallel, 1, 8);
        var gate = new SemaphoreSlim(degree); var throttled = 0;
        void OnLimited()
        {
            if (degree > 2 && Interlocked.Exchange(ref throttled, 1) == 0)
                _ = Task.Run(async () => { for (var i = 0; i < degree - 2; i++) await gate.WaitAsync(); });
        }
        dl.RateLimited += OnLimited;
        try
        {
            await Parallel.ForEachAsync(missing, new ParallelOptions { MaxDegreeOfParallelism = degree, CancellationToken = ct }, async (p, t) =>
            {
                await gate.WaitAsync(t);
                try
                {
                    var f = await dl.DownloadAsync(channelPrefix + guid + "-" + p.Name, p, tmp, new SyncProgress(bytes), t);
                    cache.Add(f, p.Md5);
                }
                finally { gate.Release(); }
            });
        }
        finally { dl.RateLimited -= OnLimited; }

        var staging = Path.Combine(paths.Versions, ".staging-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(staging);
            await File.WriteAllTextAsync(Path.Combine(staging, ".halex-install.json"), JsonSerializer.Serialize(new { guid, pid = Environment.ProcessId, startedAt = DateTime.UtcNow }), ct);
            await Parallel.ForEachAsync(pkgs, new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount), CancellationToken = ct }, (p, t) =>
            {
                var zip = cache.TryGet(p.Md5) ?? throw new HalexException("HLX-INS-002", $"{p.Name} vanished from cache");
                var dest = Path.Combine(staging, PackageMap.Resolve(p.Name, mapOverride));
                SafeExtractor.Extract(zip, dest, ExtractLimits.Package(p.Size), t);
                Interlocked.Increment(ref pkgDone); Report("Extracting");
                return ValueTask.CompletedTask;
            });

            File.Delete(Path.Combine(staging, ".halex-install.json"));
            if (!File.Exists(Path.Combine(staging, VersionStore.PlayerExe))) throw new HalexException("HLX-INS-003", "RobloxPlayerBeta.exe missing after extraction");
            if (trusted is not null && !trusted(Path.Combine(staging, VersionStore.PlayerExe))) throw new HalexException("HLX-INS-030", "RobloxPlayerBeta.exe is not signed by Roblox; refusing to install it");
            await File.WriteAllTextAsync(Path.Combine(staging, "AppSettings.xml"),
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Settings>\n\t<ContentFolder>content</ContentFolder>\n\t<BaseUrl>http://www.roblox.com</BaseUrl>\n</Settings>\n", ct);
            Directory.CreateDirectory(Path.Combine(staging, "ClientSettings"));
            await File.WriteAllTextAsync(Path.Combine(staging, VersionStore.Marker),
                JsonSerializer.Serialize(new CompleteMarker(guid, DateTime.UtcNow.ToString("o"), pkgs.Sum(p => p.Size))), ct);

            Report("Finalizing");
            await MoveWithRetryAsync(staging, paths.Version(guid), ct);
            return true;
        }
        catch { try { Directory.Delete(staging, true); } catch (IOException) { } throw; }
    }

    /// <summary>AV/indexers routinely hold fresh exe/dll handles → sharing violations on rename. Bounded retry (~5 s).</summary>
    private async Task MoveWithRetryAsync(string from, string to, CancellationToken ct)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                if (Directory.Exists(to))
                {
                    var theirs = store.IsComplete(Path.GetFileName(to));
                    if (theirs) { Directory.Delete(from, true); return; }
                    Directory.Move(to, Path.Combine(paths.Versions, $".trash-{Guid.NewGuid():N}")); // corrupt leftover
                }
                Directory.Move(from, to);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 10) { await Task.Delay(500, ct); }
        }
    }

    private void CheckDisk(long need)
    {
        try
        {
            var free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(paths.Root))!).AvailableFreeSpace;
            if (free < need) throw new HalexException("HLX-INS-020", $"not enough disk space: need {need >> 20} MB, have {free >> 20} MB");
        }
        catch (ArgumentException) { }
    }

    private static async Task<IDisposable> AcquireLockAsync(string path, CancellationToken ct)
    {
        for (var waited = 0; ; waited++)
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
            catch (IOException) when (waited < 2000) { await Task.Delay(300, ct); }
        }
    }

    private sealed class SyncProgress(IProgress<long> inner) : IProgress<long> { public void Report(long v) => inner.Report(v); }
}
