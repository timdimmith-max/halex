# Halex error codes

Every user-visible failure carries a stable code (`HLX-AREA-NNN`). The log and the error dialog show it; quote it when asking for help. A test (`ErrorCatalogTests`) fails if a code exists in the source but is missing here.

| Code | Meaning | What to do |
|---|---|---|
| HLX-CFG-001 | A download mirror in settings is not an `*.rbxcdn.com` host (rejected for safety). | Fix the mirror list in Settings → Bootstrapper → Advanced. |
| HLX-CLI-001 | Dev CLI: no installed Roblox version. | Run `halex-cli install` first. |
| HLX-CLI-002 | Dev CLI: `HALEX_SIGNING_KEY` not set. | Set the environment variable. |
| HLX-DL-001 | A package could not be downloaded from any mirror. | Check your connection; retry. Partial downloads resume. |
| HLX-DL-002 | The package manifest could not be fetched from any mirror. | Check your connection; Roblox's CDN may be down. |
| HLX-DL-003 | A package's MD5 did not match after download from two sources. | Retry later; if it repeats, the CDN is serving a bad file. |
| HLX-DL-010 | A mirror was not HTTPS (blocked). | Fix the mirror list. |
| HLX-DL-011 | The manifest was larger than allowed. | Retry later; report if repeatable. |
| HLX-DL-020 | Disk full while downloading. | Free space on the drive holding `%LocalAppData%`. |
| HLX-DL-416 | Server rejected a resume range. | Automatic; the download restarts. |
| HLX-EXT-001 | A zip was refused (path traversal, bomb, reserved name, symlink…). | Don't use that archive. For Roblox packages, report it. |
| HLX-FLG-001 | Invalid FastFlags and "keep launching" is off. | Fix or remove the flagged flags. |
| HLX-INS-002 | A cached package disappeared during install. | Retry. |
| HLX-INS-003 | `RobloxPlayerBeta.exe` missing after extraction. | Retry; use Bootstrapper → Force reinstall. |
| HLX-INS-020 | Not enough disk space to install Roblox. | Free the amount shown in the message. |
| HLX-INS-030 | The downloaded Roblox client is not signed by Roblox (refused). | Retry with Bootstrapper → Force reinstall; report if it repeats. |
| HLX-LCH-001 | Installed Roblox has no player executable (antivirus?). | Force reinstall; add a Defender exclusion for `%LocalAppData%\Halex\Versions`. |
| HLX-LCH-002 | Windows refused to start the player. | Check antivirus/permissions. |
| HLX-MAN-001 | The package manifest had an unexpected format. | Roblox may have changed it: update Halex. |
| HLX-MOD-010 | Mod pack to export was not found. | Rescan packs. |
| HLX-MOD-011 | The imported file is not a valid zip. | Pick another file. |
| HLX-MOD-013 | A library mod download was wrong or damaged. | Try again later. Nothing was added. |
| HLX-MOD-012 | The imported archive has no usable content files. | It may contain only scripts/executables (always refused). |
| HLX-PKG-001 | Roblox shipped a package Halex doesn't know where to put. | Halex looks for a signed fix automatically; if it still fails, update Halex. It refuses to guess destinations. |
| HLX-UNI-001 | Uninstall blocked: a Halex-started Roblox is running. | Close Roblox and retry. |
| HLX-UPD-001 | Update signature invalid (update rejected). | Don't install; report. |
| HLX-UPD-002 | Update exe not listed in `SHA256SUMS`. | Report; the release is malformed. |
| HLX-UPD-003 | Update SHA-256 mismatch (update rejected). | Retry; report if repeatable. |
| HLX-UPD-004 | Update asset on a host that isn't allowed. | Report. |
| HLX-UPD-005 | Update asset larger than allowed. | Report. |
| HLX-UPD-006 | Too many redirects while downloading an update. | Retry later. |
| HLX-UPD-007 | GitHub is limiting requests from your network, so Halex couldn't check for updates. | Nothing to do: it tries again later. |
| HLX-URI-001 | A Roblox link was rejected as malformed or unsafe. | Use the Play button on roblox.com; report if it was a normal link. |
| HLX-VER-001 | Roblox's version service could not be reached. | Halex launches your installed version if there is one. |
| HLX-VER-002 | Version response too large. | Retry later. |
| HLX-VER-003 | Version response in an unexpected format. | Roblox may have changed it: update Halex. |
| HLX-VER-401 | Roblox refused the requested channel. | Use `LIVE` (Halex falls back automatically if allowed). |
