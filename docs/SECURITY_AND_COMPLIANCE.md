# Halex — Security & Compliance

> Binding for every contributor. Any PR that conflicts with §2 is rejected without further review.

## 1. Scope, assets, actors

**Assets to protect:** user's Roblox account (cookies/tickets), user's machine integrity, integrity of the Roblox install Halex manages, Halex release integrity, user privacy (identity, IPs, play history).

**Trust boundaries:**
| Boundary | Untrusted input |
|---|---|
| Browser/OS → Halex | `roblox-player:` / `roblox:` URI argv (**any web page can trigger it**) |
| Named pipe | Messages from other local processes |
| Network | Version JSON, manifest, package zips, GitHub release assets, public web APIs, GeoIP |
| Disk | Mod packs, imported flag JSON, config files (user-editable), downloaded zips, Roblox logs |
| Roblox process | Treated as untrusted/opaque; **no interaction beyond spawning it and waiting for exit** |

**Adversaries:** malicious web page/link; local low-privilege malware abusing the pipe or config files; network attacker/ MITM; compromised or malicious mod pack/zip; poisoned release/dependency; a curious user who pastes a hostile FFlag blob.

## 2. Hard prohibitions (anti-cheat & account safety)

Halex is a **bootstrapper**, not a client modification. The following are forbidden forever (not "later", not "behind a flag").

| # | Rule | Enforcement |
|---|---|---|
| P-1 | No reading or writing the memory of **any** other process (esp. `RobloxPlayerBeta.exe`). No `ReadProcessMemory`, `WriteProcessMemory`, `VirtualAllocEx`, `VirtualProtectEx`, `NtReadVirtualMemory`/`NtWriteVirtualMemory`, `MiniDumpWriteDump` on foreign processes, debugger APIs (`DebugActiveProcess`, `WaitForDebugEvent`). | `BannedSymbols.txt` (Microsoft.CodeAnalysis.BannedApiAnalyzers) + CI step grepping for these names in any `DllImport`/CsWin32 config; PR template checkbox |
| P-2 | No code injection: no `CreateRemoteThread`, `QueueUserAPC`, `SetWindowsHookEx` (global/foreign), `SetThreadContext`, manual mapping, DLL proxying/side-loading into the Roblox dir, `AppInit_DLLs`/IFEO/shim registry tricks. | same as P-1; also `ModEngine` extension denylist |
| P-3 | No modification of Roblox executables/DLLs/drivers (`RobloxPlayerBeta.exe`, `*.dll`, `*.sys`, `RobloxPlayerLauncher.exe`); no re-signing, patching, or hash-spoofing. The only files Halex writes inside a version dir: extracted official package content, `AppSettings.xml`, `ClientSettings\ClientAppSettings.json`, and allowlisted **content** mod files. | `ModEngine` policy; integrity test comparing post-launch tree vs manifest except allowed paths |
| P-4 | **No interaction with Hyperion/Byfron** (anti-cheat): no detection, no evasion, no workarounds, no code that behaves differently when it is present. | Code review; no references to its module names in source |
| P-5 | **Never touch credentials:** no reading/writing/storing/logging/transmitting `.ROBLOSECURITY`, other Roblox cookies, browser profile/cookie DBs, DPAPI blobs of other apps, Windows Credential Manager entries not owned by Halex, Roblox `LocalStorage`, or `RobloxCookies.dat`. No Roblox authenticated API calls (only unauthenticated public endpoints). No login UI. | Banned-string CI grep (`ROBLOSECURITY`, `RobloxCookies`, `Login Data`, `Cookies` sqlite names) outside this doc & tests; network allowlist (§7) |
| P-6 | The **launch ticket** (`gameinfo`/`-t`) is a bearer credential: used once, held in memory only, passed only to `RobloxPlayerBeta.exe` argv, **never** logged, persisted, forwarded over the pipe in plain logs, shown in UI, or included in diagnostics. | `Redactor`, `LaunchRequest.ToString()` redacts, log destructuring policy, tests asserting no ticket substring in log sinks |
| P-7 | No process killing/handle closing in other processes (multi-instance relies solely on owning the named mutex from Halex's own process). | Banned APIs: `NtDuplicateObject`/`DuplicateHandle` on foreign processes, `NtClose` on remote handles |
| P-8 | No script execution features, no "executor"-adjacent functionality, no Lua/Luau engine, no packet capture/modification. | Scope review |
| P-9 | No telemetry/analytics, no remote behavior change except the explicit, user-visible, signed `compat.json` kill switch (§9). | §7 network allowlist test |
| P-10 | Only **process-level observation** allowed: `Process.Start`, `WaitForExitAsync`, exit code, `QueryFullProcessImageName` with `PROCESS_QUERY_LIMITED_INFORMATION`. | Analyzer allowlist of `OpenProcess` access masks |

**Disclosure text (README + first-run + About):** *"Halex is an unofficial third-party launcher. It is not affiliated with or endorsed by Roblox Corporation. It does not modify the Roblox client's code or memory, does not inject code, and does not access your account credentials. Settings such as FastFlags, asset replacement and multi-instance may be restricted by Roblox at any time and may carry account risk; use at your own discretion."* Do not claim "anti-cheat safe", "whitelisted" or "approved".

**Roblox policy awareness:** Halex's FastFlag writing uses the client's own `ClientSettings` mechanism; content overlay changes data files only; multi-instance owns a mutex. Roblox could classify any of these as unsupported. Mitigations: conservative defaults (multi-instance off, non-production channels off, risky presets labeled), `compat.json` kill switch, quick patch releases, community-report intake (SECURITY.md).

## 3. Threat model (STRIDE-ish summary)

| ID | Threat | Vector | Impact | Controls |
|---|---|---|---|---|
| T1 | Command-line injection / argument smuggling into `RobloxPlayerBeta.exe` | crafted URI | RCE-adjacent / arbitrary flags | §5 strict URI grammar, `ArgumentList`, no shell |
| T2 | Zip-slip / path traversal / symlink escape | malicious package or mod zip | arbitrary file write | §4 |
| T3 | Zip bomb / resource exhaustion | package/mod zip | DoS, disk fill | §4 caps |
| T4 | MITM / downgrade | network | malicious binaries | TLS only, host allowlist, hash verify, no cert bypass |
| T5 | Compromised CDN mirror | CDN | malicious package | MD5 manifest (from a different request path) + TLS + extraction hardening; limits blast radius but cannot fully eliminate (Roblox's own trust model) |
| T6 | Malicious self-update | GitHub account/CI compromise, redirect | full compromise | SHA-256 + **signature** over checksums (embedded key), Authenticode, host allowlist, anti-downgrade, protected tags, 2FA |
| T7 | Local malware abusing pipe | other process | launch arbitrary URIs / flip settings | pipe ACL (current user only), message schema validation, URI re-validation, no "set config" over pipe except typed whitelisted commands |
| T8 | Config tamper (hand/other app) | `settings.json` edits | e.g. add evil mirror, path escape | schema validation: mirrors must be `*.rbxcdn.com`; `packageMapOverride` paths validated; no executable paths accepted anywhere in config |
| T9 | Hostile FFlag import | pasted JSON | client misbehavior | `FlagValidator`, denylist policy, size caps, never executed |
| T10 | Credential leakage via logs/diagnostics | ticket/cookie/IP in logs | account takeover/privacy | §6 redaction at source + export |
| T11 | Privilege escalation | writing HKLM/Program Files | — | Never requires or requests admin; manifest `asInvoker`; HKCU/`%LocalAppData%` only |
| T12 | DLL search-order hijack of Halex | planted DLLs next to exe | code exec as user | install in per-user dir with user-only ACL inherited; call `SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32|…)` at startup; self-contained publish |
| T13 | Supply chain (NuGet, build, GH Actions) | dependency/action compromise | trojaned release | lock files + hash checking, Dependabot, pinned action SHAs, minimal deps, SBOM, build in clean runner, signed artifacts |
| T14 | Privacy leak via integrations | Discord/GeoIP/web APIs | exposes game/server/IP | off by default (except public game info), explicit disclosure of destination + payload, §7 |
| T15 | Registry hijack by other software | rewriting handler | users launch elsewhere / confusion | drift detection; Halex doesn't claim exclusivity; repair is user-visible |

## 4. Package & mod extraction hardening (`SafeExtractor`)

Applied to Roblox packages **and** user mod zips (stricter policies for mods, §F-03).

1. Use `ZipArchive` read-only over a `FileStream`; never `ExtractToDirectory` (no per-entry control).
2. **Directory entries first (verified quirk: live Roblox zips contain rooted directory entries like `/` and `/CrossExpVoicePatchConfig/`):** for entries ending in `/`, skip the bare root `/`; for others strip exactly one leading separator then apply the checks below. **File entries with a leading separator are rejected.** For each entry: reject if `FullName` is empty, rooted (`/`, `\`, `C:`) [file entries], UNC (`\\`), contains `..` segments after normalizing both separators, contains `:` (NTFS alternate data streams, drive letters), contains NUL/control chars, any segment is a Windows reserved device name (`CON PRN AUX NUL COM1–9 LPT1–9`, with or without extension), or ends with space/dot.
3. Compute `dest = Path.GetFullPath(Path.Combine(targetRoot, mappedSubdir, entry))`; require `dest.StartsWith(rootWithTrailingSeparator, OrdinalIgnoreCase)` where `rootWithTrailingSeparator = GetFullPath(targetRoot) + '\'` (the trailing separator prevents the `C:\root` vs `C:\root-evil` prefix bug). Re-check after resolving any existing directories: refuse if any existing path component is a **reparse point** (junction/symlink).
4. Never create symlinks/junctions/hardlinks; skip (and fail install on) entries with symlink external attributes.
5. Directories: create through a helper that validates each segment the same way.
6. Duplicate destination within one archive (case-insensitive) ⇒ error (prevents last-writer-wins tricks).
7. Resource caps (defaults; Roblox packages use higher, mods lower): max entries 50 000 (mods 10 000); max single file 2 GB (mods 256 MB); max total uncompressed = declared manifest size × 1.05 + 1 MB (packages) / 1 GB (mods); **compression ratio per entry ≤ 200:1** unless file < 1 MB; verify actual written bytes against header sizes, stop on overshoot (headers can lie).
8. Write via `FileMode.CreateNew` (fail if exists) with `FileShare.None`; set no special attributes; ignore stored timestamps/ACLs/permissions.
9. Extraction target is always a fresh `.staging-<uuid>` dir created by Halex with default inherited ACL; final move is rename only.
10. Tests: adversarial corpus (zip-slip variants: `../`, `..\`, `/abs`, `C:\`, `\\?\`, `a/../../b`, ADS `x:y`, trailing dots, `CON.txt`, long paths > MAX_PATH, case collisions, symlink entry, bomb 1 KB→1 GB, overlapping-entries/“zip quine”, truncated central directory, 64-bit sizes lying) — each must throw `ExtractionException` and leave **zero** files outside staging (asserted by snapshotting the temp tree).

## 5. Launch argument safety (command-line injection)

### 5.1 Grammar (strict allowlist)
`roblox-player:` URI = `roblox-player:1+key:value+key:value…`. Parse as follows:
1. Raw argv length ≤ 8192; reject NUL/control chars (< 0x20, 0x7F); exactly **one** argv element after exe (reject extra argv — browsers pass exactly one).
2. Scheme must be exactly `roblox-player:` or `roblox:` (case-insensitive).
3. Split on `+` (the literal `+` separators); each token split on the **first** `:`; keys matched case-insensitively against an **allowlist**: `launchmode`, `gameinfo`, `launchtime`, `placelauncherurl`, `browsertrackerid`, `robloxLocale`, `gameLocale`, `channel`, `LaunchExp`, plus the leading version token `1`. **Unknown key ⇒ reject** when `launch.strictUri=true` (default), else drop-and-log.
4. Percent-decode **exactly once** per value (never decode again after validation → prevents double-decoding bypass).
5. Per-field validators:
   - `launchmode`: `play` (others rejected until spec'd by spike S1).
   - `gameinfo` (ticket): `^[A-Za-z0-9._~+/=-]{1,2048}$` (validated by spike S1 against real tickets); treated as secret.
   - `launchtime`: `^\d{10,16}$`.
   - `browsertrackerid`: `^\d{1,20}$`.
   - `robloxLocale`/`gameLocale`: `^[a-z]{2,3}(_[a-z]{2,3})?$`.
   - `channel`: empty or `^[A-Za-z0-9._-]{1,64}$`.
   - `placelauncherurl`: parse with `Uri`; require `https`; host == `roblox.com` or ends with `.roblox.com` (**ends with `.roblox.com` after IDN normalization — not `Contains`/`EndsWith("roblox.com")`, which accepts `evilroblox.com`**); no userinfo, port ∈ {default,443}; path must match `^/game/(PlaceLauncher\.ashx|…allowlist from S1)`; query keys allowlisted (`request`, `placeId`, `isPlayTogetherGame`, `joinAttemptId`, `joinAttemptOrigin`, `gameId`, `accessCode`, `linkCode`, `browserTrackerId`, … from S1); `placeId` numeric.
6. `roblox://` deep links: scheme `roblox`, host ∈ allowlist (`experiences`, `navigation`…), path/query allowlisted; passed as one argv element **only after** re-serialization from parsed components (not the raw string).

### 5.2 Process creation
- `ProcessStartInfo { FileName = <absolute path resolved from VersionStore, verified inside Versions\ and equals …\RobloxPlayerBeta.exe>, UseShellExecute = false, WorkingDirectory = versionDir }`.
- Args via **`ArgumentList.Add(...)` one element per token** — never string concatenation, never `Arguments = $"…"`, never `cmd /c`, `start`, PowerShell, or `ShellExecute` verbs. Windows quoting is then handled by the runtime.
- Argument tokens (`--app`, `-t`, `-j`, …) are constants in code; user-derived data only appears as the *value* element following a constant flag, and any value starting with `-` is rejected (prevents option smuggling).
- No environment variable expansion of any value; scrub inherited env of nothing special, but never add user-derived env vars.
- Executable path never derived from config or URI. `launch.*` settings cannot inject extra args (there is intentionally **no** "extra arguments" setting).
- Fuzz/regression corpus (≥ 100 payloads): embedded quotes, `"` + `&`, `|`, `^`, `%VAR%`, `$(…)`, newline/CR, NUL, `--args`, `-j http://evil`, `roblox.com.evil.com`, `https://roblox.com@evil.com/`, `https://evil.com/?x=.roblox.com`, IDN homographs, double-encoded `%252e%252e`, overlong UTF-8, 100 KB value, duplicate keys (reject or first-wins — defined: **reject**). Property test: for any input, either rejected or argv ⊂ {constant tokens} ∪ {validated values}.

### 5.3 Pipe messages
Same validators run again in the leader. Pipe commands are a closed enum (`Launch`, `ShowUi`, `RepairHandlers`); no command carries a path or free-form args.

## 6. Logging, redaction & diagnostics scrubbing

**At source (`Redactor`, applied by a Serilog destructuring/enricher + `LaunchRequest.ToString`)**

| Data | Rule |
|---|---|
| `.ROBLOSECURITY` / any token matching `_\|WARNING:-DO-NOT-SHARE-THIS[^\s"';]*` | replace with `‹cookie›`; presence also logs a Warning `HLX-SEC-001` (should never occur) |
| Launch ticket (`gameinfo`, `-t <v>`) | never logged; `‹ticket›` if in a captured string |
| `placelauncherurl` | log host + path only; query ⇒ `?‹redacted›` (contains `accessCode`/`linkCode`/`request` tickets) |
| `browsertrackerid` | `‹tracker›` |
| `Authorization`, `Cookie`, `Set-Cookie` headers; GitHub tokens (`gh[pousr]_[A-Za-z0-9]{20,}`, `github_pat_…`) | removed |
| Windows username / profile path | `C:\Users\<name>` ⇒ `%USERPROFILE%`; any `AppData\Local` path ⇒ `%LocalAppData%`; computer name ⇒ `‹host›` |
| IPv4/IPv6 addresses | `‹ip›` except private-range (10/8, 172.16/12, 192.168/16, 127/8, ::1) and Halex's own mirror IPs are not special-cased (hostnames preferred over IPs in logs) |
| Roblox user names/IDs, chat | not logged by design (log watcher drops unmatched lines; matched events log only placeId/hashes) |
| Hashes of job IDs | truncated SHA-256 only |

**At export (`DiagnosticsExporter`, second layer):** re-run `Redactor` over every text file (including any user-opted Roblox Player log tail), then a **canary scan**: fail the export (and show which file/line class) if any pattern in the "should-never-appear" set still matches (cookie prefix, 64-hex+ blobs near the word `ticket`, `\Users\<realname>`, public IPv4 literals not in the allowlist). Export never includes: registry backup command strings (path-scrubbed only), environment variables, process lists, clipboard, browser data, Roblox cookies file. Preview UI shows file list + redaction counts; user must click **Save**; no upload feature exists.

**Retention:** logs ≤ `retainDays`; crash files ≤ 20; `sessions.jsonl` clearable; "Delete all Halex data" button = `--purge`.

**Tests:** golden-input redaction tests (cookie/ticket/URL/paths/IP), property test that `Redactor(Redactor(x)) == Redactor(x)`, and an integration test that runs a full launch with sentinel secrets and greps every file under `Logs\` and an exported zip for the sentinels.

## 7. Network allowlist & privacy table

All outbound destinations are listed here and in code (`NetworkPolicy`). A test fails if any HTTP request is issued to a host not on the list, and a second test runs the app with all optional toggles off and asserts only the **default** rows occur.

| Destination | Purpose | Default | Data sent |
|---|---|---|---|
| `clientsettingscdn.roblox.com` | latest version lookup | on | none (GET; generic UA) |
| `setup.rbxcdn.com`, `setup-aws.rbxcdn.com`, `setup-ak.rbxcdn.com` | manifest + packages | on | none |
| `api.github.com`, `github.com`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com` | self-update check + download | on (`updates.enabled`) | none; generic UA `Halex/<version>` |
| `apis.roblox.com`, `games.roblox.com`, `thumbnails.roblox.com` | public game name/icon | on (`gameInfoLookup`) | placeId/universeId (public) |
| Discord local IPC `\\.\pipe\discord-ipc-N` | Rich Presence | **off** | game name, timestamps, optional join link/region |
| GeoIP provider (single allowlisted id) | server region | **off** | game **server** IP only |

HTTP client rules: HTTPS only (reject `http://` and downgrading redirects), system proxy honored, **default certificate validation** (no `ServerCertificateCustomValidationCallback` overrides — banned symbol), TLS 1.2+ via OS defaults, `AllowAutoRedirect` limited to ≤ 5 hops and re-checked against the host allowlist per hop, response size caps (JSON ≤ 1 MB, manifest ≤ 256 KB, packages per manifest), no cookies (`UseCookies=false`), no credentials, no `Referer`, generic `User-Agent`.

## 8. Integrity & authenticity verification

| Artifact | Check | On failure |
|---|---|---|
| Version JSON | schema + `version-[0-9a-f]{16}` regex | fallback source |
| Manifest | strict parse + size caps | abort install |
| Package | size == `packedSize`, **MD5** == manifest (Roblox's published digest), SHA-256 recorded locally and re-verified on cache reuse | retry other host once, then abort |
| Extracted tree | `.halex-complete` marker with manifest SHA-256; optional `Verify` action re-hashes tree vs. extraction record | reinstall |
| Self-update asset | SHA-256 from `SHA256SUMS` **and** detached signature over `SHA256SUMS` (**ECDSA P-256**, IEEE-P1363 signature; BCL has no Ed25519; public key embedded in the exe via `Release.PublicKeyB64`; `halex-cli keygen|sign`) **and** (when available) Authenticode publisher match | refuse, log `HLX-UPD-0xx`, keep running current build |
| Bundled data (`presets`, `flag_policy`, `log_patterns`) | embedded resources; remote refreshes (P2) must be signed the same way | ignore remote copy |

Anti-downgrade: self-updater only moves forward. Key rotation plan: ship next public key inside every release signed by the current key (documented in release runbook).

## 9. Kill switch (`compat.json`) — P1

Signed JSON asset attached to the latest GitHub release (same signature chain as §8): `{schemaVersion, disable:["multiInstance","channels","modsOverlay"…], message, minHalexVersion}`. Fetched with the update check; if signature invalid/absent ⇒ ignored. Effect: disables the named features and shows `message` (e.g. "Roblox has restricted X; disabled for your safety"). Purpose: respond quickly if Roblox policy/anti-cheat behavior changes, without telemetry. User can see it in About; cannot be used to *enable* anything or change config silently.

## 10. Secure development checklist (per PR / per release)

**Per PR**
- [ ] No banned APIs (analyzer green); no new P/Invoke without review note.
- [ ] No new network host; no new persisted personal data.
- [ ] New parser/extractor code has fuzz/adversarial tests.
- [ ] Logs reviewed: nothing in §6 table leaks.
- [ ] Config additions validated + documented in CONFIG_SCHEMA.

**Per release**
- [ ] Dependency diff reviewed; lock file committed; Dependabot alerts at 0 high/critical.
- [ ] Release built by CI from a tagged commit; artifacts signed; `SHA256SUMS` + `.sig` published.
- [ ] Authenticode verified; Defender scan clean; VirusTotal link recorded (informational).
- [ ] Clean-VM uninstall test; registry diff clean.
- [ ] Canary tests green; fuzz run ≥ 30 min on URI/manifest/zip with no crash.
- [ ] `SECURITY.md` contact + coordinated-disclosure policy (90 days) up to date.

## 11. Licensing & legal hygiene

- Choose license (ADR-008; MIT recommended). Third-party notices file generated from NuGet licenses (`THIRD_PARTY_NOTICES.md`).
- Do not copy source from Bloxstrap/Fishstrap/Voidstrap/etc. except with license-compliant attribution; behavior observed from running software is fair to reimplement. Record provenance in ADR-009.
- No Roblox trademarks/logos/assets in the repo or UI; descriptive use of the word "Roblox" only. Not affiliated disclaimer in README, About, installer, and release notes.
- Respect Roblox Terms of Use and Community Standards; document that the user is responsible for complying with them.
- Privacy statement (`PRIVACY.md`): "No telemetry. Network destinations: see table. Data stored locally: see CONFIG_SCHEMA."
