# Halex — Config & State Contracts

All files live under `%LocalAppData%\Halex\Config\` unless stated. All are UTF-8 (no BOM), LF, 2-space indent, written atomically (temp file in same dir → `File.Replace`). Formal `*.schema.json` (JSON Schema 2020-12) are **generated from the C# models** in `Halex.Config` into `/schemas` and drift-checked in CI; this doc is the human contract.

Conventions
- `schemaVersion`: integer, per file, starts at **1**.
- Timestamps: ISO-8601 UTC `2026-12-17T14:03:22Z`.
- Paths stored in config use `%LocalAppData%`-relative or `%USERPROFILE%`-relative **tokens** where possible (portable across user renames); runtime expands them.
- Unknown properties are **preserved** on round-trip (`[JsonExtensionData]`) so a downgrade/older build doesn't destroy newer fields.
- Writer: only the coordinator leader process writes (ARCHITECTURE §10).
- Ownership: `settings`, `flags`, `profiles` = **user-owned** (hand-editable). `state`, `mods_manifest.applied`, `sessions` = **machine-owned** (do not hand-edit; edits may be overwritten).

---

## 1. `settings.json` (user-owned)

```json
{
  "schemaVersion": 1,
  "general": {
    "language": "en-US",
    "theme": "system",
    "startMinimizedToTray": false,
    "closeToTray": true
  },
  "launch": {
    "showDialog": "whenWorking",
    "dialogDelayMs": 250,
    "channel": "LIVE",
    "channelFallbackToProduction": true,
    "pinnedVersion": null,
    "robloxLocale": "auto",
    "launchAnywayOnFlagError": true,
    "strictUri": true
  },
  "download": {
    "maxParallel": 4,
    "mirrors": ["setup.rbxcdn.com", "setup-aws.rbxcdn.com", "setup-ak.rbxcdn.com"],
    "bandwidthLimitKBps": 0,
    "packageMapOverride": {}
  },
  "versions": {
    "keep": 1,
    "pruneAfterLaunch": true
  },
  "flags": {
    "enabled": true,
    "applyOnEveryLaunch": true,
    "profilesEnabled": true
  },
  "mods": {
    "enabled": true
  },
  "integrations": {
    "gameInfoLookup": { "enabled": true },
    "discordRpc": {
      "enabled": false,
      "showGameName": true,
      "showJoinButton": false,
      "showServerRegion": false,
      "hidePrivateServers": true
    },
    "serverRegionLookup": { "enabled": false, "provider": "default" },
    "sessionHistory": { "enabled": false, "maxEntries": 500 },
    "multiInstance": { "enabled": false, "acknowledgedAt": null }
  },
  "registry": {
    "handleRobloxPlayer": true,
    "handleRoblox": true,
    "autoRepair": true
  },
  "updates": {
    "enabled": true,
    "channel": "stable",
    "checkIntervalHours": 6,
    "skipVersion": null
  },
  "diagnostics": {
    "logLevel": "Information",
    "retainDays": 14,
    "maxTotalMB": 50,
    "includeRobloxLogInExport": false
  }
}
```

| Key | Type | Default | Constraints / notes |
|---|---|---|---|
| `general.language` | string | `"en-US"` | BCP-47; must exist in shipped resources else fallback `en-US` |
| `general.theme` | enum | `"system"` | `system \| light \| dark` |
| `launch.showDialog` | enum | `"whenWorking"` | `always \| whenWorking \| never` |
| `launch.dialogDelayMs` | int | 250 | 0–5000 |
| `launch.channel` | string | `"LIVE"` | regex `^[A-Za-z0-9._-]{1,64}$`; `LIVE` = default channel (verified: `production` → 401). `LIVE` uses the no-channel endpoint and no CDN path prefix |
| `launch.channelFallbackToProduction` | bool | true | |
| `launch.pinnedVersion` | string\|null | null | `version-[0-9a-f]{16}`; P2; warn: Roblox may refuse outdated clients |
| `launch.robloxLocale` | string | `"auto"` | `auto` ⇒ from URI; else `^[a-z]{2}_[a-z]{2}$` |
| `launch.launchAnywayOnFlagError` | bool | true | |
| `launch.strictUri` | bool | true | unknown link fields are left out (true) or passed on if harmless (false). Dangerous links are refused either way |
| `download.maxParallel` | int | 4 | 1–8 |
| `download.mirrors` | string[] | 3 defaults | each must match `^[a-z0-9-]+\.rbxcdn\.com$`; unique; ≥ 1 |
| `download.bandwidthLimitKBps` | int | 0 | 0 = unlimited |
| `download.packageMapOverride` | map<string,string> | `{}` | `zipName → relative subdir`; values validated as safe relative paths (no `..`, no rooted) |
| `versions.keep` | int | 1 | previous versions kept besides current; 0–5 |
| `flags.enabled` | bool | true | false ⇒ behaves like permanent `--safe` for flags |
| `mods.enabled` | bool | true | |
| `integrations.*.enabled` | bool | per example | **Each network-touching integration defaults to off except `gameInfoLookup`** (public Roblox APIs only) — see SECURITY §7 |
| `integrations.serverRegionLookup.provider` | string | `"default"` | allowlisted provider ids only |
| `registry.autoRepair` | bool | true | take the links back at start; stops after 3 times in 7 days (`state.registry.contestedBy`) |
| `updates.channel` | enum | `"stable"` | `stable \| prerelease` |
| `diagnostics.logLevel` | enum | `"Information"` | Serilog level names |

---

## 2. `flags.json` (user-owned)

```json
{
  "schemaVersion": 1,
  "appliedPresets": ["unlock-fps"],
  "flags": {
    "DFIntTaskSchedulerTargetFps": {
      "value": 240,
      "enabled": true,
      "source": "preset:unlock-fps",
      "note": ""
    },
    "FFlagDebugGraphicsPreferD3D11": {
      "value": true,
      "enabled": true,
      "source": "user",
      "note": "vulkan crashes on my laptop"
    },
    "FStringSomeExampleFlag": {
      "value": "abc",
      "enabled": false,
      "source": "import",
      "note": ""
    }
  }
}
```

| Field | Type | Notes |
|---|---|---|
| `appliedPresets` | string[] | preset ids currently applied; used to un-apply cleanly |
| `flags.<Name>` | object | key = exact flag name (case-sensitive), must satisfy `FlagValidator` name regex |
| `.value` | bool \| int \| string | **Type must match prefix** (`FFlag/DFFlag/SFFlag`→bool; `FInt/DFInt/FLog/DFLog`→int; `FString/DFString`→string). int range: signed 64-bit. |
| `.enabled` | bool | disabled flags are stored but not written to `ClientAppSettings.json` |
| `.source` | string | `user \| import \| preset:<id>` |
| `.note` | string ≤ 200 | |

**Written output** (`<version>\ClientSettings\ClientAppSettings.json`, generated, never hand-edited): only `enabled` flags after profile resolution; sorted by name (ordinal); values serialized as the client expects (**[VERIFY: S1]**; current assumption — booleans `"True"`/`"False"`, numbers and strings as JSON strings):

```json
{
  "DFIntTaskSchedulerTargetFps": "240",
  "FFlagDebugGraphicsPreferD3D11": "True"
}
```
Serialization of typed→client form lives in one function (`FlagWireFormat`) with golden tests so a format change is a one-line fix.

**Bundled (read-only) data files** (shipped as embedded resources, versioned independently, not user config): `presets.json` (`{schemaVersion, presets:[{id,name,description,risk,flags:{Name:value},conflictsWith:[]}]}`), `flag_policy.json` (`{schemaVersion, denied:[regex|name], conflictGroups:[[names]]}`), `flags_catalog.json` (`{schemaVersion, generatedAt, flags:{Name:{type,min?,max?,deprecated?,allowlisted?}}}`; user-refreshable copy in `Cache\`).

---

## 3. `profiles/*.json` (user-owned) — one file per profile

File name = `<id>.json`, id `^[a-z0-9][a-z0-9-]{0,47}$`.

```json
{
  "schemaVersion": 1,
  "id": "my-shooter",
  "name": "My Shooter (high FPS)",
  "enabled": true,
  "priority": 100,
  "match": {
    "placeIds": [1234567890],
    "universeIds": []
  },
  "overrides": {
    "DFIntTaskSchedulerTargetFps": { "value": 360, "enabled": true },
    "FFlagSomeFlag": { "value": false, "enabled": true }
  },
  "removals": ["FFlagDebugGraphicsPreferD3D11"],
  "modPackOverrides": { "enable": [], "disable": [] }
}
```

| Field | Notes |
|---|---|
| `match.placeIds` | int64[]; matched offline against `placeId` parsed from the validated launch URL |
| `match.universeIds` | int64[]; matched only if universe already cached (no blocking network call at launch) |
| `priority` | int; if several profiles match, **highest priority wins; ties ⇒ lexicographically smallest id**; exactly one profile applies (no stacking — keeps behavior explainable) |
| `overrides` | same value rules as `flags.json`; replaces base entry |
| `removals` | base flags to omit for this game |
| `modPackOverrides` | **P2**; ignored in v1.0 builds (preserved) |

Resolution (pure function, unit-tested): `resolved = base(enabled) ⊕ profile.overrides − profile.removals`.

---

## 4. `state.json` (machine-owned)

```json
{
  "schemaVersion": 1,
  "halexVersion": "0.1.0",
  "currentVersion": "version-0123456789abcdef",
  "installedVersions": [
    {
      "guid": "version-0123456789abcdef",
      "channel": "LIVE",
      "installedAt": "2026-12-17T14:03:22Z",
      "manifestSha256": "9f2c…64hex…",
      "sizeBytes": 812345678,
      "lastLaunchedAt": "2026-12-17T14:04:01Z"
    }
  ],
  "lastKnownLatest": {
    "LIVE": { "guid": "version-0123456789abcdef", "checkedAt": "2026-12-17T14:03:20Z" }
  },
  "mirrorHealth": {
    "setup.rbxcdn.com": { "consecutiveFailures": 0, "cooldownUntil": null, "ewmaKBps": 18400, "lastSuccessAt": "2026-12-17T14:03:30Z" }
  },
  "registry": {
    "registeredAt": "2026-12-17T14:00:00Z",
    "exePath": "C:\\Users\\<u>\\AppData\\Local\\Halex\\App\\Halex.exe",
    "backup": {
      "roblox-player": { "existed": true, "default": "URL: Roblox Protocol", "urlProtocolPresent": true, "command": "\"C:\\Users\\<u>\\AppData\\Local\\Roblox\\Versions\\version-…\\RobloxPlayerLauncher.exe\" %1", "icon": "…,0" },
      "roblox":        { "existed": false }
    }
  },
  "selfUpdate": { "lastCheckAt": null, "etag": null, "lastGood": "0.1.0", "pendingRollback": false },
  "health": { "consecutiveEarlyExits": 0, "lastEarlyExitAt": null },
  "firstRunCompletedAt": "2026-12-17T14:00:30Z"
}
```
Rules: `registry.backup.*` is written **once** (never overwritten while a backup exists); loss/corruption of `state.json` is recoverable — Halex rebuilds `installedVersions` by scanning `Versions\*\.halex-complete`, `currentVersion` by newest; registry backup loss only affects "restore previous handler" (falls back to delete).

---

## 5. `mods_manifest.json` (user list + machine journal)

```json
{
  "schemaVersion": 1,
  "packs": [
    {
      "id": "clean-cursors",
      "name": "Clean Cursors",
      "enabled": true,
      "priority": 10,
      "addedAt": "2026-12-10T09:00:00Z",
      "contentHash": "sha256:ab12…"
    }
  ],
  "applied": {
    "version": "version-0123456789abcdef",
    "appliedAt": "2026-12-17T14:03:50Z",
    "state": "committed",
    "files": [
      {
        "rel": "content\\textures\\Cursors\\KeyboardMouse\\ArrowCursor.png",
        "pack": "clean-cursors",
        "modSha256": "ab12…",
        "origSha256": "cd34…",
        "backup": "Cache\\ModBackup\\version-0123456789abcdef\\content\\textures\\Cursors\\KeyboardMouse\\ArrowCursor.png",
        "status": "applied"
      },
      {
        "rel": "content\\sounds\\extra_click.ogg",
        "pack": "clean-cursors",
        "modSha256": "ef56…",
        "origSha256": null,
        "backup": null,
        "status": "applied"
      }
    ]
  }
}
```

| Field | Notes |
|---|---|
| `packs[].id` | = folder name under `Mods\`; regex `^[a-z0-9][a-z0-9-]{0,47}$` |
| `packs[].priority` | int, lower applied first, higher wins |
| `packs[].contentHash` | SHA-256 over sorted `(rel, fileSha256)` pairs; change ⇒ re-apply |
| `applied.state` | `pending \| committed` — **write-ahead**: set `pending` + planned file list before any disk change; set `committed` after. On start, `pending` ⇒ replay/repair. |
| `files[].origSha256` | `null` ⇒ file was *added* by the mod (revert = delete) |
| `files[].status` | `pending \| applied \| skipped:<reason> \| reverting` |
| `files[].rel` | normalized, relative, backslash separators, validated (no `..`, no rooted, allowed roots/extensions) |

A hash cache (size+mtime → sha256) lives in `Cache\hashcache.json` (disposable).

---

## 6. `sessions.jsonl` (machine-owned, append-only; extra file beyond the five requested)

One JSON object per line:
```json
{"v":1,"id":"b2c1…","start":"2026-12-17T14:04:05Z","end":"2026-12-17T15:10:44Z","placeId":1234567890,"universeId":987654321,"gameName":"Example Game","jobIdHash":"a1b2c3d4e5f6","region":"US-East","durationSec":3999,"exit":"normal","robloxVersion":"version-0123456789abcdef"}
```
Absent/`null` for anything the user's privacy toggles disallow. Reader tolerates unknown fields and torn last line.

---

## 7. Versioning & migration strategy

**Rules**
1. Every persisted file has an integer `schemaVersion`. **Bump only on a breaking shape/semantic change** (renamed/removed/retyped field, changed meaning). Adding an optional field with a default is *not* a bump.
2. Code carries a table `Current[file] = N` and an ordered chain `Migration(from→to)` implemented as **pure functions over `JsonNode`** (no I/O, no DI) so they are trivially unit-testable.
3. **Load pipeline** (`ConfigStore<T>.Load`):
   1. Read file; if missing ⇒ defaults (write on first change, not on read).
   2. Parse to `JsonNode`; failure ⇒ **quarantine** to `Config\backup\<name>.corrupt-<ts>`, load defaults, raise user-visible notice (never silently overwrite).
   3. Read `schemaVersion` (missing ⇒ treat as 1 if file looks like pre-versioned user data, else corrupt).
   4. `v == Current` ⇒ deserialize. `v < Current` ⇒ copy original to `Config\backup\<name>.v<v>.<ts>.json`, apply migrations sequentially in memory, validate, write back atomically (only after validation succeeds). `v > Current` (file from a newer Halex) ⇒ **read-only mode for that file**: load best-effort with unknown fields preserved, **do not rewrite**, show "config created by newer Halex — editing disabled", never downgrade.
   5. Validate semantics (ranges, regexes, cross-field); invalid *fields* are replaced by defaults individually with a warning list (not whole-file rejection) — except `flags.json` entries, which are kept and flagged invalid so users don't lose them.
4. **Atomic multi-file migrations:** `settings`, `flags`, `profiles/*` migrate independently; none depends on another's version. If cross-file data is ever required, introduce `Config\.schema` manifest and migrate transactionally (copy dir to `backup\<ts>\`, migrate in temp dir, swap).
5. **Backups:** keep last 5 pre-migration backups per file; pruned automatically.
6. **Testing:** `Halex.Tests/Fixtures/config/v<N>/*.json` golden files for **every released version**; test loads each → migrates → deep-compares with expected `current` golden; CI fails if `Current` was bumped without adding a migration + fixture (checked by a test that enumerates fixture dirs against `Current`).
7. **Forward compat:** unknown props preserved; unknown enum string values ⇒ default + warning (never throw); numeric out-of-range ⇒ clamp + warning.
8. **Concurrency:** leader-only writes; follower processes request changes via pipe (CLI `flags set` while GUI running); config reload on file `LastWriteTime` change with 300 ms debounce; last-writer-wins is acceptable because leader serializes.
9. **Hand-edit friendliness:** JSON with comments/trailing commas allowed on **read** (`JsonCommentHandling.Skip`, `AllowTrailingCommas`), normalized on write (comments are lost — documented).
10. **Release hygiene:** CHANGELOG lists any schema bump + migration notes; a bump is a minor-version event at least.

**Example migration (illustrative, v1 → v2 of settings):** rename `launch.showDialog: "always|whenWorking|never"` → `launch.dialog.mode`; migration moves value, sets `launch.dialog.delayMs` from `dialogDelayMs`, deletes old keys, sets `schemaVersion: 2`. Golden fixture `v1/settings.json` → expected `v2` output asserted.
