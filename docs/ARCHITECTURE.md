# Halex — Architecture

> Status: DRAFT v0.1. Roblox endpoint details are **undocumented and observed**; items marked **[VERIFY: Sx]** must be confirmed by the Phase 0 spikes before code depends on them.

---

## 1. Runtime & packaging

- Language/runtime: C# on **.NET 10 LTS** (ADR-001 **Accepted**; verified 2026-12-17: .NET 8 and 9 both left support 2026-11-10, .NET 10 supported to 2028-11-14; SDK 10.0.404 present on dev machine). Target `net10.0-windows`, `win-x64`.
- UI: WPF, one hand-written `ResourceDictionary`, no third-party UI framework. MVVM-lite (plain `INotifyPropertyChanged`/`ICommand` helpers, no framework).
- JSON: `System.Text.Json` with source generators (AOT-friendly, faster startup).
- HTTP: one shared `HttpClient` over `SocketsHttpHandler` (`PooledConnectionLifetime` 5 min, no cookies); retry/backoff/mirror failover are hand-written in `Downloader`/`MirrorSelector` (§7) — no resilience package.
- Logging: Serilog API with a custom `RedactingFileSink` (daily-rolling text file; every line passes `Redactor.Scrub` before it is written). `Serilog.Sinks.File` is not used — redaction at the sink is the guarantee.
- Discord: `DiscordRichPresence` (Lachee) NuGet (ADR-005); isolated in `Halex.Integrations`.
- Publish: single-file, self-contained, ReadyToRun, compression enabled; `Halex.exe` copied to `%LocalAppData%\Halex\App\` on first run. (WPF does not support trimming — do not enable it.)

## 2. Solution layout

```
Halex.sln
├─ src/
│  ├─ Halex.App/            WPF exe. Entry point, UI, tray, dialogs, DI composition root.
│  ├─ Halex.Core/           Engine. No UI references. Everything needed to install & launch.
│  ├─ Halex.Config/         Models, JSON serialization, migrations, validation, flag catalog.
│  ├─ Halex.Integrations/   Log watcher, Roblox public web APIs, Discord RPC, region lookup.
│  └─ Halex.Cli/            (dev/test harness, ADR-006) console exe over Halex.Core/Config.
├─ tests/
│  └─ Halex.Tests/          xUnit. Unit + integration (local HTTP test server) + fixtures.
├─ schemas/                 *.schema.json generated from Halex.Config models (CI-checked).
├─ docs/
└─ build/                   publish/sign/release scripts, BannedSymbols.txt, analyzers config.
```

**Dependency graph (must stay acyclic; enforced by a test that inspects project references):**

```
Halex.App ───► Halex.Integrations ───► Halex.Core ───► Halex.Config
    │                                      ▲                 ▲
    └──────────────────────────────────────┴─────────────────┘
Halex.Cli  ──► Core, Config, Integrations
Halex.Tests ─► all
```

### 2.1 Responsibilities

| Project | Owns | Must NOT contain |
|---|---|---|
| **Halex.Core** | `Paths`, `VersionResolver`, `PackageManifest`, `PackageMap`, `MirrorSelector`, `Downloader`, `PackageCache`, `SafeExtractor`, `InstallTransaction`, `VersionStore` (installed versions, prune), `LaunchRequest`/`UriParser`, `PlayerLauncher`, `Coordinator` (mutex+pipe), `RegistryService`, `ModEngine`, `FlagWriter`, `SelfUpdater`, `Diagnostics` (scrubber, export) | WPF types, `System.Windows.*`, Discord, any API that touches another process's memory |
| **Halex.Config** | Typed models for all JSON files, `ConfigStore<T>` (atomic read/write, quarantine), `Migrator`, `FlagCatalog`, `FlagValidator`, `ProfileResolver` | I/O to Roblox dirs, HTTP |
| **Halex.Integrations** | `LogWatcher` + `LogPatterns`, `RobloxWebClient` (public APIs), `PresenceService` (Discord), `RegionLookup`, `SessionHistory` | Anything that modifies the Roblox install |
| **Halex.App** | `Program.Main`, `App.xaml`, views/viewmodels, tray, `LaunchOrchestrator` (UI-facing progress adapter) | Business rules (belong in Core) |
| **Halex.Cli** | Arg parsing → Core calls; JSON output for tests | Logic duplicated from Core |

Interfaces for every I/O edge (`IClock`, `IFileSystem`-lite where needed, `IHttpTransport`, `IRegistry`, `IProcessLauncher`) so Core is testable without touching the real registry/network. Real Windows registry tests run in an isolated subkey (`HKCU\Software\Halex\Test\<guid>`), never against `roblox-player`.

## 3. On-disk layout

```
%LocalAppData%\Halex\
├─ App\                    Halex.exe (+ Halex.exe.old during self-update swap)
├─ Config\
│  ├─ settings.json        user settings
│  ├─ flags.json           base FastFlags + applied presets
│  ├─ state.json           machine-written state (versions, registry backup, mirror health)
│  ├─ mods_manifest.json   packs + applied-file journal
│  ├─ profiles\*.json      per-game flag profiles
│  ├─ sessions.jsonl       session history (append-only, rotated)
│  └─ backup\              pre-migration copies, *.corrupt-<ts> quarantines
├─ Versions\
│  ├─ version-<guid16>\    complete installs ONLY (marker file present)
│  ├─ .staging-<uuid>\     in-flight extractions (swept if stale)
│  └─ .locks\              per-version lock files
├─ Mods\<packId>\          user mod packs, mirroring Roblox dir structure (content\...)
├─ Cache\
│  ├─ Packages\<md5>.zip   content-addressed, verified packages (+ index.json w/ sha256)
│  ├─ ModBackup\<version>\ originals of files overwritten by mods
│  ├─ flags_catalog.json   downloaded/bundled FFlag catalog
│  └─ web\                 game-name/icon cache (TTL)
├─ Logs\                   halex-<date>.log(.json), crash-<ts>.json
└─ Temp\
   └─ dl\                  <md5>.part + <md5>.part.meta (resumable downloads)
```

Rules: `Paths` is the only class that composes these paths. Halex **never** writes into `%LocalAppData%\Roblox\` (official install) and never deletes it; it only *reads* `%LocalAppData%\Roblox\logs\` (the Player writes its logs there regardless of who launched it — **[VERIFY: S3]**).

## 4. Process model

One executable, several modes decided in `Program.Main` **before** any WPF initialization (WPF init costs ~100+ ms; URI forwarding and no-op launches must not pay it unless a window is needed):

| Invocation | Mode |
|---|---|
| `Halex.exe roblox-player:...` / `roblox:...` | Launch |
| `Halex.exe` (no args) | Open settings UI (via leader if running) |
| `--install-handlers` / `--uninstall` / `--repair-handlers` | Registry ops |
| `--safe` | Launch vanilla: skip flags + mods for this run |
| `--self-update-finish <oldpid>` | Post-swap cleanup |
| `--export-diagnostics <path>` | Headless diagnostics export |

## 5. Launch lifecycle (authoritative sequence)

Actors: **B** = browser/shell, **H₂** = second Halex process (arg forwarder), **H** = Halex leader, **R-API** = Roblox web endpoints, **CDN** = `*.rbxcdn.com`, **FS** = disk, **P** = `RobloxPlayerBeta.exe`.

```
 B            H (leader)                         R-API / CDN                 FS                     P
 │ roblox-player:1+launchmode:play+gameinfo:<ticket>+placelauncherurl:<url>+...
 ├──────────►│ [0] Main(): parse argv, init logging
 │           │ [1] Coordinator.Acquire("Local\Halex.Coordinator")
 │           │       ├─ held by another process → forward URI over pipe, exit 0      (§10)
 │           │       └─ acquired → become leader
 │           │ [2] UriParser.Parse(raw) → LaunchRequest  (allowlist, strict; reject → exit 2)
 │           │ [3] ConfigStore.Load(settings, flags, state) (+migrate/quarantine)
 │           │ [4] RegistryService.CheckDrift()  → flag banner/repair if Roblox re-registered
 │           │ [5] start 250 ms timer → show LaunchDialog only if still working
 │           │ [6] VersionResolver.Resolve(channel)
 │           ├──────── GET clientsettingscdn…/v2/client-version/WindowsPlayer[/channel/X] ──►│
 │           │◄─────── {clientVersionUpload:"version-xxxxxxxxxxxxxxxx"} ───────────────────┤
 │           │         (fail → fallback endpoint → fail → state.lastKnownLatest if installed → else error)
 │           │ [7] VersionStore.IsComplete(guid)?  ── yes ─────────────────────────────┐
 │           │ [8] no → acquire file lock Versions\.locks\<guid>.lock (FileShare.None) │
 │           │       re-check complete (another process may have finished)             │
 │           ├──────── GET {mirror}/{guid}-rbxPkgManifest.txt ──────────────────────►│ │
 │           │ [9] PackageManifest.Parse → [(name, md5, packedSize, size)]             │
 │           │ [10] Diff vs PackageCache: hit(md5) → skip; miss → queue                │
 │           │ [11] Downloader (N=4 parallel, shared semaphore):                       │
 │           ├──────── GET {mirror}/{guid}-{pkg}  (Range resume, failover, backoff) ─►│ │
 │           │       write Temp\dl\<md5>.part → verify MD5 → move Cache\Packages\<md5>.zip
 │           │       Progress aggregator → dialog (bytes done/total, pkg k/n, speed, ETA)
 │           │ [12] InstallTransaction:                                                │
 │           │       extract each zip → Versions\.staging-<uuid>\<mapped subdir>       │
 │           │       (SafeExtractor: zip-slip/bomb/reparse checks)                     │
 │           │       write AppSettings.xml, .halex-complete marker (manifest sha256)   │
 │           │       Directory.Move(staging → Versions\version-<guid>)  ◄── atomic     │
 │           │       state.json: installedVersions += guid; current = guid             │
 │           │ ◄───────────────────────────────────────────────────────────────────────┘
 │           │ [13] Resolve flags: base ← profile(placeId from request) → FlagWriter
 │           │       atomically write Versions\<v>\ClientSettings\ClientAppSettings.json
 │           │ [14] ModEngine.Reconcile(version)  (journaled; per-file failures non-fatal)
 │           │ [15] PlayerLauncher: ProcessStartInfo{ FileName=…\RobloxPlayerBeta.exe,
 │           │         UseShellExecute=false, WorkingDirectory=versionDir,
 │           │         ArgumentList=[ <validated URI re-serialized, launchtime refreshed> ] }   (single argument)
 │           ├────────────────────────────────────────────────────────────────────────────────►│ spawn
 │           │ [16] close dialog; background: Pruner (skips versions with running player)
 │           │ [17] needsWatcher? (RPC | history | region | multi-instance mutex held)
 │           │       no  → release locks, exit 0   ◄── fast path, process gone in ms
 │           │       yes → LogWatcher.Attach(newest *_Player_* log with ctime ≥ launchtime)
 │           │             events → Presence / SessionHistory …
 │           │ [18] await P exit (Process.WaitForExitAsync; only the handle-level exit wait)
 │           │       flush session record, clear presence, release mutex/pipe, exit 0
```

The argument in [15] is the **contract under test**. **Verified 2026-12-17:** a real `RobloxPlayerBeta.exe` launched by Halex with the re-serialized `roblox-player:1+…` URI as its only argument consumed the URI (its log shows our `launchtime` as `WebClickELT browserEpoch`). The same single-argument form is used for `roblox://` deep links (not yet exercised against a real join). If Roblox changes this, only `LaunchRequest.ToArgument` + its tests change. Ticket charset is still unverified; the validator is deliberately a bit wider than observed tickets.

**Latency budget (target):** [0]–[5] ≤ 60 ms, [6] ≤ 250 ms typical (one HTTPS round trip; use cached DNS/connection, and start it *before* config load completes where independent), [7]→[15] ≤ 40 ms on no-op path.

**Failure semantics by stage**

| Stage | On failure |
|---|---|
| 2 URI invalid | Show error toast/log, exit 2, **do not launch anything** |
| 3 config corrupt | Quarantine, defaults, banner; continue |
| 6 all version sources fail | If any complete local version exists → launch it with a warning (Roblox itself may refuse if outdated); else error dialog with retry |
| 9–11 download | Per §7; terminal failure ⇒ error dialog + keep `.part` files |
| 12 extraction | Delete staging; error; previous version untouched |
| 13 flags write | Log; launch **without** custom flags only if user opted "launch anyway" (default: yes, with banner) |
| 14 mods | Per-file failure logged; launch continues |
| 15 spawn | Surface Win32 error; offer `--safe` retry |

## 6. Version & package model

### 6.1 Endpoints (**verified live 2026-12-17**, see `docs/spikes/LIVE_CHECKS_2026-12-17.md`; all behind `RobloxEndpoints`)

| Purpose | Request | Notes |
|---|---|---|
| Latest version | `GET https://clientsettingscdn.roblox.com/v2/client-version/WindowsPlayer` | JSON: `version` (`0.751.0.7511591`), `clientVersionUpload` (= `version-<16 hex>`), `bootstrapperVersion` (**empty now — ignore**) |
| Channel version | `GET …/WindowsPlayer/channel/{channel}` | Default channel name is **`LIVE`** (200). `production` and unknown names → **401 "Not authorized"** |
| Fallback version | `GET https://clientsettings.roblox.com/v2/client-version/WindowsPlayer` (same JSON, verified 200) → then `state.lastKnownLatest` | **Do NOT use `setup.rbxcdn.com/version`**: returned a different guid whose manifest 403s |
| Manifest | `GET https://{mirror}/{prefix}{guid}-rbxPkgManifest.txt` | `prefix` = `` for production, `channel/{name}/` otherwise |
| Package | `GET https://{mirror}/{prefix}{guid}-{packageName}` | zip files |

### 6.2 `rbxPkgManifest.txt` format

```
v0
<fileName>
<md5 hex>
<packedSize bytes>
<unpackedSize bytes>
<fileName>
...
```
First line is a format tag (`v0`; unknown tag ⇒ fail closed). Then repeating 4-line records. Parser rules: trim `\r`; reject records with non-hex/ wrong-length MD5, negative/overflow sizes, filenames containing path separators or `..`; reject duplicate names; cap record count (e.g. 512) and total declared size (e.g. 4 GB). Parser must be **total** (never throw anything but `ManifestFormatException`) and is a fuzz target.

> MD5 is what Roblox publishes. It's checked for corruption/CDN-fault detection; confidentiality/authenticity rely on TLS + pinned `*.rbxcdn.com` host allowlist. Halex additionally stores SHA-256 of each cached package in `Cache\Packages\index.json` and re-verifies on reuse (cheap, catches at-rest corruption/tampering).

### 6.3 Package → directory map (live manifest 2026-12-17 had 20 records; zip internals sampled for 9 packages — the remaining mappings follow established convention, confirm in P1.3)

Notes from live check: the last manifest record is `RobloxPlayerInstaller.exe` (**not a zip**, not extracted — skip it, never execute it). Some zips contain rooted *directory* entries (`/`, `/Name/`) — extractor skips those (SECURITY §4). `ssl.zip` and `WebView2.zip` hold files at the zip root.

| Package | Extract to (under version dir) |
|---|---|
| `RobloxApp.zip` | `\` (root) |
| `WebView2.zip` | `\` |
| `WebView2RuntimeInstaller.zip` | `WebView2RuntimeInstaller\` |
| `shaders.zip` | `shaders\` |
| `ssl.zip` | `ssl\` |
| `content-configs.zip` | `content\configs\` |
| `content-fonts.zip` | `content\fonts\` |
| `content-sky.zip` | `content\sky\` |
| `content-sounds.zip` | `content\sounds\` |
| `content-textures2.zip` | `content\textures\` |
| `content-models.zip` | `content\models\` |
| `content-textures3.zip` | `PlatformContent\pc\textures\` |
| `content-terrain.zip` | `PlatformContent\pc\terrain\` |
| `content-platform-fonts.zip` | `PlatformContent\pc\fonts\` |
| `content-platform-dictionaries.zip` | `PlatformContent\pc\shared_compression_dictionaries\` |
| `extracontent-places.zip` | `ExtraContent\places\` |
| `extracontent-luapackages.zip` | `ExtraContent\LuaPackages\` |
| `extracontent-translations.zip` | `ExtraContent\translations\` |
| `extracontent-models.zip` | `ExtraContent\models\` |
| `extracontent-textures.zip` | `ExtraContent\textures\` |
| `RobloxPlayerInstaller.exe` | not a package — ignore |
| anything else | `UnknownPackage` ⇒ fail closed |

**Unknown package name ⇒ install aborts (`UnknownPackage`)** — Halex never guesses a destination. Escape hatch: `settings.download.packageMapOverride` (P1) lets users/maintainers extend the map without a new release. Also write `AppSettings.xml` into the version root:

```xml
<?xml version="1.0" encoding="UTF-8"?>
<Settings>
  <ContentFolder>content</ContentFolder>
  <BaseUrl>http://www.roblox.com</BaseUrl>
</Settings>
```
(Content as shipped by official bootstrapper — **[VERIFY: S1]**.)

### 6.4 Contract canary
Nightly CI job runs `Halex.Tests.Canary` against live endpoints: version JSON shape, manifest parses, every package name is in `PackageMap`, HEAD on one package from each mirror returns 200 + `Accept-Ranges`. Failures open an issue automatically — this is the early-warning for R3.

### 6.5 Installed-version completeness
A version dir is *complete* iff `.halex-complete` exists containing `{guid, manifestSha256, completedAt, halexVersion}` and `RobloxPlayerBeta.exe` exists. Because the dir only appears via atomic rename of a fully extracted staging dir, an incomplete dir is not expected; if found (manual tampering, older Halex), treat as corrupt → rename to `.corrupt-<guid>` and reinstall.

### 6.6 Pruning
After successful launch (background, low priority): keep `current` + `settings.versions.keep` most recent others (default 1 previous, enabling a fast manual rollback). Never prune a dir where a `RobloxPlayerBeta.exe` whose image path is inside it is running (check via `QueryFullProcessImageName` with `PROCESS_QUERY_LIMITED_INFORMATION` only). Delete via rename-to-`.trash-<uuid>` first (instant, atomic), then recursive delete with retry; leftovers swept next start.

## 7. CDN fallback, retry & recovery

### 7.1 Mirrors
Default order: `setup.rbxcdn.com` → `setup-aws.rbxcdn.com` → `setup-ak.rbxcdn.com`. `MirrorSelector` keeps per-host health in `state.json.mirrorHealth`: `consecutiveFailures`, `cooldownUntil`, `ewmaKBps`. Selection: healthy hosts sorted by last-success recency, then EWMA throughput; hosts in cooldown tried last. **Host allowlist: exact FQDNs above only.** User config may reorder/disable but cannot add hosts outside `*.rbxcdn.com`. TLS only; HTTP redirects must stay on allowlisted hosts over HTTPS.

### 7.2 Timeouts
| Phase | Timeout |
|---|---|
| TCP+TLS connect | 5 s |
| Response headers | 10 s |
| Stall (no body bytes) | 15 s → abort attempt (counts as failure) |
| Version/manifest request total | 20 s |
| Package request | no total cap; stall-based only |

### 7.3 Retry/backoff
- Per host: up to **3 attempts**, delays 400 ms → 1.2 s → 3.6 s, ±25 % jitter.
- Then next mirror. Max **2 full rotations** of the mirror list per resource.
- `429` / `503`: honor `Retry-After` (cap 30 s), and apply cooldown to that host (not counted as plain failure).
- `403`: host cooldown 5 min (rate limiting / geo / abuse block behavior), try next.
- `404` on a package while manifest succeeded on a different host ⇒ replication lag; try other hosts. `404` on **all** hosts ⇒ version GUID likely retired/rolled back ⇒ **re-resolve version once**, restart install with the new GUID.
- TLS validation failure ⇒ **never retry on the same host with relaxed validation**; mark host failed and move on. Never downgrade to HTTP.
- Non-retryable: `400`, disk full (`IOException` with `ERROR_DISK_FULL`), cancellation, hash mismatch twice from different hosts (`HashMismatch` terminal).
- Parallelism backs off on rate limit: on first `429`/`403`, drop `maxParallel` to 2 for the remainder of this install.

### 7.4 Partial download recovery
- Files: `Temp\dl\<md5>.part` and `<md5>.part.meta` = `{url, etag, lastModified, totalBytes, receivedBytes, host}`.
- Resume: `Range: bytes=N-` + `If-Range: <etag>` (verified: servers send `Accept-Ranges: bytes`, ranged GET → `206`, and **ETag == the manifest MD5**, so `If-Range` can use the manifest value directly); expect `206` with matching `Content-Range`. `200` ⇒ server ignored Range → truncate and restart that package. `416` ⇒ if `.part` size == total, go to verify; else restart.
- Flush `.meta` every 1 MB or 2 s (whichever first); a torn `.meta` ⇒ ignore it and restart that package.
- After body complete: size check → MD5 check → on pass `File.Move` to `Cache\Packages\<md5>.zip` + write SHA-256 to index. On fail delete `.part`, retry once on a *different* host, else terminal `HashMismatch`.
- `.part` files older than 7 days or belonging to no known manifest are swept at startup.
- Cancel: stop reads, flush `.meta`, keep `.part`.
- Mid-install network loss: downloads pause with exponential retry up to 60 s total of "no progress" before surfacing the failure dialog (user can hit Retry; it continues from `.part`).

### 7.5 Disk-space preflight
Before download: require `sum(missing packed) + sum(unpacked) × 1.1` free on the `Versions` volume (and `Temp` volume if different). Fail early with a specific message. Staging and final dir **must be on the same volume** (guaranteed since both live in `Versions\`) so the final `Directory.Move` is an atomic rename.

## 8. Install transaction & extraction

1. Create `Versions\.staging-<uuid>\` + write `.halex-install.json` journal `{guid, startedAt, pid}`.
2. For each package (extract in parallel across packages, sequential within a zip; limit = min(4, cores)): `SafeExtractor.Extract(zip, stagingRoot + mappedSubdir)`.
3. Write `AppSettings.xml`; create empty `ClientSettings\`.
4. Verify required files exist (`RobloxPlayerBeta.exe` and whatever S2 lists as required).
5. Write `.halex-complete`.
6. `Directory.Move(staging, Versions\version-<guid>)`. If target exists (lost a race) → delete ours, use theirs after verifying marker. **Retry up to 10× / 5 s** on `IOException`/`UnauthorizedAccessException` — Windows Defender / Search indexer routinely hold handles on freshly written `.exe`/`.dll` files, causing sharing violations on rename.
7. Update `state.json` (atomic).

`SafeExtractor` rules are specified in SECURITY_AND_COMPLIANCE §4 (path canonicalization + root-prefix check with trailing separator, reject absolute/UNC/drive-letter/ADS (`:`)/reserved device names/trailing dots-spaces, no symlink/reparse points created or followed, entry-count and ratio caps, no overwrite of already-extracted path within the same install).

Startup sweep: `Versions\.staging-*` with journal pid dead (or no journal and mtime > 1 h) and lock not held ⇒ delete.

## 9. Windows registry spec (URI handler)

### 9.1 Keys written (HKCU only — never HKLM, never needs elevation)

For each scheme `S` in {`roblox-player`, `roblox`} (each independently toggleable in settings):

```
HKCU\Software\Classes\S
    (Default)      = "URL: Roblox Protocol"
    "URL Protocol" = ""
HKCU\Software\Classes\S\DefaultIcon
    (Default)      = "%LocalAppData%\Halex\App\Halex.exe,0"      (expanded literal path)
HKCU\Software\Classes\S\shell\open\command
    (Default)      = "C:\Users\<u>\AppData\Local\Halex\App\Halex.exe" "%1"
```
Always quote the exe path and `"%1"`. HKCU shadows any HKLM registration from a machine-wide Roblox install for this user.

Optional: `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\Halex` (DisplayName, DisplayVersion, Publisher, InstallLocation, UninstallString=`"…\Halex.exe" --uninstall`, NoModify/NoRepair=1) and Start Menu shortcut under `%AppData%\Microsoft\Windows\Start Menu\Programs\Halex.lnk`. No Run-key autostart by default.

### 9.2 Backup before first write
For each scheme, snapshot into `state.json.registry.backup[S]`: `{existed: bool, defaultValue, urlProtocolPresent, commandDefault, iconDefault}` — captured **once** (only if backup absent) so repeated repairs don't overwrite the original with Halex's own values.

### 9.3 Transactional write with undo
`RegistryService.Register()` builds an ordered op list; each op records its inverse; any failure executes inverses in reverse order. Idempotent: repeated calls converge.

### 9.4 Drift detection & repair
Roblox's official launcher/updater **re-registers `roblox-player`/`roblox` under HKCU (and sometimes HKLM) whenever the user launches official Roblox, installs/updates it, or runs the website "Roblox Player" installer** — silently pointing links at the official launcher and bypassing Halex. So:
- On every Halex start (cheap read of two keys) compare `shell\open\command` default with expected value ⇒ `Registered | Drifted(owner) | Missing`.
- UI: dashboard banner + tray badge + one-click **Repair**. Setting `registry.autoRepair` (default **true**) repairs silently on next Halex launch (not in the background — no resident service).
- Optional P2: per-user `RegNotifyChangeKeyValue` watcher while Halex is resident (log-watching mode) to repair immediately.
- Browsers may keep an "always allow" decision per origin and scheme; not Halex's concern, but doc the prompt in FAQ.

### 9.5 Uninstall / rollback
`Halex.exe --uninstall [--purge]`:
1. Refuse if a Halex-launched Player is running unless `--force` (prints PIDs).
2. For each scheme: if current command points at Halex ⇒ restore from `registry.backup` (if `existed:false` ⇒ delete the key tree; else rewrite saved values). If current command points elsewhere (Roblox took over) ⇒ **leave untouched**.
3. Remove Uninstall entry, Start Menu shortcut, any Run entry.
4. Remove `%LocalAppData%\Halex\App\` (via deferred self-delete: spawn `cmd`-free helper — rename-self + `MoveFileEx(..., MOVEFILE_DELAY_UNTIL_REBOOT)` fallback).
5. `--purge`: also delete `Config`, `Versions`, `Mods`, `Cache`, `Logs`, `Temp`. Default keeps `Config` and `Mods` (user data) and prints what remains.
6. Never touches `%LocalAppData%\Roblox\`. If no backup existed and Roblox is installed, print: "Run the Roblox installer from roblox.com to restore the official launcher."

## 10. Concurrency model

### 10.1 Primitives

| Name | Type | Scope | Purpose |
|---|---|---|---|
| `Local\Halex.Coordinator` | named mutex | per logon session | Elects the **leader** process. `AbandonedMutexException` = previous leader crashed → treat as acquired and run recovery sweep. |
| `\\.\pipe\Halex.Coordinator.<userSid>` | named pipe (ACL: current user only, `PipeOptions.CurrentUserOnly`) | per user | Followers send `{type, payload}` (launch URI, "open UI", "repair"). Leader replies `{accepted|rejected}`. Length-prefixed JSON, 64 KB cap, **URI re-validated on receipt** (pipe is a trust boundary). |
| `Versions\.locks\<guid>.lock` | file, `FileMode.OpenOrCreate`, `FileShare.None`, `DeleteOnClose` | cross-process | Serializes install of one version. Held across [8]–[12]. |
| `Config\.write.lock` | file lock | cross-process | Guards config write (belt-and-braces; leader is the sole writer). |
| `ROBLOX_singletonMutex` | named mutex | per session | **Opt-in multi-instance only (§10.4).** |

### 10.2 Scenarios

| Scenario | Behavior |
|---|---|
| Click two Roblox links quickly (nothing installed) | 2nd process forwards URI to leader and exits. Leader installs once, then spawns two Players (queued FIFO, each LaunchRequest independent). |
| Second URI arrives during **launch dialog** | Dialog shows "N launches queued"; queue is processed after install; user can cancel the queue. |
| Leader is mid-self-update | Followers see leader; leader defers swap until queue empty (self-update only runs when idle, or on next start). |
| Pipe connect fails / leader hung (no ack in 2 s) | Follower waits up to 5 s on mutex; if still held, show "Halex is busy" and exit non-zero — **never** run a second engine concurrently. |
| User launches Halex via UI while game is running | Follower → leader → "show main window". |
| Two *different users* (fast user switching) | Separate mutex/pipe (session-local + SID), separate `%LocalAppData%`; no interaction. |
| Roblox official launcher + Halex simultaneously | Halex does not use Roblox's dirs; no conflict apart from handler ownership (§9.4). |

### 10.3 File-in-use handling

| Case | Rule |
|---|---|
| Updating while Player from **same version** is running | Never modify that dir. New version ⇒ new dir. Flag file + mod overlay for the *same* version while it's running ⇒ skip with log (changes apply next launch); with multi-instance this is the normal case — the second launch must **not** re-apply mods if journal says state is already correct (hash check first, write only on diff). |
| `ClientAppSettings.json` locked | Write temp + `File.Replace`; retry 5× / 1 s; failure ⇒ launch anyway w/ banner (Player reads it at start only). |
| Mod target locked | Retry 3× (200 ms, 600 ms, 1.8 s) ⇒ record `skipped` in journal, continue. |
| Prune target has running exe | Skip (§6.6). |
| Extraction/rename vs AV scan | Retry loop §8 step 6. |
| Self-update: `Halex.exe` is running | Windows allows renaming a running exe: rename `Halex.exe`→`Halex.exe.old`, move new into place, spawn new instance with `--self-update-finish <pid>`, exit; new instance deletes `.old` after old PID exits (retry; fallback `MoveFileEx` delay-until-reboot). |
| Log file in use by Player | Open with `FileShare.ReadWrite | FileShare.Delete`, read-only. |

### 10.4 Multi-instance
Official Player enforces a single instance with a named mutex `ROBLOX_singletonMutex`. Halex's opt-in feature holds that mutex **from Halex's own process** (`new Mutex(true, "ROBLOX_singletonMutex")` before spawning the Player) so a second Player starts instead of exiting. Consequences designed in:
- Halex must stay resident (tray) while any such Player runs; if Halex exits, the mutex is released.
- No handle to, or memory of, the Player process is used. If the mutex already exists (Player running without Halex) ⇒ feature unavailable for that launch; **tell the user**, do not kill/close handles in another process.
- Default **off**; first enable shows a warning dialog (see FEATURES F-06). Subject to R1/R2: Roblox may change enforcement or treat it as a ToS issue at any time.

### 10.5 Async rules
- All I/O `async` with `CancellationToken`; the launch pipeline is one `LaunchSession` object owning a `CancellationTokenSource` linked to dialog Cancel + process shutdown.
- UI thread only does binding/rendering; progress via `IProgress<InstallProgress>` coalesced to ≤ 20 Hz.
- No `Task.Run` fire-and-forget without a tracked task and logged exception handler (`TaskScheduler.UnobservedTaskException` logs and counts).
- Unhandled exceptions: log crash JSON (scrubbed), show minimal dialog with "Export diagnostics", and **still attempt to launch the already-installed version** if the crash happened before spawn and the request was valid (user can disable).

## 11. Real-world failure-mode catalog (design inputs)

| # | Failure | Detection | Response |
|---|---|---|---|
| 1 | `RobloxPlayerBeta.exe`/DLL locked by AV or running Player during rename/delete | `IOException` HResult `0x80070020`/`UnauthorizedAccess` | Bounded retries; never touch live dir; trash-rename pruning |
| 2 | CDN mirror rate-limits (429/403) or returns truncated 200 | Status / size ≠ Content-Length / MD5 mismatch | Cooldown + failover + lower parallelism; verify before accept |
| 3 | Mirror missing newly released version (replication lag) | 404 on one host only | Try next host; all-404 ⇒ re-resolve version |
| 4 | Roblox pushes new version between version check and manifest fetch | Manifest 404 / version changed on re-check | Single re-resolve; don't loop more than once |
| 5 | Roblox official updater re-registers URI handler | Drift check (§9.4) | Banner + auto-repair |
| 6 | Stale FastFlags (flag removed/renamed/ignored by new client, or no longer on allowlist) | Catalog diff after version change; `FlagValidator` | Warn in UI, mark "unknown/ignored", offer removal; never block launch |
| 7 | Flag that crashes/blocks client start | Player exit < 10 s after spawn ×2 with flags enabled | Offer **Safe launch** (`--safe`) and "disable last-changed flags" |
| 8 | Corrupt/hand-edited JSON config | Parse/validation error | Quarantine + defaults + user message |
| 9 | Disk full during download/extract | `ERROR_DISK_FULL`, preflight | Clean staging, specific message |
| 10 | Clock skew breaks TLS / cache TTL | TLS errors across all hosts | Specific hint in error dialog |
| 11 | Corporate proxy / MITM TLS | TLS validation failure | Honor system proxy; **no** cert-validation bypass; explain |
| 12 | Player log not found / format changed | No matching file within 30 s / no regex hits | Integrations degrade silently (log + UI status "log patterns outdated") |
| 13 | Non-production channel restricted | 401/403/404 on channel endpoint | Fall back to production + notice |
| 14 | Version dir deleted/corrupted by user/AV quarantine | `.halex-complete` / exe missing | Reinstall (cache makes it fast) |
| 15 | Halex update replaced exe but registry points at old path | Path mismatch in drift check | Repair rewrites command (path is stable: `…\App\Halex.exe`) |
| 16 | Roblox changes `rbxPkgManifest` format or package names | `v0` check / `UnknownPackage` | Fail closed with actionable message; canary raises alert; override map (P1) |
| 17 | Process killed by user mid-install | Journal + lock state | Next start sweeps staging; lock auto-released by OS |

## 12. Observability

Structured log levels (`Verbose/Debug/Information/Warning/Error/Fatal`), every launch has a `LaunchId` (GUID) enrichment, every install step logs duration + bytes. Secrets never reach the logger: `LaunchRequest.ToString()` and logger destructuring policy redact `ticket`, `placelauncherurl` query string, `browsertrackerid`. Details: FEATURES F-08, SECURITY §6.
