# Halex

Unofficial open-source Roblox **bootstrapper** for Windows 10/11 (x64). It installs/updates the Roblox Player into its own folder, launches it from `roblox-player:` / `roblox://` links, and adds optional FastFlags, content mods, Discord presence and session history.

> Halex is not affiliated with or endorsed by Roblox Corporation. It does not modify the Roblox client's code or memory, inject code, or access account credentials. FastFlags, content mods and multi-instance may be restricted by Roblox at any time and may carry account risk; use at your own discretion.

![Halex home screen](docs/images/home.png)

| | |
|---|---|
| ![Engine settings](docs/images/engine.png) | ![Mods](docs/images/mods.png) |
| ![FastFlags](docs/images/flags.png) | ![Play history](docs/images/history.png) |

## Features
- **Fast**: join links start Roblox without opening any Halex window.
- **Engine settings and FastFlags**, each marked with whether Roblox accepts it.
- **Mods** with profiles, conflict view, previews, and originals that always come back.
- **Mod library** with ready-made cursors, sounds and emoji.
- **Discord presence, play history, multi-instance** (all optional, off by default).
- **Import from Bloxstrap**, safe launch, and signed updates that go back by themselves if they fail.
- **No telemetry, no admin rights.** English, Spanish, French, Brazilian Portuguese.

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

Run `Halex.exe` and follow the welcome screen, or press *Set up* on the home screen (HKCU only, no admin; your previous launcher is remembered and restorable). Then join games from the Roblox website as usual.

Dev CLI: `dotnet run --project src/Halex.Cli -- --root <dir> install | launch <uri> | flags … | mods … | doctor | status`.

## Docs
[PLAN](docs/PLAN.md) · [ARCHITECTURE](docs/ARCHITECTURE.md) · [FEATURES](docs/FEATURES.md) · [CONFIG_SCHEMA](docs/CONFIG_SCHEMA.md) · [SECURITY](docs/SECURITY_AND_COMPLIANCE.md) · [FAQ](docs/FAQ.md) · [CHANGELOG](CHANGELOG.md) · [PROGRESS](docs/PROGRESS.md) · [live checks](docs/spikes/LIVE_CHECKS_2026-12-17.md)

## Releasing (maintainer)
1. Add a section for the version to [CHANGELOG.md](CHANGELOG.md); it becomes the release notes.
2. Tag `vX.Y.Z` and push the tag. The release workflow tests, builds, signs and publishes. Installed copies update themselves.
3. Emergency brake: edit `compat.json` and run the *publish-notice* workflow. It can switch features off, or tell Halex where a new Roblox package belongs, without a new version.

The workflow needs the `HALEX_SIGNING_KEY` secret. Keep the backup key offline; both are described in [IMPLEMENTATION_NOTES](docs/IMPLEMENTATION_NOTES.md).
