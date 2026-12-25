using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Halex.Config;

public interface IVersioned
{
    int SchemaVersion { get; set; }
}

/// <summary>Unknown properties survive a round-trip so a newer file isn't destroyed by an older build.</summary>
public abstract class VersionedBase : IVersioned
{
    public int SchemaVersion { get; set; } = 1;
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

// ---------- settings.json ----------
public sealed class Settings : VersionedBase
{
    public const int Current = 1;
    public GeneralS General { get; set; } = new();
    public LaunchS Launch { get; set; } = new();
    public DownloadS Download { get; set; } = new();
    public VersionsS Versions { get; set; } = new();
    public ToggleS Flags { get; set; } = new();
    public ToggleS Mods { get; set; } = new();
    public IntegrationsS Integrations { get; set; } = new();
    public RegistryS Registry { get; set; } = new();
    public UpdatesS Updates { get; set; } = new();
    public DiagnosticsS Diagnostics { get; set; } = new();
}

public sealed class GeneralS
{
    public string Language { get; set; } = "en-US";
    public string Theme { get; set; } = "dark";        // dark | light | system
    public string Accent { get; set; } = "orange";     // orange | system
    public bool CloseToTray { get; set; }               // off by default: closing the window quits
    public bool TrayWhilePlaying { get; set; }          // off by default: staying resident costs ~18 MB and disables the no-window fast path
}
public sealed class LaunchS
{
    public string ShowDialog { get; set; } = "whenWorking"; // always | whenWorking | never
    public int DialogDelayMs { get; set; } = 250;
    public string Channel { get; set; } = "LIVE";
    public bool ChannelFallbackToProduction { get; set; } = true;
    public bool LaunchAnywayOnFlagError { get; set; } = true;
    public bool StrictUri { get; set; } = true;          // true: unknown link fields are dropped; false: passed through to Roblox
}
public sealed class DownloadS
{
    public int MaxParallel { get; set; } = 4;
    public int BandwidthLimitKBps { get; set; }          // 0 = unlimited
    public int RetryAttempts { get; set; } = 3;          // per mirror
    public int StallSeconds { get; set; } = 15;          // no bytes for this long => abort attempt
    public int PackageCacheVersions { get; set; } = 1;   // keep cached zips for this many newest versions (enables delta updates)
    public List<string> Mirrors { get; set; } = ["setup.rbxcdn.com", "setup-aws.rbxcdn.com", "setup-ak.rbxcdn.com"];
}
public sealed class VersionsS { public int Keep { get; set; } = 1; public bool PruneAfterLaunch { get; set; } = true; public bool TrimMemoryWhileIdle { get; set; } = true; }
public sealed class ToggleS { public bool Enabled { get; set; } = true; }
public sealed class IntegrationsS
{
    public ToggleS GameInfoLookup { get; set; } = new();
    public DiscordS DiscordRpc { get; set; } = new();
    public RegionS ServerRegionLookup { get; set; } = new();
    public HistoryS SessionHistory { get; set; } = new();
    public MultiS MultiInstance { get; set; } = new();
}
public sealed class DiscordS
{
    public bool Enabled { get; set; }
    public bool ShowGameName { get; set; } = true;
    public bool ShowJoinButton { get; set; }
    public bool ShowServerRegion { get; set; }
    public bool HidePrivateServers { get; set; } = true;
}
public sealed class RegionS { public bool Enabled { get; set; } }
public sealed class HistoryS { public bool Enabled { get; set; } /* off: watching keeps Halex resident */ public int MaxEntries { get; set; } = 500; }
public sealed class MultiS { public bool Enabled { get; set; } public string? AcknowledgedAt { get; set; } }
public sealed class RegistryS
{
    public bool HandleRobloxPlayer { get; set; } = true;
    public bool HandleRoblox { get; set; } = true;
    public bool AutoRepair { get; set; } = true;
}
public sealed class UpdatesS { public bool Enabled { get; set; } = true; public string Channel { get; set; } = "stable"; public string? SkipVersion { get; set; } }
public sealed class DiagnosticsS { public string LogLevel { get; set; } = "Information"; public int RetainDays { get; set; } = 14; }

// ---------- flags.json ----------
public sealed class FlagsFile : VersionedBase
{
    public const int Current = 1;
    public EngineSettings Engine { get; set; } = new();
    public List<string> AppliedPresets { get; set; } = [];
    public Dictionary<string, FlagEntry> Flags { get; set; } = new(StringComparer.Ordinal);
}
public sealed class FlagEntry
{
    public JsonNode? Value { get; set; }
    public bool Enabled { get; set; } = true;
    public string Source { get; set; } = "user"; // user | import | preset:<id>
    public string Note { get; set; } = "";
}

// ---------- profiles/*.json ----------
public sealed class Profile : VersionedBase
{
    public const int Current = 1;
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public int Priority { get; set; }
    public ProfileMatch Match { get; set; } = new();
    public Dictionary<string, FlagEntry> Overrides { get; set; } = new(StringComparer.Ordinal);
    public List<string> Removals { get; set; } = [];
}
public sealed class ProfileMatch { public List<long> PlaceIds { get; set; } = []; public List<long> UniverseIds { get; set; } = []; }

// ---------- state.json ----------
public sealed class StateFile : VersionedBase
{
    public const int Current = 1;
    public string? CurrentVersion { get; set; }
    public List<InstalledVersion> InstalledVersions { get; set; } = [];
    public Dictionary<string, LatestInfo> LastKnownLatest { get; set; } = [];
    public Dictionary<string, MirrorHealth> MirrorHealth { get; set; } = [];
    public RegistryState Registry { get; set; } = new();
    public SelfUpdateState SelfUpdate { get; set; } = new();
    public CompatState? Compat { get; set; }
    public string? FirstRunCompletedAt { get; set; }
    /// <summary>Problems of the most recent launch (skipped mods, dropped flags): launches have no window, so Home shows them later.</summary>
    public List<string> LastNotices { get; set; } = [];
}
public sealed class InstalledVersion
{
    public string Guid { get; set; } = "";
    public string Channel { get; set; } = "LIVE";
    public string InstalledAt { get; set; } = "";
    public long SizeBytes { get; set; }
    public string? LastLaunchedAt { get; set; }
}
public sealed class LatestInfo { public string Guid { get; set; } = ""; public string CheckedAt { get; set; } = ""; }
public sealed class MirrorHealth { public int ConsecutiveFailures { get; set; } public string? CooldownUntil { get; set; } public double EwmaKBps { get; set; } }
public sealed class RegistryState
{
    public string? RegisteredAt { get; set; }
    public string? ExePath { get; set; }
    /// <summary>Written once per scheme; never overwritten while present (so repairs don't clobber the original owner).</summary>
    public Dictionary<string, RegistryBackup> Backup { get; set; } = [];
    /// <summary>UTC times of recent automatic repairs: several in a week means another launcher is competing for the links.</summary>
    public List<string> RecentRepairs { get; set; } = [];
    /// <summary>Command of the launcher Halex stopped fighting with; null when there is no conflict.</summary>
    public string? ContestedBy { get; set; }
}
public sealed class RegistryBackup
{
    public bool Existed { get; set; }
    public string? Default { get; set; }
    public bool UrlProtocolPresent { get; set; }
    public string? Command { get; set; }
    public string? Icon { get; set; }
}
public sealed class SelfUpdateState
{
    public string? LastCheckAt { get; set; } public string? Etag { get; set; } public string? LastGood { get; set; }
    /// <summary>Set when a new build was swapped in and not yet proven healthy; drives automatic rollback.</summary>
    public string? PendingFrom { get; set; }
    public int StartAttempts { get; set; }
    /// <summary>Version that failed to start and was rolled back: never offered automatically again.</summary>
    public string? RolledBack { get; set; }
}

/// <summary>Last signature-verified kill-switch notice from the Halex release (features Roblox policy changes forced us to turn off).</summary>
public sealed class CompatState
{
    public List<string> Disable { get; set; } = [];
    public string? Message { get; set; }
    public string? CheckedAt { get; set; }
    /// <summary>Destinations for Roblox packages newer than this Halex build (zip name → folder under the version).</summary>
    public Dictionary<string, string> Packages { get; set; } = [];
    public bool Off(string feature) => Disable.Contains(feature, StringComparer.OrdinalIgnoreCase);
}

// ---------- mods_manifest.json ----------
public sealed class ModsManifest : VersionedBase
{
    public const int Current = 1;
    public List<ModPack> Packs { get; set; } = [];
    public List<ModProfile> Profiles { get; set; } = [];
    public string? ActiveProfile { get; set; }
    public AppliedMods? Applied { get; set; }
}
public sealed class ModPack
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; }
    public int Priority { get; set; } = 10;
    /// <summary>Relative paths (backslash) inside the pack that are switched off individually.</summary>
    public List<string> DisabledFiles { get; set; } = [];
}

/// <summary>A named mod setup: which packs are on and in what order. Switching profiles rewrites pack Enabled/Priority.</summary>
public sealed class ModProfile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<ModProfilePack> Packs { get; set; } = [];
}
public sealed class ModProfilePack { public string Id { get; set; } = ""; public int Priority { get; set; } = 10; public List<string> DisabledFiles { get; set; } = []; }
public sealed class AppliedMods
{
    public string Version { get; set; } = "";
    public string AppliedAt { get; set; } = "";
    public string State { get; set; } = "committed"; // pending | committed
    public List<AppliedFile> Files { get; set; } = [];
}
public sealed class AppliedFile
{
    public string Rel { get; set; } = "";
    public string Pack { get; set; } = "";
    public string ModSha256 { get; set; } = "";
    public string? OrigSha256 { get; set; }
    public string? Backup { get; set; }
    public string Status { get; set; } = "applied";
}
