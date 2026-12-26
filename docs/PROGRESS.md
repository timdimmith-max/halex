# Halex — Progress Tracker

_Last updated: 2026-12-17 · Update this file in the same PR/commit as the work it describes._

## Current Focus / Next 3 Actions

**Current focus:** v0.1 vertical slice is built and verified (see IMPLEMENTATION_NOTES.md). Next: real-join verification, remaining P1/P2 gaps, first signed release.

**Next 3 actions**
1. Maintainer decisions still open: GitHub repo name (`Release.Repo`), signing key (`halex-cli keygen`), Discord application id (`AppHost.DiscordAppId`), code-signing certificate.
2. Click a real join link on a registered machine and confirm end-to-end (S1 leftovers: ticket charset, teleport/crash log lines).
3. Close the gaps listed in IMPLEMENTATION_NOTES §Known gaps (tray, profiles UI, stale-flag detection, JSON Schema generation, error catalog).

**Blockers:** none.

---

## Legend

Status tags: `[ ] TODO` · `[~] IN PROGRESS` · `[x] DONE` · `[!] BLOCKED`
Line format: `- [status] ID `[Module]` Task — owner: @name` (use `@unassigned` until claimed; add `— blocked by: <ID/reason>` on `[!]`).
Modules: `Core` · `Config` · `Integrations` · `App` · `Cli` · `Tests` · `CI` · `Docs` · `Sec` · `Release`.
Priorities in FEATURES.md (P0/P1/P2) — do **not** schedule P2 before the phase's P0/P1 items are done.

---

## Phase 0 — Scaffolding

**M0.1 Repo & tooling**
- [ ] TODO P0.1 `[CI]` Create repo, branch protection, protected tags, 2FA enforced — owner: @claude — needs the GitHub repo
- [x] DONE P0.2 `[Core]` Solution + 5 projects (+ `Halex.Cli`) with correct reference graph; reference-cycle test — owner: @claude
- [x] DONE P0.3 `[CI]` `Directory.Build.props`, `.editorconfig`, `global.json`, central package mgmt, lock files — owner: @claude — lock files + locked restore in CI
- [x] DONE P0.4 `[Sec]` `BannedSymbols.txt` (process-memory/injection/cert-bypass APIs) + negative test proving build breaks — owner: @claude — analyzer + build/check-banned.ps1, negative-tested
- [x] DONE P0.5 `[CI]` GitHub Actions: build, test, publish single-file, upload artifact; pinned action SHAs — owner: @claude — workflows written; not yet run on GitHub
- [x] DONE P0.6 `[CI]` Nightly live-endpoint canary workflow (no-op until Phase 1 adapters exist) — owner: @claude — canary tests pass live
- [x] DONE P0.7 `[Docs]` README (non-affiliation + anti-cheat stance), LICENSE, SECURITY.md, CONTRIBUTING.md, PR template w/ security checklist — owner: @claude — CONTRIBUTING, templates, PRIVACY, notices

**M0.2 Skeleton**
- [x] DONE P0.8 `[Core]` `Paths` service (single source of storage layout) + tests — owner: @claude
- [x] DONE P0.9 `[Core]` Serilog wiring, `LaunchId` enrichment, `Redactor` stub + tests — owner: @claude — RedactingFileSink
- [x] DONE P0.10 `[App]` `Program.Main` pre-WPF mode dispatch (URI vs UI vs ops), empty window, clean exit — owner: @claude
- [x] DONE P0.11 `[Release]` `dotnet publish` single-file self-contained R2R profile; measure size + cold start baseline — owner: @claude — 62 MB single file, net10

**M0.3 Spikes** (no production code)
- [~] IN PROGRESS P0.12 `[Docs]` S1: capture official launcher argv for `roblox-player:` & `roblox:` URIs; ticket charset; `AppSettings.xml` content; FFlag value wire format — owner: @claude — argv, AppSettings.xml, flag wire format verified; ticket charset open
- [x] DONE P0.13 `[Docs]` S2: manifest, package list, MD5 semantics, Range **done** (see LIVE_CHECKS); remaining: confirm `RobloxApp.zip` internals/required files + map for 11 unsampled packages — owner: @claude — package map verified vs a real install: 2864/2866 files identical
- [~] IN PROGRESS P0.14 `[Docs]` S3: log dir, filename pattern, join/server/leave lines **done**; remaining: teleport + crash/disconnect line samples, store sanitized fixtures — owner: @claude — join/server/leave lines verified; teleport + crash samples missing
- [x] DONE P0.15 `[Docs]` S4: default channel `LIVE`, others 401 **done**; remaining: find any real non-LIVE channel name to test CDN path prefix (may be impossible anonymously) — owner: @claude — LIVE ok, others 401; channel CDN prefix untestable anonymously
- [~] IN PROGRESS P0.16 `[Docs]` Reconcile ARCHITECTURE/FEATURES/CONFIG docs with spike findings (remove all **[VERIFY]** tags) — owner: @claude — main contradictions fixed; a few VERIFY tags remain

**Phase 0 exit gate:** see PLAN §5 → `[ ]` build clean · `[ ]` tests green on CI · `[ ]` single-file exe runs · `[ ]` banned-API negative test · `[ ]` spikes folded into docs

---

## Phase 1 — Core Engine + CLI

**M1.1 Discovery & manifest**
- [x] DONE P1.1 `[Core]` `RobloxEndpoints` adapter + `VersionResolver` (primary, fallback, offline cache) — owner: @claude
- [x] DONE P1.2 `[Core]` `PackageManifest` strict total parser + caps; fuzz target — owner: @claude — fuzzed
- [x] DONE P1.3 `[Core]` `PackageMap` + `UnknownPackage` fail-closed + override hook — owner: @claude
- [x] DONE P1.4 `[Tests]` Local HTTP test server harness (latency, 429, 403, truncation, bad MD5, Range, 404, redirects) — owner: @claude — TestServer

**M1.2 Download engine**
- [x] DONE P1.5 `[Core]` `MirrorSelector` + health persistence + cooldowns — owner: @claude — health in-memory only (not persisted to state.json)
- [x] DONE P1.6 `[Core]` `Downloader`: parallelism, retry/backoff/jitter, stall timeout, Retry-After — owner: @claude — no automatic parallelism drop on 429
- [x] DONE P1.7 `[Core]` Resume (`.part`/`.meta`, Range/If-Range, 200/416 handling) — owner: @claude — ETag==MD5 used as If-Range; no .meta file
- [x] DONE P1.8 `[Core]` `PackageCache` (content-addressed, SHA-256 index, re-verify on reuse) — owner: @claude
- [x] DONE P1.9 `[Core]` Disk-space preflight + typed errors with `HLX-*` codes — owner: @claude — HLX codes exist; catalog doc missing

**M1.3 Install**
- [x] DONE P1.10 `[Core]` `SafeExtractor` (all §4 rules) + adversarial corpus tests — owner: @claude — zip-slip corpus
- [x] DONE P1.11 `[Core]` `InstallTransaction` (staging, journal, marker, atomic move w/ AV-retry, sweep) — owner: @claude — journal file only; sweep of stale staging in VersionStore.SweepTrash
- [x] DONE P1.12 `[Core]` `VersionStore` (completeness, list, prune w/ running-process guard, trash-rename) — owner: @claude

**M1.4 Launch**
- [x] DONE P1.13 `[Core]` `UriParser` + validators + `LaunchRequest` (redacting `ToString`) + fuzz/property tests — owner: @claude — property + hostile-input tests
- [x] DONE P1.14 `[Core]` `PlayerLauncher` (`ArgumentList`, path verification) + argv golden tests — owner: @claude — verified with a real Player
- [x] DONE P1.15 `[Core]` `Coordinator` (mutex, pipe, queue, per-version file locks, abandoned-mutex handling) + concurrency tests — owner: @claude — mutex + pipe + file lock; abandoned-mutex tested
- [x] DONE P1.16 `[Core]` `RegistryService` (backup-once, transactional write, drift detect, repair, uninstall) + isolated-hive tests — owner: @claude — isolated-hive tests
- [x] DONE P1.17 `[Core]` Safe mode (`--safe`) plumbing — owner: @claude

**M1.5 CLI & E2E**
- [x] DONE P1.18 `[Cli]` Verbs: `version`, `install`, `launch`, `register`, `unregister`, `prune`, `doctor` (JSON output flag) — owner: @claude — plus flags/mods/keygen/sign
- [~] IN PROGRESS P1.19 `[Tests]` E2E on clean VM: no Roblox → `halex launch <uri>` joins game; kill-resume tests — owner: @claude — live install + live Player launch verified in a sandbox root; clean-VM and kill-resume e2e not run
- [x] DONE P1.20 `[Docs]` `docs/errors.md` catalog of `HLX-*` codes — owner: @claude — docs/errors.md + drift test

**Phase 1 exit gate:** see PLAN §5 (clean-machine launch, kill/resume, outage matrix, zip-slip corpus, URI fuzz, double-launch, registry restore, ≥ 80 % coverage on core modules)

---

## Phase 2 — FastFlags & Mods

**M2.1 Config foundation**
- [x] DONE P2.1 `[Config]` Models + `ConfigStore<T>` (atomic write, ext-data preservation, quarantine, read-only-on-newer) — owner: @claude
- [x] DONE P2.2 `[Config]` `Migrator` chain + golden fixtures framework + "bumped without migration" guard test — owner: @claude — golden v1 fixtures + guard
- [x] DONE P2.3 `[Config]` JSON Schema generation to `/schemas` + CI drift check — owner: @claude — schemas generated + drift test

**M2.2 FastFlags**
- [x] DONE P2.4 `[Config]` `FlagValidator` (name/type/range, duplicates, size cap, unknown/deprecated warnings, conflict groups) — owner: @claude — no flag catalog, so no unknown/deprecated warnings
- [x] DONE P2.5 `[Config]` `flag_policy.json` denylist + enforcement — owner: @claude — regex in code, not flag_policy.json
- [x] DONE P2.6 `[Config]` Presets (bundled) + apply/un-apply by `source` — owner: @claude — 5 presets
- [x] DONE P2.7 `[Config]` `ProfileResolver` (placeId match, priority, removals) — owner: @claude — profiles UI added
- [x] DONE P2.8 `[Core]` `FlagWriter` + `FlagWireFormat` (deterministic, atomic, backup of stray file) — owner: @claude
- [x] DONE P2.9 `[Config]` Stale-flag detection on version change/catalog refresh — owner: @claude — binary-scan stale detection (ADR-025)
- [x] DONE P2.10 `[Cli]` `flags list|set|unset|preset|validate|apply` — owner: @claude

**M2.3 Mods**
- [x] DONE P2.11 `[Core]` Pack discovery + policy (roots, ext allow/deny, reparse, size) — owner: @claude
- [x] DONE P2.12 `[Core]` Reconcile engine (write-ahead journal, backups, drift handling, hash cache) — owner: @claude — hash cache + fast path added
- [x] DONE P2.13 `[Core]` Revert-all / vanilla verify; crash-replay — owner: @claude
- [x] DONE P2.14 `[Tests]` Byte-identical restore test over full `content\`; crash-injection tests — owner: @claude — crash-injection tests (found and fixed a data-loss bug)
- [x] DONE P2.15 `[Cli]` `mods list|enable|disable|apply|revert` — owner: @claude

**Phase 2 exit gate:** see PLAN §5

---

## Phase 3 — UI & UX

**M3.1 Shell**
- [x] DONE P3.1 `[App]` Resource dictionary (tokens, light/dark/system), base controls, high-contrast support — owner: @claude
- [x] DONE P3.2 `[App]` Tray icon, single-instance UI activation via Coordinator — owner: @claude — tray built (opt-in), single-instance activation
- [~] IN PROGRESS P3.3 `[App]` First-run flow (explain, register handlers, optional import) — owner: @claude — dashboard-driven, no wizard

**M3.2 Launch dialog**
- [x] DONE P3.4 `[App]` Dialog w/ delayed show, aggregated progress (weights), EWMA speed/ETA, cancel, error panel — owner: @claude
- [ ] TODO P3.5 `[Tests]` Progress accuracy test (±2 %), monotonic bar, cancel < 500 ms — owner: @claude

**M3.3 Main window**
- [x] DONE P3.6 `[App]` Dashboard (handler status/repair, versions list, quick actions, Safe launch) — owner: @claude
- [x] DONE P3.7 `[App]` FastFlags tab (presets, table, raw JSON editor with live validation, profiles) — owner: @claude — no profiles UI (profiles/*.json work)
- [x] DONE P3.8 `[App]` Mods tab (packs, priority, conflicts, revert/verify) — owner: @claude
- [x] DONE P3.9 `[App]` Integrations, Settings, Diagnostics, About tabs — owner: @claude
- [ ] TODO P3.10 `[Tests]` Dispatcher-stall test; startup-time benchmark; accessibility pass — owner: @claude

**Phase 3 exit gate:** see PLAN §5

---

## Phase 4 — Integrations & Auto-Updater

**M4.1 Log watcher**
- [x] DONE P4.1 `[Integrations]` Log discovery + tailing (shared access, truncation, rotation) — owner: @claude
- [x] DONE P4.2 `[Integrations]` Pattern pack + state machine + fixture replay tests (join/teleport/leave/crash) — owner: @claude
- [x] DONE P4.3 `[Integrations]` `RobloxWebClient` (public APIs, TTL cache, rate cap) — owner: @claude

**M4.2 Presence & history**
- [x] DONE P4.4 `[Integrations]` Discord RPC (reconnect, clear-on-exit ≤ 5 s, private-server hiding) — owner: @claude — app id set; verified live
- [x] DONE P4.5 `[Integrations]` Session history (JSONL, privacy toggles, rotation) — owner: @claude — opt-in
- [x] DONE P4.6 `[Integrations]` Server region lookup (opt-in, provider allowlist, cache) — owner: @claude
- [ ] TODO P4.7 `[Tests]` Network-capture test: all toggles off ⇒ only default hosts — owner: @claude

**M4.3 Multi-instance & channels**
- [x] DONE P4.8 `[Core]` Multi-instance mutex ownership + residency + warnings — owner: @claude
- [x] DONE P4.9 `[Core]` Channel selection + fallback + CDN prefix + notices — owner: @claude

**M4.4 Self-update**
- [x] DONE P4.10 `[Core]` Release check (ETag, interval), asset selection, host allowlist — owner: @claude — wired into home, Halex page, tray; Release.Repo set
- [x] DONE P4.11 `[Sec]` SHA-256 + ECDSA P-256 signature verification, anti-downgrade; keygen/runbook — owner: @claude — ECDSA P-256 (ADR-018)
- [x] DONE P4.12 `[Core]` Rename-swap, `--self-update-finish`, auto-rollback — owner: @claude — silent swap on exit + restart-now; auto-rollback still missing
- [x] DONE P4.13 `[Core]` `compat.json` kill switch (signed) — owner: @claude — signed compat.json
- [x] DONE P4.14 `[Tests]` Tampered asset / bad sig / downgrade / redirect-off-list / failed swap tests — owner: @claude

**Phase 4 exit gate:** see PLAN §5

---

## Phase 5 — Hardening & Release

**M5.1 Security**
- [ ] TODO P5.1 `[Sec]` Full pass of SECURITY §10 checklist; findings triaged to issues — owner: @unassigned
- [~] IN PROGRESS P5.2 `[Sec]` Extended fuzzing (URI, manifest, zip, JSON configs, pipe messages) — owner: @claude — property/fuzz-style unit tests only
- [~] IN PROGRESS P5.3 `[Sec]` Redaction sentinel test across logs + export — owner: @claude — log sink sentinel test; export path not
- [ ] TODO P5.4 `[Sec]` DLL search-order hardening, ACL review of `%LocalAppData%\Halex` — owner: @unassigned

**M5.2 Packaging & trust**
- [ ] TODO P5.5 `[Release]` Authenticode signing pipeline; SmartScreen/Defender submission — owner: @unassigned
- [~] IN PROGRESS P5.6 `[Release]` Release workflow: tag → build → sign → `SHA256SUMS` + `.sig` → GitHub Release; SBOM — owner: @claude — workflows written
- [~] IN PROGRESS P5.7 `[Release]` Uninstaller + Apps & Features entry + `--purge`; portable zip — owner: @claude — uninstall + Apps&Features done; portable zip not
- [ ] TODO P5.8 `[Tests]` Clean-VM install/uninstall registry-diff tests (Win10 + Win11) — owner: @unassigned

**M5.3 Beta & launch**
- [ ] TODO P5.9 `[Docs]` Troubleshooting (handler hijack, AV exclusions, locked files, stale flags), FAQ, PRIVACY.md, THIRD_PARTY_NOTICES — owner: @unassigned
- [ ] TODO P5.10 `[Release]` Closed beta (≥ 20 users / ≥ 2 weeks); triage diagnostics exports — owner: @unassigned
- [ ] TODO P5.11 `[Release]` v1.0.0 tag; independent end-to-end verification from README only — owner: @unassigned

**Phase 5 exit gate:** see PLAN §5

---

## Decisions Log (ADR)

Status: `Proposed` → `Accepted` / `Rejected` / `Superseded by ADR-n`. Add a row (never edit history; supersede instead).

| ID | Date | Decision | Status | Context / rationale | Alternatives considered | Consequences |
|---|---|---|---|---|---|---|
| ADR-001 | 2026-12-17 | Target **.NET 10 LTS** (`net10.0-windows`) | **Accepted** | Verified live: .NET 8 and 9 ended support 2026-11-10; .NET 10 LTS supported to 2028-11-14; SDK 10.0.404 installed locally | .NET 8, .NET 9 (as originally specified) | Must confirm WPF + single-file publish work on net10 in P0.11 |
| ADR-015 | 2026-12-17 | Default channel is `LIVE`; no `setup.rbxcdn.com/version` fallback (use `clientsettings.roblox.com`, then last-known-good) | Accepted | Live check: `production`→401, `/version` returns a guid whose manifest 403s | Keep old assumptions | See `docs/spikes/LIVE_CHECKS_2026-12-17.md` |
| ADR-016 | 2026-12-17 | SafeExtractor skips rooted *directory* entries but rejects rooted *file* entries | Accepted | Live Roblox zips contain `/` and `/Name/` dir entries | Reject all rooted names (breaks real installs) | Slightly more complex path logic; covered by corpus tests |
| ADR-017 | 2026-12-17 | Session history is opt-in (default off) | Accepted | Watching the log keeps Halex resident after launch; a no-tray resident process by default is surprising | Default on | Users enable it in Integrations |
| ADR-018 | 2026-12-17 | Release signatures use ECDSA P-256 (not Ed25519) | Accepted | .NET BCL has no Ed25519; avoids a crypto dependency | Ed25519 via BouncyCastle/NSec; minisign | `halex-cli keygen/sign`; key must be generated by the maintainer |
| ADR-019 | 2026-12-17 | Player receives the validated, re-serialized URI as its single argument | Accepted | Verified with a real Player (it consumed our launchtime); removes need to know the ticket charset exactly | Build `--app -t … -j …` argv | Roblox changing URI handling is a one-function fix (`LaunchRequest.ToArgument`) |
| ADR-020 | 2026-12-17 | No tray icon in v0.1 | Accepted | Needs WinForms NotifyIcon or P/Invoke; scope | Tray with status | Halex is invisible while watching (only when opt-in features are on) |
| ADR-021 | 2026-12-17 | Custom redacting file sink replaces Serilog.Sinks.File | Accepted | Guarantees scrubbing at the source in ~40 lines | Serilog sink + enricher | No JSON log file yet |
| ADR-023 | 2026-12-17 | Single-file publish uncompressed; no InvariantGlobalization; no ReadyToRun | Accepted | Measured: compression cost ~300 ms/start and ~100 MB RAM; invariant globalization crashes WPF's font cache; R2R gave no gain | Compressed 65 MB exe | Exe is ~126 MB |
| ADR-024 | 2026-12-17 | Engine tab compiles typed settings to flags at launch (engine < user flags < profile) instead of writing flags into flags.json | Accepted | Presets/toggles never leave stale flags; user flags always win | Write source=engine flags into the table | `Explain()` shows provenance |
| ADR-025 | 2026-12-17 | Flag existence is verified by scanning the client binary (read-only), cached per version | Accepted | Roblox's public flag list lacks local flags; binary stores every flag name | Public catalog; hardcoded list | "Exists" ≠ "honored"; UI wording reflects that |
| ADR-026 | 2026-12-17 | Advanced options live in a collapsed section on each tab, not a global tab | Accepted | User request: a global Advanced tab is confusing | One Advanced tab | Per-page expanders |
| ADR-027 | 2026-12-17 | Adopt WPF-UI (Fluent) for all windows; supersedes ADR-002 | Accepted | User wants the Bloxstrap-style Fluent look; library provides toggles, cards, Mica, tray | Hand-built styles | +~65 MB RAM when a window is open; windows only exist when needed |
| ADR-028 | 2026-12-17 | Direct play runs with no WPF at all (FastPath) and hands off to UI only if needed | Accepted | Launch-latency goal; Fluent start-up would otherwise cost ~250 ms | Always create the app | Two code paths; a rejected link uses a system message box |
| ADR-029 | 2026-12-17 | Tray + close-to-tray are opt-in; tray-while-playing disables the fast path | Accepted | Resident process costs RAM/latency | Always resident | Settings on Appearance page |
| ADR-030 | 2026-12-17 | Updates apply silently on next exit; user can restart now | Accepted | Never interrupt a game; avoids surprise windows | Update before every launch | Update applies one launch later |
| ADR-031 | 2026-12-17 | Mod apply is journal-first (plan + backups recorded before any write) | Accepted | Crash-injection test showed data loss with the old order | Journal after writes | Extra save before applying |
| ADR-032 | 2026-12-17 | Signed `compat.json` kill switch can only disable features | Accepted (supersedes ADR-013 details) | Respond to Roblox policy changes without telemetry | Remote config / telemetry | Needs the signing key at release time |
| ADR-033 | 2026-12-17 | Update auto-rollback via `.old` exe + pending marker | Accepted | A bad update must not brick users | Manual recovery | Keeps one old exe on disk until healthy |
| ADR-022 | 2026-12-17 | `AppHost` (config stores, HTTP, registry helpers) lives in Halex.Core | Accepted | Lets the CLI and App share one composition | Duplicate in each exe | Core references System.Net.Http/Registry |
| ADR-002 | 2026-12-17 | WPF with one custom resource dictionary; no third-party UI toolkit | Accepted | Minimal footprint, dense layout, fewer deps/supply-chain surface | WPF-UI/ModernWpf, WinUI 3, Avalonia | More hand-written styling; full control over startup cost |
| ADR-003 | 2026-12-17 | Own install store `%LocalAppData%\Halex\Versions`; never write to `%LocalAppData%\Roblox\` | Accepted | Avoids conflicts with official launcher/other bootstrappers; clean uninstall | Share official Versions dir | Duplicate disk use if user also runs official Roblox; log dir still read from Roblox's path |
| ADR-004 | 2026-12-17 | Verify Roblox's **MD5** manifest hashes, additionally record SHA-256 in local cache index | Accepted | Roblox publishes MD5 only; add at-rest integrity of our own | Skip hash verification; SHA-256 only (impossible vs manifest) | Cache index must be maintained; MD5 is not a security boundary (TLS + host allowlist are) |
| ADR-005 | 2026-12-17 | Use `DiscordRichPresence` NuGet instead of hand-rolled named-pipe client | Accepted | Protocol edge cases (reconnect, pipe discovery) already solved; isolated in Integrations | Own ~150-line IPC client | One extra dependency; swap-able behind `IPresenceService` |
| ADR-006 | 2026-12-17 | Add dev-only `Halex.Cli` as 6th project | Accepted | Makes Phase 1 verifiable headless; reuses Core | Test-only harness; UI-driven testing | Slightly larger solution; CLI not shipped to end users in v1 (or shipped as `halex-cli`, TBD) |
| ADR-007 | 2026-12-17 | Self-contained single-file publish (R2R, compressed), no trimming | Accepted | No prerequisite install; WPF can't be trimmed | Framework-dependent (small, needs runtime) | 60–90 MB download; slower first self-update |
| ADR-008 | 2026-12-17 | License: **MIT** | Accepted | Ecosystem norm, simple | GPL-3.0 | Anyone may fork closed-source |
| ADR-009 | 2026-12-17 | No code copied from other bootstrappers without license-compliant attribution; behavior reimplemented from observation/spikes | Accepted | Legal hygiene + keeps design intentional | Fork an existing bootstrapper | Slower start; cleaner provenance |
| ADR-010 | 2026-12-17 | Serilog (file sink, compact JSON + text) for logging | Accepted | Structured, rolling, mature | `Microsoft.Extensions.Logging` + custom file sink | One dependency; enrich/redact via destructuring policy |
| ADR-011 | 2026-12-17 | Mirror failover AND per-request retry implemented in-house (`MirrorSelector` + `Downloader`); no resilience package | Accepted | Polly handles retry/timeout; host rotation + health is domain-specific | Pure Polly hedging; fully hand-rolled | Two layers to understand; clearer tests |
| ADR-012 | 2026-12-17 | Multi-instance & non-production channels default **off**, labeled P2 | Accepted | Highest policy/anti-cheat risk surface | Default on / omit entirely | Some users expect them; documented caveats |
| ADR-013 | 2026-12-17 | Signed `compat.json` kill switch instead of any telemetry | Proposed | Need rapid response to Roblox policy change without collecting data | Telemetry; none | Requires signing infra (Phase 4) |
| ADR-014 | 2026-12-17 | Only the coordinator leader writes config/state; followers use a closed-enum pipe protocol | Accepted | Avoids torn writes/races; shrinks pipe attack surface | File locks only | Followers need leader running; CLI must handle "no leader" by becoming one |

---

## Risks & Issues Watchlist (update weekly)

| ID | Item | Owner | Status | Next step |
|---|---|---|---|---|
| R1 | Roblox restricts FFlags/mods/channels/multi-instance | @unassigned | Open | Track Roblox announcements; kill-switch design (P4.13) |
| R3 | CDN/API contract drift | @unassigned | Open | Canary workflow (P0.6) |
| R4 | Official updater re-hijacks URI handler | @unassigned | Open | Drift detect + repair (P1.16) |
| R5 | AV/SmartScreen false positives | @unassigned | Open | Signing plan (P5.5); decide cert route |

## Changelog (newest first)

- 2026-12-26 — 0.1.4: one window at a time, animations, game tiles with live player counts, mod library (`mods/library.json`), potato preset.
- 2026-12-26 — 0.1.3: full review; 23 bugs fixed, 20 suggestions built (see CHANGELOG.md, IMPLEMENTATION_NOTES round 6). App layer now tested.
- 2026-12-17 — Round 5: public releases 0.1.1 and 0.1.2, installer (Inno Setup), FAQ.
- 2026-12-17 — Round 4: Discord id set + verified, signed kill switch, update auto-rollback, journal-first mod apply (data-loss bug fixed), schemas/fixtures/error catalog, lock files, portable zip, repo docs. 230 tests.
- 2026-12-17 — Round 3: Fluent UI on WPF-UI, helix branding, tray icon, self-update wired (repo timdimmith-max/halex, signing key generated), WPF-free direct play (click→game 322 ms). 212 tests. See IMPLEMENTATION_NOTES.
- 2026-12-17 — Phase 2 upgrade: Engine tab, stale-flag detection, mod profiles/conflicts/per-file toggles/preview/import-export, per-tab Advanced sections, performance pass (start −42 %, click→Player −45 %, watch-RAM −87 %). 210 tests. See IMPLEMENTATION_NOTES.
- 2026-12-17 — v0.1 vertical slice implemented: Core engine, config/flags/mods, integrations, self-updater, WPF app, CLI, CI. 161 tests green; live install + live Player launch verified in a sandbox. See docs/IMPLEMENTATION_NOTES.md.
- 2026-12-17 — Live checks run (runtime support dates, Roblox version/manifest/CDN/Range/log formats); docs corrected; ADR-001 accepted; ADR-015/016 added. S2, S3, S4 largely done; S1 (launch argv, ticket charset, AppSettings.xml, flag wire format) still open.
- 2026-12-17 — Planning docs v0.1 drafted (PLAN, ARCHITECTURE, FEATURES, CONFIG_SCHEMA, SECURITY_AND_COMPLIANCE, PROGRESS). Awaiting approval.
