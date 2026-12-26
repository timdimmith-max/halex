# Mod library

`library.json` is the list shown under **Mods → Library**. It is built into Halex, so a change needs a new release.
Each file is downloaded from GitHub only when someone presses *Add*, and must match its `sha256`.

To suggest a mod, open a pull request that adds an entry (and, for original work, its files under `files/`):
- content files only (images, sounds, fonts) that you made or may share, with a `source` that says where they come from
- links pinned to a commit or release, never to a branch that changes
- never change a file that is already listed; add a new one, because older Halex versions check the old hash
