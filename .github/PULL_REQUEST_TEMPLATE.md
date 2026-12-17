## What and why

## Checklist
- [ ] `dotnet test` passes and `build/check-banned.ps1` passes
- [ ] No banned APIs, no new P/Invoke without review note
- [ ] No new network host (or `PRIVACY.md` + allowlist updated)
- [ ] New parser/extractor code has adversarial tests
- [ ] Nothing in logs can leak tickets, cookies or IPs
- [ ] Config additions validated; docs updated; new `HLX-*` codes in `docs/errors.md`
