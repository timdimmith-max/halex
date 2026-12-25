using System.Diagnostics;
using Halex.Config;
using Serilog;

namespace Halex.Core;

/// <param name="Housekeeping">background pruning of old versions and caches; a process that exits right after launching must wait for it</param>
public sealed record LaunchOutcome(Process Player, string VersionGuid, IReadOnlyList<string> Notices, Task Housekeeping);

/// <summary>Everything the pipeline reads/writes. App and CLI build one of these from their ConfigStores.</summary>
public sealed class LaunchContext
{
    public required Paths Paths { get; init; }
    public required Settings Settings { get; init; }
    public required FlagsFile Flags { get; init; }
    public required IReadOnlyList<Profile> Profiles { get; init; }
    public required StateFile State { get; init; }
    public required ModsManifest Mods { get; init; }
    public required Action SaveState { get; init; }
    public required Action SaveMods { get; init; }
    public required HttpClient Http { get; init; }
    /// <summary>Test hook: replace the CDN bases / version hosts.</summary>
    public IReadOnlyList<Uri>? MirrorOverride { get; init; }
    public IReadOnlyList<string>? VersionHostsOverride { get; init; }
    public RetryPolicy? Retry { get; init; }
    /// <summary>Version lookup started while the app was still starting (hides ~250 ms of network latency). Used once if present.</summary>
    public Task<ResolvedVersion>? Prefetched { get; init; }
    /// <summary>Re-reads the signed notice; it may tell us where a brand-new Roblox package goes.</summary>
    public Func<CancellationToken, Task>? RefreshCompat { get; init; }
}

/// <summary>ARCHITECTURE §5 stages 6–15 as one headless, cancellable pipeline.</summary>
public static class LaunchPipeline
{
    public static async Task<LaunchOutcome> RunAsync(LaunchContext cx, LaunchRequest req, bool safe, IProgress<InstallProgress>? progress, CancellationToken ct)
    {
        var s = cx.Settings; var notices = new List<string>();
        bool Off(string feature) => cx.State.Compat?.Off(feature) == true; // signed kill switch (SECURITY §9)
        var store = new VersionStore(cx.Paths);
        var guid = await EnsureInstalledAsync(cx, store, progress, notices, ct);

        var dir = cx.Paths.Version(guid);
        var hashes = new HashCache(Path.Combine(cx.Paths.Cache, "hashcache.json"));
        var mods = new ModEngine(cx.Paths, cx.Mods, cx.SaveMods, hashes);
        try
        {
            // 13: flags (safe mode = vanilla: remove file). What will really be written is validated: disabled flags don't matter, profiles do.
            var wire = safe || !s.Flags.Enabled || Off("flags") ? new() : ProfileResolver.Resolve(cx.Flags, cx.Profiles, req.PlaceId);
            var errors = FlagValidator.ValidateAll(wire.ToDictionary(kv => kv.Key, kv => new FlagEntry { Value = kv.Value })).Where(i => i.Severity == Severity.Error).ToList();
            if (errors.Count > 0 && !s.Launch.LaunchAnywayOnFlagError) throw new HalexException("HLX-FLG-001", $"{errors.Count} invalid flag(s)");
            if (errors.Count > 0) { notices.Add($"{errors.Count} invalid flag(s) skipped"); wire = new SortedDictionary<string, string>(wire.Where(kv => errors.All(e => e.Flag != kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal); }
            FlagWriter.Write(dir, wire);

            // 14: mods (safe mode first reverts so vanilla is truly vanilla)
            mods.SyncPacks();
            var rep = mods.Reconcile(guid, revertOnly: safe || !s.Mods.Enabled || Off("mods"));
            foreach (var w in rep.Warnings) notices.Add("mod: " + w);
            Log.Information("Mods applied={A} reverted={R} unchanged={U} warnings={W}", rep.Applied, rep.Reverted, rep.Unchanged, rep.Warnings.Count);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Warning(e, "Flag/mod stage failed; launching anyway");
            notices.Add("custom flags/mods could not be applied: " + e.Message);
        }

        var player = PlayerLauncher.Launch(cx.Paths, guid, req);
        if (req.Dropped.Count > 0) Log.Information("Link fields left out: {F}", string.Join(", ", req.Dropped));
        lock (cx.State)
        {
            var iv = cx.State.InstalledVersions.FirstOrDefault(v => v.Guid == guid);
            if (iv is not null) iv.LastLaunchedAt = DateTime.UtcNow.ToString("o");
            cx.State.CurrentVersion = guid; cx.State.LastNotices = [.. notices];
        }
        cx.SaveState();
        Log.Information("Player started pid={Pid} version={V} request={R}", player.Id, guid, req);

        return new(player, guid, notices, s.Versions.PruneAfterLaunch ? Task.Run(() => PruneAfter(cx, store, guid)) : Task.CompletedTask);
    }

    private static async Task<string> EnsureInstalledAsync(LaunchContext cx, VersionStore store, IProgress<InstallProgress>? progress, List<string> notices, CancellationToken ct)
    {
        var s = cx.Settings;
        var resolver = new VersionResolver(cx.Http, cx.VersionHostsOverride);
        string guid, prefix; string channel = cx.State.Compat?.Off("channels") == true ? "LIVE" : s.Launch.Channel;
        try
        {
            progress?.Report(new("Checking version", 0, 0, 0, 0));
            var r = cx.Prefetched is { } pre ? await pre.WaitAsync(ct) : await resolver.ResolveAsync(channel, s.Launch.ChannelFallbackToProduction, ct);
            guid = r.Guid; channel = r.Channel;
            if (r.FromFallbackChannel) notices.Add($"channel '{s.Launch.Channel}' unavailable; using LIVE");
            lock (cx.State) cx.State.LastKnownLatest[channel] = new() { Guid = guid, CheckedAt = DateTime.UtcNow.ToString("o") };
        }
        catch (DownloadException e)
        {
            // offline/blocked: launch what we have rather than nothing (Roblox itself may refuse an outdated client)
            var have = cx.State.CurrentVersion is { } c && store.IsComplete(c) ? c : store.List().FirstOrDefault();
            if (have is null) throw;
            Log.Warning(e, "Version check failed; using installed {V}", have);
            notices.Add("could not check for updates; launching installed version");
            return have;
        }
        if (store.IsComplete(guid)) return guid;

        prefix = VersionResolver.ChannelPrefix(channel);
        var bases = cx.MirrorOverride ?? s.Download.Mirrors.Select(HostToUri).ToList();
        var d = s.Download;
        var retry = cx.Retry ?? new RetryPolicy(Math.Clamp(d.RetryAttempts, 1, 6), 2, null, TimeSpan.FromSeconds(Math.Clamp(d.StallSeconds, 5, 120)));
        var limiter = d.BandwidthLimitKBps > 0 ? new RateLimiter(d.BandwidthLimitKBps * 1024L) : null;
        var selector = new MirrorSelector(bases); selector.Load(cx.State.MirrorHealth);
        var dl = new Downloader(cx.Http, selector, retry, requireHttps: cx.MirrorOverride is null, limiter);
        progress?.Report(new("Fetching manifest", 0, 0, 0, 0));
        var text = await dl.FetchTextAsync($"{prefix}{guid}-rbxPkgManifest.txt", ct);
        var records = PackageManifest.Parse(text);
        try { Directory.CreateDirectory(ManifestDir(cx.Paths)); File.WriteAllText(Path.Combine(ManifestDir(cx.Paths), guid + ".txt"), text); } catch (IOException) { } // lets cache pruning know which zips a version needs

        // test CDNs (MirrorOverride) serve fake packages; a client from the real one must be signed by Roblox
        Func<string, bool>? trusted = cx.MirrorOverride is null ? f => Authenticode.SignedBy(f, "Roblox Corporation") : null;
        Task<bool> Install() => new Installer(cx.Paths, store, new PackageCache(Path.Combine(cx.Paths.Cache, "Packages")), dl, cx.State.Compat?.Packages, trusted)
            .InstallAsync(guid, prefix, records, s.Download.MaxParallel, progress, ct);
        bool did;
        try { did = await Install(); }
        catch (UnknownPackageException e) when (cx.RefreshCompat is not null)
        {
            Log.Warning("{E}; looking for an updated package list", e.Message);
            await cx.RefreshCompat(ct);
            did = await Install();
        }
        lock (cx.State)
        {
            foreach (var (host, h) in selector.Snapshot()) cx.State.MirrorHealth[host] = h; // persisted: next launch starts with the fastest mirror
            if (did || cx.State.InstalledVersions.All(v => v.Guid != guid))
            {
                cx.State.InstalledVersions.RemoveAll(v => v.Guid == guid);
                cx.State.InstalledVersions.Add(new() { Guid = guid, Channel = channel, InstalledAt = DateTime.UtcNow.ToString("o"), SizeBytes = records.Sum(r => r.Size) });
            }
        }
        cx.SaveState();
        return guid;
    }

    private static string ManifestDir(Paths p) => Path.Combine(p.Cache, "manifests");

    /// <summary>
    /// Keep cached zips only for the newest N installed versions (enables delta updates without hoarding ~250 MB per version).
    /// Prunes nothing if any kept version's manifest is unknown.
    /// </summary>
    public static int PruneCache(Paths paths, VersionStore store, int keepVersions)
    {
        var keep = store.List().Take(Math.Max(1, keepVersions)).ToList();
        var md5 = new HashSet<string>();
        foreach (var g in keep)
        {
            var f = Path.Combine(ManifestDir(paths), g + ".txt");
            if (!File.Exists(f)) return 0;
            try { foreach (var r in PackageManifest.Parse(File.ReadAllText(f))) md5.Add(r.Md5); } catch (ManifestFormatException) { return 0; }
        }
        var cache = new PackageCache(Path.Combine(paths.Cache, "Packages"));
        var before = cache.SizeBytes(); cache.Prune(md5);
        if (Directory.Exists(ManifestDir(paths)))
            foreach (var f in Directory.EnumerateFiles(ManifestDir(paths), "*.txt").Where(f => !keep.Contains(Path.GetFileNameWithoutExtension(f)))) try { File.Delete(f); } catch (IOException) { }
        var dl = Path.Combine(paths.Temp, "dl");
        if (Directory.Exists(dl)) foreach (var f in Directory.EnumerateFiles(dl, "*.part").Where(f => File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-7))) try { File.Delete(f); } catch (IOException) { }
        return (int)((before - cache.SizeBytes()) >> 20);
    }

    /// <summary>Mirror hosts from config must be *.rbxcdn.com (SECURITY T8): a hand-edited evil host is rejected here.</summary>
    public static Uri HostToUri(string host)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(host, @"^[a-z0-9-]+\.rbxcdn\.com$")) throw new HalexException("HLX-CFG-001", $"mirror '{host}' is not an rbxcdn.com host");
        return new Uri($"https://{host}/");
    }

    private static void PruneAfter(LaunchContext cx, VersionStore store, string current)
    {
        try
        {
            var keep = store.List().Take(Math.Max(0, cx.Settings.Versions.Keep) + 1).Append(current).ToHashSet();
            var gone = store.Prune(keep);
            lock (cx.State) foreach (var g in gone) cx.State.InstalledVersions.RemoveAll(v => v.Guid == g);
            if (gone.Count > 0) cx.SaveState();
            new ModEngine(cx.Paths, cx.Mods, cx.SaveMods).PruneBackups(store.List().ToHashSet());
            var freed = PruneCache(cx.Paths, store, cx.Settings.Download.PackageCacheVersions);
            if (freed > 0) Log.Information("Package cache pruned: {MB} MB freed", freed);
        }
        catch (Exception e) { Log.Warning(e, "prune failed"); }
    }
}
