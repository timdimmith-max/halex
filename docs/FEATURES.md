# Halex — Feature Specification

Priority legend: **P0** = v1.0 blocker · **P1** = v1.0 should-have · **P2** = post-1.0 / opportunistic.
Config keys reference [CONFIG_SCHEMA.md](CONFIG_SCHEMA.md). Design details reference [ARCHITECTURE.md](ARCHITECTURE.md).

## Feature index

| ID | Feature | Priority | Phase |
|---|---|---|---|
| F-01 | Version Manager & Delta Package Updater | **P0** | 1 |
| F-01b | URI handler registration & drift repair | **P0** | 1 |
| F-02 | FastFlag Manager | **P0** core / P1 profiles / P2 catalog refresh | 2 |
| F-03 | Mod / Asset Override System | **P1** | 2 |
| F-04 | Launch Dialog & Splash | **P0** | 3 |
| F-05 | Log Watcher & Integrations | **P1** (watcher) / P1 (Discord) / P2 (region) | 4 |
| F-06 | Multi-instance & Deployment Channels | **P2** (both) | 4 |
| F-07 | Self-Updater | **P1** | 4 |
| F-08 | Diagnostics & Logging | **P0** (logging) / P1 (export) | 0–5 |
| F-09 | Safe mode / vanilla launch | **P0** | 1–2 |

---

## F-01 Version Manager & Delta Package Updater — P0

**Purpose.** Always launch an intact, current Roblox Player installed into Halex's own `Versions\` store; download only packages not already cached; keep disk usage bounded.

**User flow.**
1. User clicks a Roblox join link → Halex runs → resolves latest version for configured channel.
2. If installed & complete → proceed to launch (no UI).
3. Otherwise: manifest fetched → missing packages downloaded in parallel → extracted atomically → launched. Dialog shows progress (F-04).
4. After launch, old versions beyond `versions.keep` are pruned in the background.
5. UI Dashboard lists installed versions (guid, date, size, channel, running?) with actions: *Launch vanilla*, *Verify*, *Delete*, *Set as pinned* (P2).

**Delta semantics.** Roblox publishes whole-package zips per version; "delta" = package-level: packages whose MD5 already exists in `Cache\Packages\` are reused (large `content-*` packages rarely change between versions). Not binary diffing.

**Manifest parsing.** `{guid}-rbxPkgManifest.txt`: `v0` header + 4-line records (name, md5, packed, unpacked). Strict, total parser, caps, fuzzed (ARCHITECTURE §6.2).

**Edge cases.**
- No network but a complete local version exists → launch it with warning; if Roblox rejects as outdated, show explanatory text.
- Version rolls back (server returns older guid) → treat as normal; guid is identity, not ordering.
- Two Halex processes race → file lock; loser re-checks completeness and reuses result.
- Package unknown/hash mismatch twice → terminal error, version not installed, previous untouched.
- Disk full → preflight message with required/free bytes.
- User deleted `Cache\Packages\` → re-download as needed.
- `Versions\` on a network/redirected folder → warn at first run (atomic rename + AV behavior unreliable).
- Roblox official client running from its own dir → irrelevant (separate store).
- Antivirus quarantines `RobloxPlayerBeta.exe` after install → marker check fails next launch → reinstall; after 3 occurrences show "add exclusion for `%LocalAppData%\Halex\Versions`" guidance.

**Data / config.**
`settings.launch.channel`, `settings.launch.channelFallbackToProduction`, `settings.launch.pinnedVersion` (P2), `settings.download.{maxParallel,mirrors,bandwidthLimitKBps,packageMapOverride}`, `settings.versions.{keep,pruneAfterLaunch}`; `state.installedVersions[]`, `state.lastKnownLatest`, `state.mirrorHealth`.

---

## F-01b URI Handler Registration & Drift Repair — P0

**Purpose.** Make browser join links open Halex, keep it that way after Roblox's own updater re-registers, and remove cleanly.

**User flow.** First run: explain → "Register Halex as Roblox launcher" (HKCU only, no admin) → shows exact keys. Dashboard shows `Registered / Drifted / Missing`; **Repair** button; tray badge; optional silent auto-repair on next Halex start. Settings → *Uninstall…* runs the rollback spec.

**Edge cases.** Roblox re-registers after official update (drift); only one of the two schemes drifted; Halex moved/renamed (path mismatch); backup absent when uninstalling (no prior handler); HKLM handler exists (HKCU shadows it — informational); locked-down GPO blocks HKCU writes (surface error, no retry loop); user wants only `roblox-player` handled (toggle each scheme).

**Data.** `settings.registry.{handleRobloxPlayer,handleRoblox,autoRepair}`; `state.registry.{registeredAt,backup{...}}`. Spec: ARCHITECTURE §9.

---

## F-02 FastFlag Manager — P0 (core), P1 (profiles/validation UX), P2 (catalog refresh)

**Purpose.** Manage Roblox client FastFlags (`ClientSettings\ClientAppSettings.json`) safely: typed, validated, reversible, preset-driven; avoid the "paste 300 flags from Discord and the client stops starting" failure mode.

**Concepts.**
- **Base flags** (`flags.json`) — apply to every launch.
- **Presets** — curated named bundles (e.g. *Unlock FPS cap*, *Prefer D3D11*, *Prefer Vulkan*, *Disable telemetry-ish logging*, *Reduce UI blur*) shipped with Halex, each with description, risk tag (`safe|moderate|experimental`), and the exact flags. Applying a preset records `source:"preset:<id>"` on each flag so it can be cleanly un-applied without touching user-set flags.
- **Profiles** (`profiles/*.json`) — per-game overrides matched by `placeId` (and optionally `universeId`) from the launch request; **offline match on placeId first**; universeId match only if already cached.
- **Resolution order:** base → matching profile overrides → profile removals → (CLI/UI one-shot overrides, not persisted).
- **Writer:** deterministic output (sorted keys, 2-space indent, `\n` newlines), atomic temp+`File.Replace`. Values serialized in the client's expected form (booleans as `"True"/"False"` strings, ints/strings as strings — matching how the community tooling writes them; **[VERIFY: S1]**).

**User flow.**
1. *Presets tab*: toggle presets; see diff of flags that will be added/changed before confirming.
2. *Flags tab*: searchable table (name, type, value, enabled checkbox, source, status chip). Add by name (autocomplete from catalog). Edit value inline with type-aware editor.
3. *Raw JSON tab*: full-text editor with live parse + validation squiggles, "Format", "Import (merge/replace)", "Export". Pasting an invalid blob never overwrites stored flags; errors listed by line.
4. *Profiles tab*: create profile from current game (paste place link or placeId), override/remove flags, priority, enable/disable.
5. At launch: flags resolved and written; log line lists *count* of flags applied (not values, to keep logs short; values available in debug level).

**Validation (`FlagValidator`).**
- Name must match `^(?:FFlag|DFFlag|SFFlag|FInt|DFInt|FString|DFString|FLog|DFLog)[A-Za-z0-9_]+$` (prefix ⇒ expected type: `FFlag/DFFlag/SFFlag` bool; `FInt/DFInt/FLog/DFLog` int; `FString/DFString` string). Prefix/type mismatch ⇒ error.
- Value range checks for known flags (catalog may carry min/max).
- **Unknown** (not in catalog): *warning*, not error (catalog is always incomplete).
- **Deprecated/removed/not-allowlisted** (catalog says so, or flag existed in previous catalog and vanished in the new one): *warning* with "will be ignored by client".
- **Conflicts**: catalog/preset-defined mutually exclusive groups (e.g. renderer-preference flags `FFlagDebugGraphicsPreferD3D11` vs `…PreferVulkan`) ⇒ error on apply of both, with one-click resolve.
- **Dangerous**: denylist of flags that are known to affect security-relevant behavior (anything attempting to disable client-side integrity/anti-tamper, bypass moderation, or alter networking trust). Halex **refuses to write** these (`FlagPolicy.Denied`) — consistent with SECURITY §2; list is data (`flag_policy.json`), reviewed in PRs.
- Duplicate keys in raw JSON ⇒ error (System.Text.Json default would silently last-wins; use a custom duplicate detector).
- Size cap on raw JSON (256 KB) to prevent UI lockups.

**Staleness handling.** On each new installed version (or catalog refresh) compute `unknownNow = flags ∖ catalog`. Show *"N flags are no longer recognized — likely ignored"* with *Review* (bulk remove / keep). Never auto-delete user data.

**Edge cases.**
- Player crashes/exits within 10 s of spawn twice in a row while custom flags are enabled → next launch offers **Safe launch** and "Bisect" (disable last-changed / half the flags) — P2 bisect.
- `ClientSettings\` directory missing → create.
- User also has a stray `ClientAppSettings.json` in the version dir from manual editing → Halex overwrites it (documented); first overwrite backs up to `Cache\FlagBackup\`.
- Import from other bootstrappers' JSON (flat key→string/bool/number map) → supported via Raw tab; type inference by prefix.
- Flags with `null`/arrays/objects as values ⇒ rejected.
- Case sensitivity: names are case-sensitive; warn on near-duplicates differing by case.
- Roblox restricts honored flags to an allowlist: written-but-ignored is **not an error**, only a status chip.

**Data / config.**
`settings.flags.{enabled,activeProfileOverride,applyOnEveryLaunch}`; `flags.json` (`flags`, `appliedPresets`); `profiles/*.json`; bundled `presets.json`, `flag_policy.json`, `flags_catalog.json` (Cache copy refreshed P2).

---

## F-03 Mod / Asset Override System — P1

**Purpose.** Let users replace **content assets** (textures, sounds, fonts, sky, cursors, UI icons) by dropping files into mod packs that mirror Roblox's directory layout — non-destructively and reversibly. **Binary/code overlays are impossible by design.**

**Concepts.**
- **Pack** = folder `Mods\<packId>\` containing a tree like `content\textures\ArrowCursor.png`, optional `pack.json` (`name`, `author`, `description`, `version`).
- **Enabled set + priority** (lower number applied first; higher priority wins conflicts). Pack toggles are instant in UI, applied at next launch (or "Apply now" when no Player from that version is running).
- **Journal** (`mods_manifest.json.applied`): per file `{rel, pack, modSha256, origSha256|null, backup}`.
- **Reconcile algorithm** (idempotent, runs each launch after flag write):
  1. Desired = merge(enabled packs by priority) → map `rel → (pack, sha256)`; reject entries that violate path/ext policy.
  2. Compare against journal for *this version*: files in journal but not desired ⇒ **revert** (restore backup if `origSha256` non-null else delete). Files desired and already applied with equal hash and target hash == modSha256 ⇒ skip. Others ⇒ apply.
  3. Apply: if target exists and no backup yet ⇒ copy original to `Cache\ModBackup\<ver>\<rel>`, record `origSha256`; write mod file via temp + replace; record `modSha256`.
  4. **Drift check**: if target's current hash is neither `origSha256` nor `modSha256` (Roblox/AV/user changed it) ⇒ don't overwrite blindly: re-extract-aware handling = treat current as new original (re-backup), log warning.
  5. Persist journal after each batch (and on crash replay: journal is write-ahead — entries written as `pending` before touching disk).
- New version install ⇒ pristine dir ⇒ journal for the old version is closed; reconcile applies fresh. Deleting a mod pack folder from disk ⇒ files become "not desired" ⇒ reverted at next reconcile (this is the "deleted mods revert cleanly" guarantee).

**Policy (enforced in `ModEngine`, not UI).**
- Allowed roots: `content\`, `PlatformContent\`, `ExtraContent\` only. (`shaders\` P2 and off by default.)
- Allowed extensions allowlist: `png jpg jpeg ktx ktx2 dds tga bmp ogg mp3 wav flac ttf otf json(only content\fonts) mesh ?`— final list set by spike S2; **denylist always wins**: `exe dll sys scr com bat cmd ps1 psm1 vbs js jse wsf msi lnk cpl node dat?`.
- No reparse points/symlinks/junctions in packs; no files > 256 MB; total pack size warning at 1 GB.
- Path normalization identical to extractor (no `..`, no ADS, no reserved names).
- Never touch `ClientSettings\` (owned by F-02) or `RobloxPlayerBeta.exe`.

**User flow.** *Mods tab*: list packs (enabled toggle, drag to reorder priority, file count, conflicts badge listing overridden paths), *Add pack* (import folder / zip via `SafeExtractor` into `Mods\<id>`), *Open folder*, *Revert all* (restore vanilla now), *Verify vanilla* (re-hash `content\` against package extraction; offer reinstall version). Per-pack "last applied" and any skipped files with reason.

**Edge cases.** File locked (retry then skip + report); two packs touch same file (priority; show in conflicts view); mod targets a path that doesn't exist in this Roblox version (apply as *added* file with `origSha256:null`, warn — it may be dead weight); Roblox moves/renames an asset (mod silently no-ops — surfaced by "unmatched files" list = desired files whose `rel` exists in no vanilla package; computable from manifest-extracted file list cached per version); huge packs slow launch (hash cache keyed by size+mtime to avoid rehashing unchanged files; target < 200 ms for 1000 unchanged files); disk space for backups; user edits pack while Player running (applies next launch); case-insensitive FS collisions (`A.png` vs `a.png` in same pack ⇒ error).

**Data / config.** `settings.mods.enabled`; `mods_manifest.json`; `Mods\<id>\pack.json`.

---

## F-04 Launch Dialog & Splash — P0

**Purpose.** Minimal, low-overhead feedback during install/update; zero UI when nothing to do.

**Behavior.**
- Created only if work exceeds `launch.dialogDelayMs` (default 250 ms) or `launch.showDialog = "always"`. `"never"` ⇒ tray balloon on error only.
- Content: app name, current stage text ("Checking version", "Downloading 3/9 · 142 / 311 MB · 18 MB/s · 9 s left", "Extracting", "Applying flags & mods", "Starting Roblox"), a single progress bar, **Cancel** button, queued-launch count.
- Progress accuracy: determinate = Σ(packed bytes of missing packages) downloaded + extraction weighted by unpacked bytes (download 0–70 %, extract 70–95 %, apply 95–100 %; weights configurable constants). Bytes counted at `HttpContent` stream level (post-resume offset included), not "packages done / total".
- Smoothing: speed = EWMA over 1 s window; ETA suppressed for first 2 s and when speed < 10 KB/s.
- Cancel: cancels linked token → in-flight requests aborted, `.part` kept, staging deleted, **no Roblox launch**, exit 0. During spawn stage Cancel is disabled (< 100 ms).
- Error state: same window turns into error panel: short cause, "Retry", "Launch last version" (if available), "Export diagnostics", "Copy details".
- Resource budget: single `Window` (borderless, ~420×140), no animations beyond the bar, no images beyond app icon, created on UI thread but **all data prepared off-thread**; avoid `AllowsTransparency` (software-rendering path).

**Edge cases.** DPI/multi-monitor placement (show on monitor under cursor); high-contrast theme; user closes via Alt+F4 = Cancel; dialog appears behind other windows (set `Topmost` during first 2 s, then drop it); RDP/low-GPU (WPF software rendering fallback acceptable); queued launches after cancel (cancel clears queue after confirm); progress regressions on retry (never move the bar backwards: clamp, show "retrying").

**Data / config.** `settings.launch.{showDialog,dialogDelayMs}`, `settings.general.{theme,language}`.

---

## F-05 Log Watcher & Integrations — P1 (watcher, Discord), P2 (region, history UI)

**Purpose.** Derive *what game/server the user is in* from Roblox's own Player log — read-only — to power Discord Rich Presence, session history and optional server-region display. **No memory access, no network sniffing, no injection.**

**Log discovery (verified live).** `%LocalAppData%\Roblox\logs\` (shared with Studio and other launchers). Player logs are named `<clientVersion>_<yyyyMMddTHHmmssZ>_Player_<5hex>_last.log`; a sibling `…_Player_<5hex>_CrashHandler_last.log` also exists and **must be excluded**. The 5-hex token is **not the PID**. Match regex `^\d+\.\d+\.\d+\.\d+_(\d{8}T\d{6}Z)_Player_([0-9A-F]{5})_last\.log$`, pick the newest whose embedded UTC timestamp ≥ spawn time − 5 s and not already claimed by another watcher. Poll directory at 250 ms for up to 30 s, then give up (UI: "log not found", integrations idle).

**Tailing.** `FileStream(FileShare.ReadWrite | FileShare.Delete)`, `FileOptions.SequentialScan`; track byte offset; read on `FileSystemWatcher.Changed` with 250 ms poll fallback (FSW drops events); decode UTF-8 with partial-line buffering; handle truncation (offset > length ⇒ restart at 0).

**Pattern pack (`log_patterns.json`, hot-updatable; shipped + overridable).** Each rule = `{id, regex, event, groups}`. Real log lines (verified 2026-12-17; each line starts `<ISO-UTC>,<seconds>,<threadHex>,<level> `; formats **can change** — keep fixture-tested and hot-updatable). `jobId` is a GUID; `placeId` numeric:
| Event | Source line shape (illustrative) | Extracted |
|---|---|---|
| `JoinStart` | `[FLog::Output] ! Joining game '<jobId>' place <placeId> at <ip>` | `jobId`, `placeId`, `ip` |
| `ServerAddress` | `[FLog::Network] UDMUX Address = <ip>, Port = <port>` / `serverId: <ip>\|<port>` | `ip`, `port` |
| `Connected` | `[FLog::Network] Connection accepted` / `Replicator created` | — |
| `Teleport` | `…Teleport…`/`TeleportService`-related client lines | new place/job on next `JoinStart` |
| `Leave` | `[FLog::SingleSurfaceApp] leaveUGCGameInternal` / disconnect lines | — |
| `Disconnect` | disconnect with reason code | `reason` |
State machine: `Idle → Joining → InGame → (Teleporting → Joining)* → Left`. Unknown lines ignored; **no raw line is ever stored or shown** except in debug log with scrubbing.

**Enrichment (public APIs, no auth, cached with TTL, all opt-in via integration toggles).**
- `placeId → universeId`: `apis.roblox.com/universes/v1/places/{placeId}/universe`
- `universeId → name/creator/playing`: `games.roblox.com/v1/games?universeIds=…`
- icon: `thumbnails.roblox.com/v1/games/icons?universeIds=…`
(Endpoints isolated in `RobloxWebClient`; **[VERIFY at Phase 0/4]**; failures never block anything; 1 req/s global rate cap; ETag/TTL cache in `Cache\web\`.)

**Server region lookup (P2, opt-in, privacy warning).** Needs a third-party IP→geo call (default provider configurable; no key; HTTPS). Sends the **game server's** IP only — never the user's, never ids. Cache per IP 24 h. Display only coarse region (country/city). Alternative offline mode: bundled coarse IP-range DB (P2+). UI must state *which host receives what*.

**Discord Rich Presence (P1, opt-in).** Details: game name, "in game" elapsed time, optional icon, optional "Join" button (needs a public deep link `roblox://experiences/start?placeId=…&gameInstanceId=…` — exposes server instance to Discord friends; separate toggle, default off), optional region. Cleared within 5 s of Player exit, on `Left`, and on Halex shutdown. Handles Discord not running (retry w/ backoff every 15 s, silently), Discord restart (reconnect), multiple Discord clients (pipes 0–9). Uses Halex's own Discord application ID. Private-server/VIP link handling: presence shows generic "Playing Roblox" when the join looks like a private server (heuristic from log) unless user opts in (privacy default).

**Session history (P1 store / P2 UI).** Append JSONL to `Config\sessions.jsonl`: `{id, start, end, placeId, universeId?, gameName?, jobIdHash, region?, durationSec, exit:"normal|crash|unknown", version}`. `jobId` stored hashed (SHA-256 truncated) unless `storeJobIds=true`; IPs not stored unless `storeIps=true`. Rotation at 5 MB / `maxEntries`. *Clear history* button; export CSV.

**Edge cases.** Multiple concurrent Players (multi-instance) → one `LogWatcher` per spawned PID/file; presence shows most recently active (configurable); Player crash (no `Leave` line) → process exit event closes session `exit:"crash"` if exit code ≠ 0; log rotation / new file mid-session; clock changes; huge log (read from tail on attach if file > 50 MB and start offset not needed); non-UTF8; log lines containing user-chat or names — never persisted; Discord rate limits (presence updates ≤ 1 per 15 s, coalesce); Halex exiting early (fast path) means *no integrations* — watcher presence forces residency (§5 [17]).

**Data / config.**
`settings.integrations.{discordRpc,serverRegionLookup,sessionHistory,gameInfoLookup}`, `log_patterns.json` (bundled + optional `Config\log_patterns.override.json`).

---

## F-06 Multi-instance Toggle & Deployment Channels — P2 (both), with caveats

### Multi-instance
**Purpose.** Allow running more than one Roblox Player per Windows session by holding the client singleton mutex from Halex's process (ARCHITECTURE §10.4).

**User flow.** Settings → Integrations → *Allow multiple Roblox instances* (off). Enabling shows a modal: *"Roblox may change or restrict this at any time and could treat it as a Terms-of-Service violation. Halex does not and will not modify the game process. Halex must stay running while extra instances are open. Use at your own risk."* + checkbox "I understand". Tray shows "Multi-instance active (n players)".

**Edge cases.** Mutex already owned by another process (Player started elsewhere) → unavailable this launch, tell user (no handle-closing hacks); Halex crash ⇒ mutex released ⇒ later launches revert to single-instance; per-instance flags/mod state shared (same version dir) — flags/mod reconcile skipped when hash-equal; shared log dir ⇒ per-PID watchers; Discord shows only one presence.

**Config.** `settings.integrations.multiInstance.{enabled,acknowledgedAt}`. **Kill switch:** `compat.json` can force `enabled=false` (P1 mechanism, see F-07/SECURITY §9).

### Deployment channels
**Purpose.** Select a Roblox release channel used in version lookup and CDN path prefix. **Live check:** the default channel is named `LIVE`; `production` and every other tried name returned **401 Not authorized** to an anonymous client, so non-LIVE channels are likely unusable without Roblox-side authorization. Keep the feature P2, tolerate failure, and don't promise it works.

**User flow.** Settings → Launch → *Channel* (default `LIVE`). Non-production shows warning: *"Non-production builds may be unstable, may not be joinable on all experiences, and may be restricted by Roblox. Halex falls back to production if the channel isn't available."* Free-text channel names validated `^[A-Za-z0-9._-]{1,64}$`.

**Edge cases.** Channel endpoint 401/403/404 → fallback + notice (setting `channelFallbackToProduction`); channel build installs side-by-side (version dir identical naming; `state.installedVersions[].channel`); mixing channel versions → pruning keeps `keep` per channel; user switches back → previous production version reused if still present; channel prefix in CDN path differs (see ARCHITECTURE §6.1, **[VERIFY: S4]**); Roblox may force-redirect restricted channels to production silently → we compare returned guid to expected channel and note it.

**Config.** `settings.launch.{channel,channelFallbackToProduction}`.

---

## F-07 Self-Updater — P1

**Purpose.** Keep Halex current with verified releases; never brick the install.

**User flow.** On start (at most every `updates.checkIntervalHours`, default 6, ETag conditional): GitHub Releases API → if newer SemVer (and not skipped, and prerelease only if opted in) → non-modal toast "Halex x.y.z available" → *Update now* / *Later* / *Skip this version*. Update now: download asset → verify → swap → relaunch. Never updates while a launch is in progress; defers until queue empty.

**Mechanics.**
1. `GET https://api.github.com/repos/<owner>/<repo>/releases/latest` (unauthenticated; 60 req/h limit ⇒ ETag + interval); `User-Agent: Halex/<ver>` (generic, no machine/user info).
2. Select asset `Halex-win-x64-<ver>.exe` (or `.zip`), plus `SHA256SUMS` and `SHA256SUMS.sig` assets. Hosts allowlist: `api.github.com`, `github.com`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com`; redirects off-list rejected.
3. Download to `Temp\update\Halex-<ver>.exe.part` → compute SHA-256 → compare to `SHA256SUMS` entry → verify **signature** over `SHA256SUMS` with embedded public key (ECDSA P-256) — SHA-256 from the same release page alone proves integrity, not authenticity (**P1**; hash-only acceptable for pre-1.0 betas, ADR). Also verify Authenticode signature when released signed.
4. Version must be strictly greater (anti-downgrade) unless user explicitly installs a specific older release through UI.
5. Swap per ARCHITECTURE §10.3: rename-running-exe trick, spawn new with `--self-update-finish`, exit; new instance verifies it can start (writes `state.selfUpdate.lastGood=<ver>`); if new instance crashes in first 10 s ×2 ⇒ next start restores `Halex.exe.old` automatically ("rollback").
6. Keep `Halex.exe.old` until new version is confirmed good.

**Edge cases.** Rate-limited / offline (silent, retry later); GitHub returns draft/prerelease; asset missing/renamed; AV blocks swap; exe on read-only location; handlers path unchanged (path is stable); two Halex versions during swap (coordinator mutex ensures old exits); user pinned "no updates" (`updates.enabled=false`); corporate proxy.

**Config.** `settings.updates.{enabled,channel(stable|prerelease),checkIntervalHours,skipVersion}`; `state.selfUpdate.{lastCheckAt,etag,lastGood}`.

---

## F-08 Diagnostics & Logging — P0 (logging) / P1 (export, doctor)

**Purpose.** Make failures debuggable by the user and maintainers without leaking secrets.

**Logging.**
- Location: `%LocalAppData%\Halex\Logs\halex-YYYYMMDD.log` (human) + `.json` (compact structured) — one sink pair, rolling daily, retention `diagnostics.retainDays` (14) and size cap `maxTotalMB` (50).
- Levels: `Verbose` (off by default; raw HTTP timings), `Debug` (flag/mod details), `Information` (default), `Warning`, `Error`, `Fatal`. Switchable live in UI; `--verbose` flag.
- Context properties: `LaunchId`, `Component`, `Version` (Roblox guid), `HalexVersion`.
- **Redaction at the source:** `LaunchRequest`, URIs, headers go through `Redactor` before they ever hit a sink (SECURITY §6) — scrubbing at export is a second layer, not the first.
- Crash handling: `AppDomain.UnhandledException` + `TaskScheduler.UnobservedTaskException` + dispatcher handler → `Logs\crash-<ts>.json` (exception chain, stack, last 200 log events, environment summary).

**Export (P1).** UI "Export diagnostics" / `--export-diagnostics <file.zip>` creates a zip with: scrubbed recent logs, crash files, `system.json` (OS build, .NET version, CPU arch, Halex version, installed Roblox versions guids, mirror health), **sanitized** settings/flags/profiles/mod-manifest (paths home-relative), and — only if user ticks it — the scrubbed tail of the latest Roblox Player log. A **preview pane lists every file and shows a diff-style "N redactions made"**; nothing is sent anywhere; user attaches manually.

**Doctor (P1, `halex doctor`).** Checks: registry state; version dir integrity (marker + exe exists); config schema validity; free disk; reachability of each mirror & version endpoint (with timings); clock skew vs HTTP `Date`; AV exclusion hint; leftover staging/locks; Discord pipe presence; prints pass/warn/fail table, exportable.

**Edge cases.** Log dir not writable (fall back to `%Temp%\Halex-fallback.log`, banner); log flood (rate-limit identical messages, 1000-line/s cap); disk full; very long lines (truncate 4 KB); non-ASCII usernames in paths (scrubber handles Unicode); export on a crashed install (works from CLI with minimal init).

**Config.** `settings.diagnostics.{logLevel,retainDays,maxTotalMB,includeRobloxLogInExport}`.

---

## F-09 Safe mode / vanilla launch — P0

**Purpose.** One reliable escape hatch if flags/mods/integrations break Roblox.

**Behavior.** `--safe`, UI "Launch vanilla", and automatic offer after 2 early Player exits: skips flag write (writes **empty** `ClientAppSettings.json`? — policy: *removes* the file), skips mod reconcile (and **reverts** applied mods for that version first so vanilla is truly vanilla), disables integrations for the session. One-shot; does not alter saved config.

**Edge cases.** Revert failing on locked files (warn: not fully vanilla); safe launch while another non-safe Player of same version is running (warn; can't revert live files).

---

## Cross-cutting acceptance rules
- Every feature has: unit tests for pure logic, at least one integration test using the local test server/fixtures, and a documented off switch (except P0 core).
- No feature may add a network destination not listed in SECURITY §7.
- Every user-visible failure has a log line with a stable error code (`HLX-<AREA>-<NNN>`) documented in `docs/errors.md` (created in Phase 1).
