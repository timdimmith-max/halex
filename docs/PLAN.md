# Halex — Executive Blueprint & Roadmap

> Status: DRAFT v0.1 — awaiting approval. No application code exists yet.
> Companion docs: [ARCHITECTURE](ARCHITECTURE.md) · [FEATURES](FEATURES.md) · [CONFIG_SCHEMA](CONFIG_SCHEMA.md) · [SECURITY_AND_COMPLIANCE](SECURITY_AND_COMPLIANCE.md) · [PROGRESS](PROGRESS.md)

---

## 1. Vision

Halex is an open-source, Windows-only **bootstrapper** for the Roblox Player. It owns the install → update → launch pipeline that the official `RobloxPlayerLauncher.exe` normally owns, and adds user-controlled configuration around it.

It is in the same product category as Bloxstrap/Corestrap, Fishstrap and Voidstrap. Halex competes on:

| Pillar | Meaning |
|---|---|
| **Fast** | Cold start to visible progress ≤ 300 ms; no-op launch (already up to date) adds < 150 ms before `RobloxPlayerBeta.exe` spawns; idle footprint < 60 MB RSS while watching logs. (Targets — measured in Phase 3/5, not promises.) |
| **Resilient** | Survives CDN mirror outages, rate limits, truncated downloads, locked files, Roblox rolling out a version mid-install, and Roblox re-hijacking the URI handler. Never leaves a half-installed version that can be launched. |
| **Transparent** | Everything it does to a Roblox install is: (a) a documented file write in a known location, (b) reversible, (c) logged. |
| **Safe** | Zero interaction with the Roblox process address space. Zero credential handling. See SECURITY_AND_COMPLIANCE. |
| **Clean config** | Versioned, migratable, human-editable JSON. Presets and per-game profiles instead of one giant flag blob. |

## 2. Non-goals (hard line)

Halex is a **bootstrapper**. The table below is the contract: anything in the right column will be rejected in review, regardless of how it is requested.

| In scope (bootstrapper features) | Out of scope — never built, never merged |
|---|---|
| Download/verify/extract official Roblox packages from Roblox's CDN | Patching, replacing, or re-signing `RobloxPlayerBeta.exe` or any Roblox DLL |
| Write `ClientSettings\ClientAppSettings.json` (FastFlags) via the client's own supported mechanism | Any DLL injection, manual mapping, remote threads, hooks into the Roblox process |
| Overlay **content** files (textures, sounds, fonts, sky, cursors) on top of `content\` | Overlaying executables/scripts/native code; bypassing client integrity or content checks |
| Read Roblox's own **log files** (read-only, shared-access) | `OpenProcess` with VM read/write rights, `ReadProcessMemory`, `WriteProcessMemory`, debugger attach |
| Discord Rich Presence from log-derived public info | Script execution, executors, "Lua runners", teleport/speed/noclip anything |
| Hold the client's singleton mutex for multi-instance (opt-in, caveated) | Bypassing or tampering with Hyperion/Byfron (anti-cheat) in any form |
| Call **public, unauthenticated** Roblox web APIs (game name, thumbnails, version) | Reading/storing `.ROBLOSECURITY`, browser cookie stores, Roblox `LocalStorage`, or using any authenticated Roblox API |
| Self-update from GitHub Releases with hash (and signature) verification | Telemetry, usage analytics, remote config that changes behavior without user knowledge |
| Diagnostics export with sensitive data scrubbed (user previews before saving) | Auto-uploading logs anywhere |

Other non-goals for v1.0: macOS/Linux/Wayland; Roblox Studio management; mobile/UWP/Microsoft Store Roblox; ARM64 (revisit post-1.0); an installer-less "portable-mode" that skips URI registration (maybe P2); plugin/extension API.

## 3. Design principles

1. **Fail closed on integrity, fail open on convenience.** Hash mismatch / path escape / unknown package ⇒ abort install. Mod apply failure / RPC failure / region lookup failure ⇒ log and still launch the game.
2. **Never mutate a live version directory structurally.** New version ⇒ new directory ⇒ atomic rename. Only FastFlag file and mod overlay are touched in place, and both are journaled.
3. **Roblox's endpoints are undocumented and will drift.** Every external contract is isolated behind one adapter + a nightly "canary" test that hits the live endpoint (see ARCHITECTURE §6.4).
4. **One writer for state.** Only the coordinator (leader) process writes config/state; others forward via named pipe.
5. **No dependency for < ~100 lines of code** unless it is a security- or protocol-critical piece (resilience, Discord IPC).
6. **Every setting has a safe default and a documented reason** (CONFIG_SCHEMA).
7. **Do not copy code from other bootstrappers without license compliance.** Reading them for behavior is fine; reuse requires attribution under their license (Bloxstrap is MIT). Track in ADR-009.

## 4. Assumptions & constraints

- Target: Windows 10 1809+ / Windows 11, x64. Per-user install, **no admin rights** required, ever (HKCU only, `%LocalAppData%` only).
- Roblox Player ships as zip packages listed in `{versionGuid}-rbxPkgManifest.txt` on `*.rbxcdn.com`. Hashes in that manifest are **MD5** — Halex verifies them, then additionally records SHA-256 in its own cache index for at-rest tamper detection.
- Roblox may at any time: change CDN hosts, change package names/layout, restrict which FFlags are honored (allowlist), restrict non-production channels, or change anti-cheat behavior. Halex must degrade to "launch stock Roblox" rather than break.
- No official Roblox support or endorsement. README must say so; no Roblox logos/trademarks in branding.
- Runtime (ADR-001, **Accepted**): **.NET 10 LTS.** Verified 2026-12-17: .NET 8 and .NET 9 both ended support 2026-11-10; .NET 10 supported to 2028-11-14; SDK 10.0.404 already installed.
- Live-checked Roblox contracts (endpoints, manifest, mirrors, Range, log formats) are recorded in `docs/spikes/LIVE_CHECKS_2026-12-17.md`; default channel is `LIVE`, non-LIVE channels return 401 anonymously.
- Real-world note: this dev machine's `roblox-player` handler currently belongs to **another bootstrapper** (`… -player "%1"`). First-run must detect and name the current owner, back it up, and ask before replacing.

## 5. Phased rollout

Each phase ends with a tagged pre-release and a demo checklist. Do not start phase N+1 work (beyond spikes) until phase N exit criteria are green.

### Phase 0 — Scaffolding (≈ 2–3 days)

**Deliverables**
- Solution + projects: `Halex.App`, `Halex.Core`, `Halex.Config`, `Halex.Integrations`, `Halex.Tests` (+ dev-only `Halex.Cli`, see ADR-006).
- `Directory.Build.props` (nullable on, warnings-as-errors, analyzers, `BannedSymbols.txt` banning process-memory APIs), `.editorconfig`, `global.json`, central package management, lock files.
- CI (GitHub Actions, `windows-latest`): restore → build → test → publish single-file → upload artifact. Nightly job for live-endpoint canary tests.
- Logging skeleton (Serilog → `%LocalAppData%\Halex\Logs\`), `Paths` service (the only place that knows the storage layout).
- `LICENSE`, `README` (with non-affiliation + anti-cheat stance), `SECURITY.md`, `CONTRIBUTING.md`, issue templates.
- **Research spikes** (output = markdown notes in `docs/spikes/`, no production code):
  - S1: capture official launcher's exact `RobloxPlayerBeta.exe` argv for `roblox-player:` and `roblox:` URIs (Process Monitor on a stock install).
  - S2: capture real `rbxPkgManifest.txt` + package list; confirm package→directory map.
  - S3: capture real Player log lines for join/teleport/leave; build regex fixture set.
  - S4: confirm channel endpoints and current restrictions on non-production channels.

**Exit criteria**
- [ ] `dotnet build -c Release` clean with 0 warnings on CI and locally.
- [ ] `dotnet test` runs (≥ 1 smoke test per project) green on CI.
- [ ] `dotnet publish` produces a single `Halex.exe` that starts, logs one line, exits 0.
- [ ] Banned-API analyzer demonstrably fails the build when `ReadProcessMemory` is referenced (negative test).
- [ ] Spikes S1–S4 written up; any contradiction with ARCHITECTURE.md is fixed in the docs first.

### Phase 1 — Core Engine + CLI (≈ 2 weeks)

**Deliverables** (all headless, driven by `Halex.Cli` and tests)
- `VersionResolver` (primary API + fallbacks + offline cache).
- `PackageManifest` parser; `PackageMap` (zip → install subdir).
- `Downloader`: parallel, mirror failover, retry/backoff, resume (`.part` + Range), MD5 verify, content-addressed package cache.
- `SafeExtractor` (zip-slip, zip-bomb, reparse-point, reserved-name defenses) → staging dir → atomic move; install journal + crash recovery.
- `LaunchRequest` URI parser/validator → `ProcessStartInfo.ArgumentList` builder.
- `Coordinator`: single-instance mutex, named-pipe forwarding, per-version file locks.
- `RegistryService`: register/unregister/drift-detect/repair `roblox-player` and `roblox` with backup/restore.
- `Pruner`: remove old versions (never a running one).
- CLI verbs: `version`, `install [--channel]`, `launch <uri>`, `register`, `unregister`, `prune`, `doctor`.

**Exit criteria**
- [ ] On a machine with **no** Roblox installed, `halex launch "<real roblox-player: URI>"` installs and joins a game.
- [ ] Kill -9 during download → rerun resumes from `.part` (asserted by byte counters in test).
- [ ] Kill -9 during extraction → rerun leaves no launchable partial version; staging swept.
- [ ] Simulated outage tests (local HTTP test server): host 1 down, host 1+2 down, 429 with `Retry-After`, truncated body, wrong MD5, 404 on package → each ends in the specified state (ARCHITECTURE §7).
- [ ] Zip-slip corpus (≥ 15 malicious archives) all rejected; nothing written outside staging.
- [ ] URI fuzz corpus (≥ 100 payloads incl. injection strings) never produces an argv element not derived from allowlisted fields.
- [ ] Two simultaneous launches: one install, two games launched, no mutex/file-lock exceptions surfaced.
- [ ] Unregister restores the previous handler byte-for-byte (registry diff test).
- [ ] Line coverage ≥ 80 % on `Halex.Core` parsing/extract/URI/registry modules.

### Phase 2 — FastFlags & Mods (≈ 1.5 weeks)

**Deliverables**
- `Halex.Config` models, serializer (atomic write, unknown-field preservation), migration chain, validator.
- `FlagStore`: typed flags, presets, profile resolution by `placeId`, conflict/deprecation rules, deterministic `ClientAppSettings.json` writer.
- Flag catalog (bundled snapshot + optional refresh) and "stale/unknown flag" detection.
- `ModEngine`: pack discovery, priority merge, hash-tracked apply/restore journal, denylist enforcement.
- CLI verbs: `flags list|set|unset|preset|validate|apply`, `mods list|enable|disable|apply|revert`.

**Exit criteria**
- [ ] Same inputs ⇒ byte-identical `ClientAppSettings.json` (sorted keys, stable formatting).
- [ ] Removing a mod pack and re-applying restores **byte-identical** originals (SHA-256 assertion over full `content\` tree).
- [ ] Crash injected mid-apply (test hook) ⇒ next launch's journal replay converges to correct state.
- [ ] Overlay of `.exe/.dll/.sys/.bat/.ps1/...` rejected with clear error.
- [ ] Config migration tests: golden fixtures for every historical schema version load and upgrade.
- [ ] Corrupt `flags.json` ⇒ quarantined as `.corrupt-<ts>`, defaults used, user told; file never silently overwritten.

### Phase 3 — UI & UX (≈ 2 weeks)

**Deliverables**
- WPF app shell, tray icon, single hand-written resource dictionary (light/dark/system), no third-party UI toolkit.
- Launch dialog / splash: aggregated byte + package progress, ETA, cancel.
- Main window (dense, keyboard-navigable): Dashboard · FastFlags (presets, table, raw JSON editor w/ live validation) · Mods · Integrations · Settings · Diagnostics · About.
- First-run flow: register handlers, show what will be changed, import existing Roblox/Bloxstrap-style flag JSON (optional).
- Accessibility pass (UIA names, focus order, high-contrast, 150 % DPI).

**Exit criteria**
- [ ] Cold start → dialog visible ≤ 300 ms on reference machine (documented spec) — or the miss is recorded as an ADR with a plan.
- [ ] Progress bar monotonic; final reported bytes within 2 % of actual transferred.
- [ ] Cancel returns control in < 500 ms and leaves resumable `.part` files.
- [ ] No-op launch shows **no** window (dialog delayed, cancelled if work completes within `dialogDelayMs`).
- [ ] UI never blocks on network/disk (all work off the dispatcher); verified by a dispatcher-stall test (> 100 ms stalls fail the test).
- [ ] Keyboard-only walkthrough of every screen; Accessibility Insights has 0 critical issues.

### Phase 4 — Integrations & Self-Updater (≈ 2 weeks)

**Deliverables**
- `LogWatcher` (tail newest `*_Player_*` log, regex pack hot-swappable, state machine: Idle → Joining → InGame → Teleporting → Left).
- `placeId`/`jobId`/server IP extraction; public-API enrichment (game name, icon); optional region lookup.
- Discord Rich Presence (opt-in), session history (`sessions.jsonl`).
- Multi-instance toggle; deployment channel selector with fallback.
- Self-updater: GitHub Releases check (ETag), SHA-256 + signature verification, rename-swap, rollback.

**Exit criteria**
- [ ] Replay-tests: recorded log fixtures (join, teleport, server-hop, crash, normal leave) produce expected event sequences.
- [ ] Log watcher survives log rotation, file recreated, and Player crash (no zombie handles — `FileShare.ReadWrite|Delete`).
- [ ] RPC clears within 5 s of Player exit (incl. crash).
- [ ] No third-party network call happens unless its toggle is on (verified by network-capture test with all toggles off).
- [ ] Self-update: tampered asset (hash mismatch), wrong signature, downgrade offer, and redirect to non-allowlisted host are each rejected; failed swap rolls back to previous exe and next start works.
- [ ] Channel with 401/403/404 falls back to production with a visible notice.

### Phase 5 — Hardening & Release (≈ 2 weeks)

**Deliverables**
- Security review against SECURITY_AND_COMPLIANCE checklist; fuzz runs (URI, manifest, zip, JSON configs).
- Code signing (Authenticode) + SmartScreen reputation plan; pre-submission to Microsoft Defender false-positive portal.
- Reproducible-ish release pipeline: tag → build → sign → `SHA256SUMS` + detached signature → GitHub Release.
- Uninstaller (Apps & Features entry), `--purge` option, portable zip.
- Public docs site/README, FAQ, troubleshooting (incl. "Roblox re-registered itself").
- Closed beta (≥ 20 users, ≥ 2 weeks) with crash/diagnostic reports from the export feature.

**Exit criteria**
- [ ] All P0 and P1 items in FEATURES.md DONE; P2 explicitly deferred or DONE.
- [ ] 0 open severity-high security findings; threat-model table reviewed with owner sign-off.
- [ ] Clean uninstall verified on fresh Win10 + Win11 VMs: registry diff = pre-install state, no leftover processes/mutexes.
- [ ] Beta: crash-free launch rate ≥ 99 % over ≥ 500 launches; zero reports of Roblox bans attributed to Halex-specific behavior (investigated, not dismissed).
- [ ] Release artifacts verified end-to-end by an independent person following only the README.

## 6. Top risks

| # | Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|---|
| R1 | Roblox restricts FFlag allowlist / mods / channels / multi-instance | High | Med | Feature flags per integration; `compat.json` kill switch (P1); graceful no-op; docs state features may stop working. |
| R2 | Anti-cheat flags a bootstrapper behavior | Low–Med | **High** | Content-only overlays, no binary/process interaction, conservative defaults, multi-instance off by default with warning, track community reports, kill switch. |
| R3 | CDN/API contract change breaks installs | Med | High | Adapter layer, nightly canary, fallbacks, offline last-good version launch, fast patch release path. |
| R4 | Roblox's official updater re-registers `roblox-player` | High | Med | Drift detection on every Halex start + tray/UI banner + one-click repair (ARCHITECTURE §9). |
| R5 | AV/SmartScreen false positives (unsigned, registry + process spawn + downloads) | High | Med | Code signing, no packers/obfuscation, publish source + hashes, Defender portal submissions. |
| R6 | Mod/flag corruption leaves Roblox unlaunchable | Med | High | Journaled apply, "launch vanilla" safe-mode switch (`--safe`), automatic fallback after N failed launches. |
| R7 | Supply-chain compromise (dependency or release pipeline) | Low | **High** | Few deps, lock files, Dependabot, signed releases, 2FA/protected tags, SBOM. |
| R8 | Runtime EOL (.NET 8/9) | Certain | Low | ADR-001: choose .NET 10 LTS. |
| R9 | Scope creep into "feature parity with Bloxstrap" | High | Med | P0/P1/P2 discipline; PROGRESS.md decision log; no P2 before P0/P1 done. |

## 7. Definition of done for v1.0

All Phase 5 exit criteria + FEATURES.md P0/P1 complete + SECURITY checklist signed + docs accurate (docs are source of truth; any divergence found during build is fixed in the doc in the same PR).

## 8. Decisions needed from you before Phase 0

1. **Runtime:** ~~decided~~ → **.NET 10 LTS** (8 and 9 are already out of support; verified).
2. **License:** MIT (recommended; permissive, matches ecosystem) vs GPL-3.0.
3. **Packaging:** self-contained single-file (~60–90 MB compressed, zero prerequisites; recommended) vs framework-dependent (~few MB, requires Desktop Runtime).
4. **Code signing:** budget/plan (OV cert vs Azure Trusted Signing vs unsigned-for-beta).
5. **GitHub org/repo name** (needed by self-updater allowlist and README).
6. **Discord application ID:** you register one at discord.com/developers (name "Halex").
7. **Dev-only `Halex.Cli` project** — accept as 6th project? (Recommended; makes Phase 1 testable without UI.)
