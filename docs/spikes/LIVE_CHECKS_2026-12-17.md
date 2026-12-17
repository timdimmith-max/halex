# Live checks — 2026-12-17

Method: unauthenticated `curl` against public endpoints, ranged/full downloads of small packages (MD5-compared to the manifest), inspection of this machine's existing Roblox install/log files (patterns only), and a web search for .NET support dates. Roblox version at time of check: `0.751.0.7511591` = `version-dd5930ab197f4590`.

## Results

| # | Claim in plan | Result | Doc change |
|---|---|---|---|
| 1 | .NET 8/9 near EOL | **Confirmed.** .NET 8 and .NET 9 both ended support **2026-11-10**. .NET 10 is LTS, supported to **2028-11-14**. SDK `10.0.404` already installed locally. | ADR-001 **Accepted**: `net10.0-windows` |
| 2 | `GET clientsettingscdn.roblox.com/v2/client-version/WindowsPlayer` | **Confirmed.** `{"version":"0.751.0.7511591","clientVersionUpload":"version-dd5930ab197f4590","bootstrapperVersion":""}`. `bootstrapperVersion` is now empty — don't depend on it. | none |
| 3 | `GET setup.rbxcdn.com/version` fallback | **Wrong/unsafe.** Returned `version-6552be68b05d41a5` ≠ API guid, and its manifest returns **403**. Stale/other product. | Removed as fallback. New fallback host: `clientsettings.roblox.com` (same JSON, confirmed 200) → then last-known-good |
| 4 | Channel path `/channel/production` | **Wrong.** `channel/production` → **401**. `channel/LIVE` → 200 (same guid as default). Unknown channels (`zintegration`, `zlive`) → **401 "Not authorized"**. | Default channel = `LIVE`; non-LIVE channels are effectively restricted for anonymous clients |
| 5 | Manifest at `{mirror}/{guid}-rbxPkgManifest.txt`, `v0` + 4-line records | **Confirmed** on all 3 mirrors (200, 1637 B, identical). | none |
| 6 | Package set | **Changed.** No `content-avatar.zip`; new `extracontent-places/luapackages/translations/models/textures.zip`; manifest ends with `RobloxPlayerInstaller.exe` (**not a zip**, 13.89 MB). 20 records total. | Package map updated; non-zip records must be skipped/handled explicitly |
| 7 | MD5 in manifest = MD5 of the zip | **Confirmed** (9 packages downloaded, all matched). | none |
| 8 | Range/resume | **Confirmed** `Accept-Ranges: bytes`, `206` on ranged GET. **ETag = MD5** (quoted) → `If-Range` with the manifest MD5 works. Packages are `Cache-Control: public, max-age≈1yr`, S3-backed. | Resume text updated |
| 9 | Zip entry names | **Quirk:** some zips contain **rooted directory entries** (`/`, `/CrossExpVoicePatchConfig/`). Files had relative names. `ssl.zip`/`WebView2.zip` contain files at zip root (→ `ssl\`, version root). | SafeExtractor: tolerate/skip rooted *directory* entries, still reject rooted *file* entries |
| 10 | `DeployHistory.txt` | Exists; GUIDs are masked (`version-hidden`) → not usable for guid lookup. | not used |
| 11 | Player log dir/format | **Confirmed** `%LocalAppData%\Roblox\logs\`. Name: `<clientVersion>_<UTC yyyyMMddTHHmmssZ>_Player_<5hex>_last.log`. Sibling `…_Player_<5hex>_CrashHandler_last.log` exists (**must be excluded**). The 5-hex is **not the PID**. | Log discovery rules fixed |
| 12 | Log line shapes | **Confirmed:** `[FLog::Output] ! Joining game '<jobId GUID>' place <placeId> at <ip>`; `[FLog::Network] UDMUX Address = <ip>, Port = <n> \| RCC Server Address = …`; `[DFLog::NetworkClient] Connection accepted from <ip>\|<port>`; `[FLog::Network] serverId: <ip>\|<port>`; `[FLog::SingleSurfaceApp] leaveUGCGameInternal`; `[FLog::Network] Time to disconnect replication data: <s>`. Line prefix: ISO-8601 UTC `,seconds,threadHex,level`. | Pattern table updated |
| 13 | Existing handler on this machine | `HKCU\…\roblox-player` and `roblox` → another bootstrapper's exe with args `-player "%1"` (not Roblox's launcher). Shows real-world case: **another bootstrapper owns the handler**. | First-run must detect/name current owner, show it, back it up, and ask before replacing |

## Still unverified (needs a real join under process monitoring — spike S1)
- Exact `RobloxPlayerBeta.exe` argv produced by the official launcher for `roblox-player:` and `roblox:` URIs.
- Launch-ticket (`gameinfo`) charset/length.
- Content of `AppSettings.xml` the official installer writes.
- Value wire format in `ClientAppSettings.json` (string vs native types).
- Anonymous behavior of non-LIVE channels with a *real* channel name (all tried names were 401).
