# Mod library

`library.json` is the list shown under **Mods → Library**. Halex reads it from `main` when someone opens the library, so a merged change shows up within minutes, without a new release. A copy is built in for offline use.
Each file is downloaded from GitHub only when someone presses *Add*, and must match its `sha256`.

To suggest a mod, open a pull request that adds an entry (`id` starts with `library-`; links must be on `github.com` or `raw.githubusercontent.com`) (and, for original work, its files under `files/`):
- content files only (images, sounds, fonts) that you made or may share, with a `source` that says where they come from
- links pinned to a commit or release, never to a branch that changes
- never change a file that is already listed; add a new one, because the offline copy checks the old hash
