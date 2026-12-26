# Halex FAQ and troubleshooting

## Install
**How do I install Halex?** Download `Halex-Setup-<version>.exe` from the [latest release](https://github.com/timdimmith-max/halex/releases/latest) and run it. It installs for your user only (no admin prompt) and offers to make Halex your Roblox launcher. Prefer no installer? Use the `-portable.zip`: run `Halex.exe` and press **Make Halex my launcher** in Settings → Bootstrapper.

**Windows says "Windows protected your PC" (SmartScreen).** Halex is a new, unsigned-by-a-certificate app, so Windows is cautious about it. Click *More info → Run anyway*. You can check the download against `SHA256SUMS` first (`Get-FileHash <file>` in PowerShell).

**Does it need admin rights?** No. Everything lives under `%LocalAppData%\Halex` and `HKCU`.

**Will it break my normal Roblox?** No. Halex keeps its own copy of Roblox in `%LocalAppData%\Halex\Versions` and never edits the official install. It remembers whichever launcher handled Roblox links before and gives it back when you press *Restore previous launcher* or uninstall.

## Using it
**Join buttons still open another launcher.** Roblox's own updater (or another bootstrapper) took the links back. Open Halex once: it repairs them on start. If the same thing happens 3 times in a week, Halex stops and asks on the home screen who should have them.

**The first launch takes a while.** Halex downloads Roblox (about 240 MB) the first time and after each Roblox update. A progress window shows it. Later launches skip the window entirely.

**Roblox won't start after changing settings.** Press *Safe launch* on the home screen: it starts Roblox once without your flags, engine settings and mods. If that works, switch them off one by one ("Apply FastFlags and engine settings" and "Apply mods" in Settings → Bootstrapper). Still broken? Settings → Bootstrapper → Advanced → *Force Roblox reinstallation*.

**A FastFlag does nothing.** Roblox only accepts flags on [its own list](https://devforum.roblox.com/t/allowlist-for-local-client-configuration-via-fast-flags/3966569) and ignores the rest. The FastFlags page marks each one *Accepted* or *Ignored*. That list can change at any time.

**How do I unlock FPS?** In Roblox: Esc → Settings → Maximum Frame Rate. Roblox no longer accepts it from launchers.

**A mod doesn't show up.** Only content files (textures, sounds, fonts…) in `content`, `PlatformContent` or `ExtraContent` are allowed. Executables and scripts are always refused. Mods → the pack's *Files* list shows each file's status and whether another pack overrides it.

**Discord presence doesn't appear.** Turn on Integrations → Discord Rich Presence, keep the Discord *desktop app* running, and check Discord's *Activity Privacy* settings.

**Antivirus quarantined `RobloxPlayerBeta.exe`.** Add an exclusion for `%LocalAppData%\Halex\Versions` and use *Force Roblox reinstallation*.

## Updates
**How does Halex update?** When you open it or join a game, and at most every 6 hours, it checks GitHub. If a newer signed release exists, it downloads it slowly in the background, verifies the signature and checksum, and installs it when Halex closes. Turn it off in Settings → Halex. If a new version fails to start, Halex restores the previous one automatically.

## Safety and privacy
**Does Halex touch the Roblox game or my account?** No. It never reads Roblox's memory, never injects code, never modifies Roblox's programs, and never handles your login or cookies. See [SECURITY_AND_COMPLIANCE.md](SECURITY_AND_COMPLIANCE.md) and [PRIVACY.md](../PRIVACY.md).

**Is it allowed?** Halex is unofficial and not affiliated with Roblox. FastFlags, content mods and multi-instance may be restricted by Roblox at any time and may carry account risk. Use your own judgement.

## Uninstall
Settings → Apps → *Halex* → Uninstall (or `unins000.exe` in `%LocalAppData%\Halex\App`). It restores your previous Roblox links, removes Halex's downloaded Roblox and caches, and asks whether to delete your settings, mods and history too.

## Getting help
Settings → Halex → *Export diagnostic data* builds a scrubbed zip (no tickets, cookies or IP addresses). Attach it to an [issue](https://github.com/timdimmith-max/halex/issues). Error codes like `HLX-DL-003` are explained in [errors.md](errors.md).
