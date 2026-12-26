# Privacy

Halex has **no telemetry, analytics, accounts or crash uploads**. Everything it stores stays on your PC under `%LocalAppData%\Halex`.

## What Halex contacts
| Destination | Why | When |
|---|---|---|
| `clientsettingscdn.roblox.com`, `clientsettings.roblox.com` | find the current Roblox version | each launch (and once at start-up of the app) |
| `setup.rbxcdn.com`, `setup-aws.rbxcdn.com`, `setup-ak.rbxcdn.com` | download Roblox | only when an update/install is needed |
| `api.github.com`, `github.com`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com` | check for and download Halex updates | when you start Halex or join a game, at most every 6 hours; can be turned off |
| `apis.roblox.com`, `games.roblox.com`, `thumbnails.roblox.com`, `*.rbxcdn.com` | game names, icons and player counts | only with *Look up game info* on: while you play, and once a minute while Play History is open |
| `raw.githubusercontent.com`, `github.com` | the mod library | the list when you open *Library* on the Mods page; a mod only when you press *Add* on it |
| `ipinfo.io` | server location | only with *Query server location* on; sends only the game **server's** IP |
| Discord (local pipe on your PC) | Rich Presence | only with *Show game activity* on |

Requests carry a generic `Halex` user agent (with the version for Roblox's servers) and no identifiers.

## What Halex stores
Settings, FastFlags, mod packs, logs, cached Roblox packages and (optional) play history. Server ids in the history are hashed and IP addresses are never stored. Logs are scrubbed of join tickets, cookies and IP addresses as they are written. **Halex never reads or stores your Roblox login/cookies.**

## Diagnostics
*Export diagnostic data* builds a zip locally, scrubbed again before saving. Nothing is uploaded; you choose what to share.
