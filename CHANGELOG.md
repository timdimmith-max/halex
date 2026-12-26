# Changelog

The release workflow publishes the matching section as the release notes, so every version needs one.

## 0.1.4
**New**
- Play History shows your games as tiles with their icon and how many people are playing right now. Sort by last played or most played, and click one to join.
- Mod library: classic cursors, dot and crosshair cursors, a small shift lock dot, old or silent character sounds, and cat emoji. Files are downloaded from GitHub when you add one, and checked before use. New mods appear in the library without a Halex update.
- "Potato graphics" FastFlag preset: the lowest graphics Roblox still allows.
- Short animations when pages and windows open. They follow the Windows "Animation effects" setting.

**Changed**
- Home and Settings are no longer open at the same time. Closing Settings brings you back to the home screen.

## 0.1.3
**Fixed**
- "Restore previous launcher" now stays restored, and "Re-claim links automatically" can really be turned off. If another launcher keeps taking the links, Halex stops after 3 times a week and asks you.
- Links in Arabic and some other languages, links with `launchData`, and `roblox://placeId=…` links work. New fields Roblox adds to links no longer block launches.
- A "Starting Roblox" window could stay open after a fast launch. Launch errors are now always shown, even with the progress window turned off.
- Updates now also happen for people who only use join links, interrupted downloads are retried next time, and going back to the previous version works after "Restart to update".
- Damaged or half-written settings files no longer stop Halex from starting: the last good copy is restored.
- Multi-instance works on its own, "Quit Halex" no longer closes your game, and a double-click no longer opens two games.
- Uninstalling while Roblox is open no longer leaves broken join links.
- Play history records every game, not only the last one, and no longer counts time in menus.
- Private servers joined from inside the Roblox app are hidden on Discord too.
- Old Roblox versions are cleaned up after fast launches.

**New**
- Safe launch button, welcome screen, settings search, and a Play History page with playtime and "Play again".
- Import flags, mods and the Discord switch from Bloxstrap.
- Every FastFlag shows whether Roblox accepts it. New engine options: gray sky, frozen voxel lighting, ignore display scaling. Options Roblox ignores (FPS cap, network) moved to Advanced and say so.
- Drop `.zip` mod packs onto the Mods page, and see previews of images.
- Spanish, French and Brazilian Portuguese (may contain mistakes; corrections welcome).
- Problems such as skipped mods are shown on the home screen. All controls have names for screen readers.

**Safety**
- The downloaded Roblox client must carry Roblox's own signature.
- Update downloads check every redirect. A backup signing key is built in, and release secrets are only given to the step that needs them.

## 0.1.2
- Installer, optional code signing and FAQ.

## 0.1.1
- First public release.
