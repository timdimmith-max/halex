using System.Net.Http;
using Halex.Config;
using Serilog;

namespace Halex.Core;

/// <summary>Process-wide services: paths, config stores, HTTP. Single writer for config (the leader process).</summary>
public sealed class AppHost
{
    public static AppHost Instance { get; private set; } = null!;
    public const string DiscordAppId = "1583171528567164950";
    public static string Version => (System.Reflection.Assembly.GetEntryAssembly() ?? typeof(AppHost).Assembly).GetName().Version?.ToString(3) ?? "0.0.0";

    private readonly object _l = new();
    public Paths Paths { get; }
    public ConfigStore<Settings> SettingsStore { get; }
    public ConfigStore<FlagsFile> FlagsStore { get; }
    public ConfigStore<StateFile> StateStore { get; }
    public ConfigStore<ModsManifest> ModsStore { get; }
    public List<Profile> Profiles { get; } = [];
    public List<string> Notices { get; } = [];
    public HttpClient Http { get; }

    public Settings Settings => SettingsStore.Value;
    public FlagsFile Flags => FlagsStore.Value;
    public StateFile State => StateStore.Value;
    public ModsManifest Mods => ModsStore.Value;

    private AppHost(Paths paths)
    {
        Paths = paths;
        var bk = Path.Combine(Paths.Config, "backup");
        SettingsStore = new(Path.Combine(Paths.Config, "settings.json"), Settings.Current, bk);
        FlagsStore = new(Path.Combine(Paths.Config, "flags.json"), FlagsFile.Current, bk);
        StateStore = new(Path.Combine(Paths.Config, "state.json"), StateFile.Current, bk);
        ModsStore = new(Path.Combine(Paths.Config, "mods_manifest.json"), ModsManifest.Current, bk);
        SettingsStore.Load(); FlagsStore.Load(); StateStore.Load(); ModsStore.Load();
        foreach (var n in SettingsStore.Notices.Concat(FlagsStore.Notices).Concat(StateStore.Notices).Concat(ModsStore.Notices)) Notices.Add(n);
        LoadProfiles(bk);

        RedactingFileSink.Init(Paths.Logs, Settings.Diagnostics.LogLevel, Settings.Diagnostics.RetainDays);
        var h = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(5), MaxAutomaticRedirections = 5, AutomaticDecompression = System.Net.DecompressionMethods.All };
        Http = new HttpClient(h, true) { Timeout = Timeout.InfiniteTimeSpan }; // per-request timeouts are set where used
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("Halex/" + Version);
        foreach (var n in Notices) Log.Warning("config: {N}", n);
    }

    public static AppHost Create(Paths? paths = null) => Instance = new(paths ?? (Environment.GetEnvironmentVariable("HALEX_ROOT") is { Length: > 0 } r ? new Paths(r) : Paths.Default)); // HALEX_ROOT: sandbox for dev/tests

    private void LoadProfiles(string bk)
    {
        var dir = Path.Combine(Paths.Config, "profiles");
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.EnumerateFiles(dir, "*.json"))
        {
            var s = new ConfigStore<Profile>(f, Profile.Current, bk); var p = s.Load();
            if (p.Id.Length > 0) Profiles.Add(p); Notices.AddRange(s.Notices);
        }
    }

    /// <summary>After uninstall the Config folder may be gone: don't recreate it just to save state.</summary>
    public void SaveStateIfPresent() { if (Directory.Exists(Paths.Config)) SaveState(); }

    public void SaveSettings() { lock (_l) if (!SettingsStore.ReadOnly) SettingsStore.Save(); }
    public void SaveFlags() { lock (_l) if (!FlagsStore.ReadOnly) FlagsStore.Save(); }
    public void SaveState() { lock (_l) if (!StateStore.ReadOnly) StateStore.Save(); }
    public void SaveMods() { lock (_l) if (!ModsStore.ReadOnly) ModsStore.Save(); }

    /// <summary>Which of these flags exist in the installed Roblox build? Null if nothing is installed yet.</summary>
    public IReadOnlyDictionary<string, bool>? CheckFlags(IEnumerable<string> flags)
    {
        var g = State.CurrentVersion; var store = new VersionStore(Paths);
        if (g is null || !store.IsComplete(g)) return null;
        return new ClientFlagIndex(Path.Combine(Paths.Cache)).Check(Paths.Version(g), g, flags);
    }

    /// <summary>Called once the app is proven to start: forget the pending-update marker so no rollback happens.</summary>
    public void MarkHealthy()
    {
        if (State.SelfUpdate.PendingFrom is null && State.SelfUpdate.StartAttempts == 0) return;
        State.SelfUpdate.PendingFrom = null; State.SelfUpdate.StartAttempts = 0; SaveState();
    }

    /// <summary>
    /// Right after an update: count start attempts; a new build that fails to start (managed crash or 3 attempts without ever
    /// becoming healthy) is rolled back to the previous exe. Returns true if it rolled back (caller restarts that exe).
    /// </summary>
    public bool RollbackIfUpdateFailed(bool crashed)
    {
        var su = State.SelfUpdate;
        if (su.PendingFrom is null) return false;
        if (!crashed) { su.StartAttempts++; SaveState(); if (su.StartAttempts <= 2) return false; }
        var exe = Environment.ProcessPath; if (exe is null) return false;
        var ok = SelfUpdater.Rollback(exe);
        su.PendingFrom = null; su.StartAttempts = 0; SaveState();
        Serilog.Log.Warning("Update failed to start; rolled back = {Ok}", ok);
        return ok;
    }

    private Task<ResolvedVersion>? _prefetch;

    /// <summary>Begin the version lookup now (call before UI start-up); the next MakeContext hands it to the pipeline.</summary>
    public void PrefetchVersion() =>
        _prefetch ??= Task.Run(() => new VersionResolver(Http).ResolveAsync(State.Compat?.Off("channels") == true ? "LIVE" : Settings.Launch.Channel, Settings.Launch.ChannelFallbackToProduction, default));

    public LaunchContext MakeContext() => new()
    {
        Prefetched = Interlocked.Exchange(ref _prefetch, null),
        Paths = Paths, Settings = Settings, Flags = Flags, Profiles = Profiles, State = State, Mods = Mods,
        SaveState = SaveState, SaveMods = SaveMods, Http = Http,
    };

    /// <summary>A non-default root (HALEX_ROOT / --root) is a sandbox: it must never touch the real URI handlers either.</summary>
    public bool Sandboxed => !string.Equals(Paths.Root, Paths.Default.Root, StringComparison.OrdinalIgnoreCase);
    private string ClassesPath => Sandboxed ? @"Software\HalexSandbox\Classes" : @"Software\Classes";
    /// <summary>Sandboxes get their own leader mutex/pipe so a test run can never forward into the real Halex.</summary>
    public string CoordSuffix => Sandboxed ? "." + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(Paths.Root.ToLowerInvariant())))[..6] : "";
    public string UninstallKeyPath => Sandboxed ? @"Software\HalexSandbox\Uninstall" : SelfInstall.DefaultUninstallKey;

    public RegistryService Registry => new(Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ClassesPath, true), SelfInstall.TargetExe(Paths));

    public IEnumerable<string> EnabledSchemes =>
        RegistryService.Schemes.Where(s => s == "roblox-player" ? Settings.Registry.HandleRobloxPlayer : Settings.Registry.HandleRoblox);

    /// <summary>Re-claim handlers that Roblox's own updater (or another bootstrapper) took back — only if Halex registered before.</summary>
    public int RepairHandlers()
    {
        if (State.Registry.RegisteredAt is null || !File.Exists(SelfInstall.TargetExe(Paths))) return 0;
        var reg = Registry; var n = 0;
        foreach (var s in EnabledSchemes)
            if (reg.Status(s).State != HandlerState.Registered) { reg.Register(s, State.Registry); n++; Log.Information("Handler {S} repaired", s); }
        if (n > 0) SaveState();
        return n;
    }

    public void RegisterAll()
    {
        var exe = SelfInstall.EnsureCopied(Paths);
        var reg = new RegistryService(Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ClassesPath, true), exe);
        foreach (var s in EnabledSchemes) reg.Register(s, State.Registry);
        // an Inno Setup install already owns the Apps & Features entry (unins000.exe next to the exe): don't add a second one
        if (!File.Exists(Path.Combine(Path.GetDirectoryName(exe)!, "unins000.exe"))) SelfInstall.WriteUninstallEntry(exe, Version, UninstallKeyPath);
        State.FirstRunCompletedAt ??= DateTime.UtcNow.ToString("o");
        SaveState();
        Log.Information("Registered handlers → {Exe}", exe);
    }
}
