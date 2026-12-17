# Security policy

Report vulnerabilities privately via GitHub Security Advisories on this repository (or the maintainer's contact once published). Please allow 90 days for a coordinated fix.

In scope: URI/argument handling, zip extraction, self-update verification, registry handling, log/diagnostics redaction.
Design rules and threat model: [docs/SECURITY_AND_COMPLIANCE.md](docs/SECURITY_AND_COMPLIANCE.md).

Halex never reads Roblox process memory, injects code, or touches account credentials. If you find code that does, that is a vulnerability: report it.
