# Contributing to Halex

Thanks for helping. Halex is a **bootstrapper**, not a client modification: read [docs/SECURITY_AND_COMPLIANCE.md](docs/SECURITY_AND_COMPLIANCE.md) §2 first. PRs that touch Roblox's process memory, inject code, patch Roblox binaries, handle credentials, or try to defeat anti-cheat are rejected without review.

## Build and test
```
dotnet build Halex.slnx -c Release
dotnet test  Halex.slnx -c Release
powershell -File build/check-banned.ps1
```
Needs the .NET 10 SDK on Windows. Use `HALEX_ROOT=<dir>` (or `halex-cli --root <dir>`) to run against a sandbox; sandbox runs use a separate registry area and can't touch your real Roblox links.

## Ground rules
- Keep the design docs in `docs/` accurate; update them in the same PR.
- New parsers/extractors need adversarial tests. New network hosts must be added to [PRIVACY.md](PRIVACY.md) and the allowlist.
- New error codes go in [docs/errors.md](docs/errors.md) (a test enforces this).
- Config changes: additive keys need no schema bump; breaking changes need a migration plus a golden fixture under `tests/Halex.Tests/Fixtures/config/`.
- Any new Windows API call must be added to `build/check-banned.ps1`'s allowlist with a one-line justification in review.
- Roblox's endpoints are undocumented. If you change how Halex talks to them, run `HALEX_CANARY=1 dotnet test --filter Canary`.

## Reporting security issues
See [SECURITY.md](SECURITY.md); please don't open a public issue for vulnerabilities.
