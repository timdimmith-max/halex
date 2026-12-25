# Implementation notes (v0.1 vertical slice, 2026-12-17)

What exists, what was verified against real Roblox, deliberate shortcuts, and known gaps. The other docs describe the design; this file says where the code differs or is incomplete.

## Verified against real systems
| Check | Result |
|---|---|
| Live install via `halex-cli install` into a sandbox root | 21 packages, ~44 s, installed atomically |
| Installed tree vs. another bootstrapper's install of the same version | 2864 / 2866 files identical by path; differences: `AppSettings.xml` formatting, one font that bootstrapper had modded; ours additionally keeps the WebView2 runtime installer + `.halex-complete` |
| Real `RobloxPlayerBeta.exe` started by the published `Halex.exe` with a (fake-ticket) `roblox-player:` URI as the single argument | Player ran and **consumed the URI** (our `launchtime` appears in its log as `browserEpoch`). Not verified: an actual successful game join |
| Nightly canary (`HALEX_CANARY=1`) | version API shape, manifest on all 3 mirrors, every package in `PackageMap`, `Accept-Ranges`, non-LIVE channels → 401 |
| Banned-API guard | planted `ReadProcessMemory` P/Invoke, TLS-callback bypass and `Process.Start("calc")` → script exits 1, compiler raises RS0030 |
| Tests | 161 (parsing fuzz, zip-slip corpus, downloader vs local server incl. resume/failover/429/bad-MD5, installer, mods, registry in isolated hive, coordinator incl. abandoned mutex, E2E pipeline with a fake CDN and a harmless exe, updater tamper/bad-signature/downgrade/host checks, log-sink redaction) |
| UI | all five pages rendered and inspected; splash viewed in demo mode |

Observations from the real Player log (not Halex bugs, recorded for later): `LoadSettingsZstdDictionary … does not exist or is empty` appeared once in our launch although the file is present and identical to the other install; `ClientBlockedImage Blocked DLL` appears in 2 of 5 launches from the other bootstrapper too.

## Differences from the planning docs
- Single argument launch (ADR-019) instead of `--app -t … -j …`.
- ECDSA P-256 signatures (ADR-018); `Release.Repo`/`PublicKeyB64`/`AppHost.DiscordAppId` are blank, so self-update and Discord presence are **disabled** until the maintainer sets them.
- Session history default off (ADR-017). `storeJobIds`/`storeIps` settings were dropped: job ids are always hashed and IPs never stored.
- No tray icon (ADR-020). Halex is invisible while watching a game (only with opt-in features).
- Flag policy denylist is a regex in `FlagValidator`, not `flag_policy.json`; presets are in code, not `presets.json`; no flag catalog.
- Mirror health is in-memory (not persisted to `state.json`); no automatic parallelism drop after a 429.
- Resume uses the manifest MD5 as `If-Range` (CDN ETag == MD5, verified); no `.part.meta` file.
- Hash cache for mods not implemented (files are re-hashed each launch).
- Dialog "queued launches" counter and the `--safe` offer after early exits are not implemented; `--safe` and the Settings toggles work.

## Known gaps (priority order)
1. Real join end-to-end on a registered machine (ticket charset, `roblox://` deep link, teleport/crash log lines).
2. Self-update is implemented and tested but not wired into the UI/startup check; kill switch (`compat.json`) not built.
3. Stale/unknown FastFlag detection, profile editor UI, JSON Schema generation to `/schemas`, golden config fixtures per schema version.
4. `docs/errors.md` catalog of `HLX-*` codes.
5. Tray icon + live status; first-run wizard; per-launch queue indicator.
6. Central package management + lock files, CONTRIBUTING, PR template, code signing, clean-VM install/uninstall tests, portable zip.
7. Crash-injection tests for mod apply and install (journals exist; fault injection does not).

## Safe-to-know behaviors
- Nothing registers URI handlers until the user clicks the Dashboard button (or runs `--install-handlers`). The previous owner is backed up once and restored by *Restore previous launcher* / `--uninstall`.
- `HALEX_ROOT=<dir>` or `halex-cli --root <dir>` sandboxes everything away from `%LocalAppData%\Halex`.
- Only OS API calls beyond the BCL: `DwmSetWindowAttribute` (own window title bar), `OpenProcess(QUERY_LIMITED)` + `QueryFullProcessImageNameW` + `CloseHandle` (is a Player running from this folder?), `MoveFileExW` (delete running exe at reboot on uninstall). Enforced by `build/check-banned.ps1`.

## Sandbox safety (added after an incident)
A dev run with `HALEX_ROOT` once rewrote the real `roblox-player`/`roblox` handlers (a consent dialog returned "Yes" with no one clicking). The handlers were restored from Halex's own backup. Fixes: a non-default root now uses a separate registry area (`HKCU\Software\HalexSandbox`) and its own uninstall key (test: `SandboxTests`); there is no modal first-run prompt, registration only happens from the Dashboard button or `--install-handlers`.

---

# Phase 2 upgrade: optimization, engine settings, modding, per-tab Advanced (2026-12-17)

## Measured performance (same machine, same sandbox, median of 5–6 runs)
| Metric | Before | After | Change |
|---|---|---|---|
| Start → window visible | 1147 ms | 663 ms | **−42 %** |
| Join-link click → Roblox process started (up-to-date install) | 1842 ms | 1009 ms | **−45 %** |
| RAM with the window open | 239 MB | 135 MB | **−44 %** |
| RAM while waiting on a running game (no window) | 138 MB | 18 MB | **−87 %** |
| Exe size | 65 MB | 126 MB | +61 MB (trade-off, see below) |

What produced it: single-file **compression off** (it decompressed 140 MB on every start; biggest win), non-concurrent GC, no tiered PGO, `SatelliteResourceLanguages=en`, the **version lookup now starts before WPF initializes** (overlaps ~250 ms of network with UI start-up), and an explicit working-set trim while Halex only waits on a game (`MemoryTrim`, own process only).

Tried and rejected, recorded so nobody repeats them:
- **InvariantGlobalization** (452 ms start): crashes WPF's font cache (`CultureInfo("en")`) the moment a text box renders. Setting `PredefinedCulturesOnly=false` did not fix it. Found by screenshot-walking every page, not by the first benchmark.
- **ReadyToRun**: no measurable gain once the other knobs were set, and +18 MB.
- Not done: skipping WPF entirely for no-op launches (would save ~250 ms more, but needs a second leader/pipe path; revisit if launch latency matters again).

Other speed/disk work: hash cache for mods (repeat launches skip re-reading files; fast path skips everything when the journal already matches), flag file is not rewritten when unchanged, bandwidth limiter (shared token bucket), adaptive parallelism (first 429/403 drops that install to 2 concurrent downloads), mirror health + measured throughput persisted in `state.json` (fastest mirror tried first, by whole 2× bands so near-equal hosts don't flap), package cache pruned to the newest N versions using stored manifests (never prunes if a manifest is missing), stale `.part` files swept after 7 days.

## Engine settings (new "Engine" tab)
Friendly controls compile to client flags: renderer, FPS cap, MSAA, forced quality level, grass off, LOD distance, FPS overlay, and an experimental network group (physics send rate, MTU, resend buffer), plus presets *Low-end / Balanced / Max FPS / Quality*.
- **Every flag was verified to exist** in the real client build by scanning `RobloxPlayerBeta.exe` (the client stores each flag name, minus its type prefix, as an ASCII string). Test `RealClientHasTheFlagsTheEngineTabUses` re-checks this against a real install (`HALEX_REAL_CLIENT=<version dir>`).
- "Exists in the build" is not "honored": Roblox may still ignore flags outside its allowlist. The UI says "confirmed present in your Roblox build" and marks missing flags `✕ … will be ignored`.
- This scan also provides **stale-flag detection** for FastFlags (Advanced → *Check flags*, *Remove flags not in this build*), cached per Roblox version. It immediately found that `DFFlagTextureQualityOverrideEnabled` / `DFIntTextureQualityOverride` (used by other bootstrappers, and by one of Halex's own early presets) no longer exist; that preset was removed.
- Layering is engine < your flags < per-game profile; *Advanced → Show effective flags* lists every flag with its source.
- The catalog Roblox serves publicly (`…/v2/settings/application/PCDesktopClient`, ~27k server-controlled flags) does **not** contain the community's local flags, so it cannot be used for validation.

## Modding
- **Profiles** (named sets of packs/order/switched-off files, one-click switch).
- **Per-file toggles** and a **conflict view** (which pack wins each path, which pack is overridden).
- **Live preview** (`ModEngine.Plan`: add / replace / restore, nothing written) and **Apply now** (hot apply; refuses while that Roblox version is running).
- **Share/import**: export a pack as zip + `pack.json` (name, author, version, SHA-256 per file); import shows a preview (usable vs refused files, checksum mismatches, overlaps with packs you already use), extracts safely into staging, unwraps a single wrapper folder, drops anything the policy refuses, never overwrites an existing pack, and adds the pack **switched off**.

## Advanced settings: one section per tab (no global Advanced tab)
Dashboard (link handling, disk usage, cache clearing, reinstall, mirror speeds), Engine (effective flags, re-check, reset), FastFlags (build check, raw JSON, per-game profile editor), Mods (policy, housekeeping), Integrations (Discord details, history size/CSV, privacy hosts), Settings (channel, parallelism, bandwidth, retries, stall time, mirrors, cache depth, dialog delay, strict links, logging, update channel, reset).

## New / changed config keys
`flags.json`: `engine{renderer,fpsCap,msaa,qualityLevel,grassOff,lodDistance,showFps,physicsSendRate,mtu,resendBuffer,preset}`. `mods_manifest.json`: `packs[].disabledFiles`, `profiles[]`, `activeProfile`. `settings.json`: `download.{bandwidthLimitKBps,retryAttempts,stallSeconds,packageCacheVersions}`, `versions.trimMemoryWhileIdle`. Per-game profiles are now editable in the UI (`Config\profiles\*.json`). All additive: no `schemaVersion` bump needed (unknown/missing keys default).

## Still open after this round
Tray/live status; first-run wizard; self-update wiring; JSON Schema generation; golden config fixtures; crash-injection tests; an allowlist check against whatever Roblox publishes about honored flags (the only authoritative test is whether a flag changes behavior in-game, which Halex can't observe).

---

# Round 3: Fluent UI redo, tray, self-update, direct play (2026-12-17)

## What changed
- **UI rebuilt on WPF-UI 4.3 (Fluent, Mica)** to match the Bloxstrap/Corestrap-style references: a home window (logo, *Roblox Player → Launch*, Settings, status column) and a separate **Settings window** with a left nav (Integrations, Bootstrapper, Mods, Engine Settings, FastFlags, Appearance, then Halex and About at the bottom), card rows with orange toggle switches, and a collapsed **Advanced** card on every page that has power options. Changes save instantly; the footer only has *Close*. This **supersedes ADR-002** (no UI toolkit) at the user's request.
- **Branding:** the helix was cut out of the blue square into a transparent PNG/ICO (`src/Halex.App/Assets`) and is used as the exe icon, title-bar icon, tray icon, progress dialog, home and About. No wordmark anywhere.
- **Direct play:** a join link with nothing to show now runs the entire launch **without creating any WPF/Fluent window** (`FastPath`). If real work appears (a download), the delay passes, or something fails, the already-running pipeline is handed to the UI. Eligible only when no integration needs Halex to stay alive (Discord, history, region, multi-instance, tray-while-playing all off).
- **Tray icon** (WPF-UI tray): *Open Halex, Settings, Launch Roblox, Close Roblox (while playing), Check for updates, Quit*. Appears when **Close to tray** is on and the window is hidden, or while Roblox runs if **Show tray icon while Roblox is running** is on. Both off by default.
- **Self-update wired in:** checks on start (every 6 h, GitHub Releases for `timdimmith-max/halex`), shows status/buttons on the home window, Halex page and tray; downloads and verifies (ECDSA signature over `SHA256SUMS`, then SHA-256 of the exe), applies **silently when Halex next closes** or via *Restart to update*. The signing keypair was generated; the **public key is compiled in**, the **private key is at `%USERPROFILE%\.halex\signing-key.txt`** (never commit it; add it as the `HALEX_SIGNING_KEY` repo secret).
- Home *Launch* starts Roblox with no game (`launchmode:app` link, verified to start and stay running).

## Measured (same machine)
| Metric | Round 2 | Now |
|---|---|---|
| Join-link click → Roblox process started (up to date) | 1009 ms | **322 ms** (originally 1842 ms) |
| Start → home window visible | 663 ms | 594 ms |
| RAM, home window open | 135 MB | 197 MB (Fluent/Mica cost) |
| RAM while a game runs with tray on | – | ~23 MB after trim |
| Exe size | 126 MB | 132 MB |
Direct play shows no window and leaves no process behind (verified: Halex gone 4 s after the game starts).

## Known limits
- GitHub has the repo but **no releases yet**, so the live check correctly reports "up to date". Updates start working when a signed release with a higher version is published (tag `vX.Y.Z` runs `.github/workflows/release.yml`; the workflow needs the `HALEX_SIGNING_KEY` secret).
- The first update path (`Restart to update`) swaps the installed `App\Halex.exe`; it was unit-tested (swap, rollback, tamper, bad signature, downgrade) but not exercised against a real GitHub release.
- The fast path shows a plain system message box (not Fluent) if a link is rejected as unsafe, because no app window exists at that point.

---

# Round 4: public-release readiness (2026-12-17)

- **Discord:** application id `1583171528567164950` is set; verified live (`halex-cli presence-test` connected through the app id and showed an activity on a real profile).
- **Kill switch:** the latest release may carry a signed `compat.json` (`{"schemaVersion":1,"disable":["multiInstance","mods","flags","channels"],"message":"…"}`) plus `compat.json.sig` (made with `halex-cli sign compat.json`). Halex checks it with the update check, verifies it with the compiled-in key, stores it in `state.json`, shows the message on the home screen and turns those features off. It can only disable, never enable. Unsigned or badly signed notices are ignored.
- **Auto-rollback:** before a new build is swapped in, `state.selfUpdate.pendingFrom` is set. If the new build crashes on start, or fails to become healthy (15 s alive, a completed launch, or a clean exit) within 3 starts, the previous exe is restored from `Halex.exe.old` and restarted.
- **Bug found and fixed by the new crash-injection test:** a crash between "start applying mods" and "commit" could make the next run treat an already-modified file as the original and overwrite its backup (original lost). The mod journal now records every planned file with its true original hash and backup **before any file is written**; recovery converges and originals still restore byte-identical.
- **JSON Schemas** generated from the models into `/schemas` (`halex-cli schemas schemas`); a test fails on drift. **Golden v1 config fixtures** for all five files (unknown fields preserved) plus a guard that every `Current` version has fixtures. **Error catalog** `docs/errors.md` (test fails if a code in source is undocumented). A test also checks the repo contains no private key material.
- **Supply chain:** NuGet lock files committed, CI restores with `--locked-mode`, Serilog pinned.
- **Release:** workflow also builds a portable zip; `SHA256SUMS` covers both.
- **Repo files:** `CONTRIBUTING.md`, `PRIVACY.md`, `THIRD_PARTY_NOTICES.md`, PR and issue templates.

## Needs the maintainer (cannot be done from here)
1. Push the code to `github.com/timdimmith-max/halex`. (The `gh` login on this PC is a different account, so nothing was pushed or configured.)
2. Add the repo secret `HALEX_SIGNING_KEY` = contents of `%USERPROFILE%\.halex\signing-key.txt`.
3. Tag `v0.1.1` (must be higher than the built-in 0.1.0) to publish the first release.
4. Optional: an Authenticode code-signing certificate to reduce SmartScreen warnings.
5. Discord Developer Portal: upload an art asset or description for the application so the presence looks right.

---

# Round 5: published (2026-12-17)
- Code pushed to `github.com/timdimmith-max/halex`; `HALEX_SIGNING_KEY` secret set; CI green on GitHub (build, 231 tests, banned-API check, single-file publish, locked restore).
- **Release v0.1.1** built and signed by the release workflow: `Halex-win-x64-0.1.1.exe`, `…-portable.zip`, `SHA256SUMS`, `SHA256SUMS.sig`.
- **Updater verified end to end against the real release:** a 0.1.0 build found 0.1.1, downloaded and verified it (signature + SHA-256), and swapped it in on exit; the installed exe's SHA-256 equals the one in the official `SHA256SUMS`.
- Two release-pipeline bugs found only by running it on GitHub and fixed: lock files that embedded a `win-x64` runtime identifier (locked restore failed), and a schema exporter that depended on whether the shared JSON options had already been used.
- Tip: publishing locally with `-r win-x64` rewrites the `packages.lock.json` files; run `git checkout -- "**/packages.lock.json"` afterwards.

---

# Round 6: 0.1.3, full review and repair (2026-12-26)
A full read of the code found bugs that contradicted earlier notes in this file. `tests/Halex.Tests/RegressionTests.cs` and `AppTests.cs` hold one test per bug. User-visible changes are in [CHANGELOG.md](../CHANGELOG.md).

**Design decisions**
- **Links never block on the unknown.** Unknown or odd cosmetic fields are left out of the rebuilt link; only malformed or dangerous links are refused. Strict mode decides between "leave out" and "pass on if harmless".
- **Flag layers:** when two layers choose conflicting flags (renderers), the higher layer wins. Validation runs on what will be written, so per-game profiles are covered.
- **`FlagValidator.Allowlist`** is copied from Roblox's announcement. Check that page before each release.
- **Texture quality is not offered:** the flags are on Roblox's list, but not in the client binary we scanned.
- **Fast path does chores after the game has started:** pruning and (when due) the update download, capped at 3 MB/s. It keeps answering links and hands over at once if one arrives.
- **Rollback:** `Halex.exe.old` stays until the new build is proven. Only the leader process counts start attempts. A build that can't even load its settings also goes back. A rolled-back version is not offered again automatically.
- **Threading:** `StateFile` and `ModsManifest` are locked on the object itself, then the store lock, always in that order.
- **Client signature:** `RobloxPlayerBeta.exe` must be signed by "Roblox Corporation" (WinVerifyTrust, no revocation lookup so offline works).
- **Notice (`compat.json`)** can add folders for package names this build doesn't know. It can't redirect known packages or leave the version folder.
- **Translations:** English text is the key (`L.cs`, `Lang/*.json`). A test fails if a key no longer exists in the source. They were not checked by native speakers.

**Signing keys:** main key = `HALEX_SIGNING_KEY` secret; backup key = `%USERPROFILE%\.halex\backup-signing-key.txt`, never uploaded. If the main key is lost or stolen, put the backup key in the secret, release, and embed a new backup.

**Verified live in a sandbox:** real CDN install with signature check; windowless launch (game process after 382 ms) followed by a background self-update from GitHub; closing the window mid-download; rollback from an unreadable config; two Roblox windows at once.

**Not verified:** hiding private servers joined inside the app. The log markers come from general knowledge, not from a real private-server log.
