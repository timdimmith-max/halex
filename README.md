# Halex

Unofficial open-source Roblox **bootstrapper** for Windows 10/11 (x64). It installs/updates the Roblox Player into its own folder, launches it from `roblox-player:` / `roblox://` links, and adds optional FastFlags, content mods, Discord presence and session history.

> Halex is not affiliated with or endorsed by Roblox Corporation. It does not modify the Roblox client's code or memory, inject code, or access account credentials. FastFlags, content mods and multi-instance may be restricted by Roblox at any time and may carry account risk; use at your own discretion.

## Download
Grab `Halex-Setup-<version>.exe` (installer, no admin needed), or `Halex-win-x64-<version>.exe` / the `-portable.zip`, from the [latest release](https://github.com/timdimmith-max/halex/releases/latest) and run it. Verify it against `SHA256SUMS` if you like; Halex updates itself with signature-checked releases.

## Build

```
dotnet build Halex.slnx -c Release
dotnet test  Halex.slnx -c Release
dotnet publish src/Halex.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o out/pub
```
Requires the .NET 10 SDK. Set `HALEX_ROOT` to run against a sandbox folder instead of `%LocalAppData%\Halex`.

## Use

Run `Halex.exe` → Dashboard → *Make Halex my Roblox launcher* (HKCU only, no admin; your previous launcher is backed up and restorable). Then join games from the Roblox website as usual.

Dev CLI: `dotnet run --project src/Halex.Cli -- --root <dir> install | launch <uri> | flags … | mods … | doctor | status`.

## Docs
[PLAN](docs/PLAN.md) · [ARCHITECTURE](docs/ARCHITECTURE.md) · [FEATURES](docs/FEATURES.md) · [CONFIG_SCHEMA](docs/CONFIG_SCHEMA.md) · [SECURITY](docs/SECURITY_AND_COMPLIANCE.md) · [PROGRESS](docs/PROGRESS.md) · [live checks](docs/spikes/LIVE_CHECKS_2026-12-17.md)

## Releasing (maintainer)
1. Add the private signing key as a repository secret named `HALEX_SIGNING_KEY` (file: `%USERPROFILE%\.halex\signing-key.txt`; never commit it).
2. Bump nothing by hand: tag `vX.Y.Z` and `.github/workflows/release.yml` builds, signs and publishes `Halex-win-x64-X.Y.Z.exe`, `SHA256SUMS` and `SHA256SUMS.sig`. Installed copies pick it up automatically.
3. Emergency brake: attach a signed `compat.json` (see docs/IMPLEMENTATION_NOTES.md, Round 4) to the latest release to switch features off for everyone.

## Before the first release (old notes)
Set `Release.Repo` and `Release.PublicKeyB64` (`halex-cli keygen`; keep the private key as the `HALEX_SIGNING_KEY` secret) and `AppHost.DiscordAppId`. Until then self-update and Discord presence are disabled by design.
