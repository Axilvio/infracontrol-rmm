[Русская версия](CHANGELOG.ru.md)

# Changelog

## 0.6.0-rc.2 — 2027-01-02 (security maintenance candidate)

- Update the official nginx web runtime from the old 1.29 Alpine line to stable **1.30.9-alpine**, pinned to a verified multi-platform image digest. See [upstream advisories](https://nginx.org/en/security_advisories.html); the old version lies within published affected version ranges. Exact feature-specific exploitability in the prior InfraControl configuration is not asserted.
- Upgrade only the flagged Alpine 3.24 runtime packages to patched minima: busybox, busybox-binsh and ssl_client at 1.37.0-r35+, zlib at 1.4-r0+. The real initial Trivy run detected three distinct fixable HIGH CVEs in the busybox package family, so the gate prevented merging until these were addressed.
- Add a vulnerability scan of the built web runtime image using the pinned official Trivy 0.77.0 image. Report all severities and gate fixable HIGH/CRITICAL findings; no Docker socket or production credentials are passed into the scanner.
- Update version metadata and derive the test fixture release version from VERSION. No monitoring, authorization, command, UI or schema functional changes from rc.1.
- Preserve rc.1 source-only tag and previous verification evidence. Check the actual rc.2 GitHub Actions run linked from the release for current test results.

## 0.6.0-rc.1 — 2027-01-01 (release candidate)
Based on the supplied 0.5.9 source. A prerelease candidate; not a production certification.

### Fixed
- Baseline API invalid named arguments and nullable integer type; missing HTTP factory dependency, Relay DNS overload, Agent package downgrade; missing Vite CSS declarations.
- Privileged automation visibility and authorization against both original/proposed rules; malformed automation JSON and unknown triggers handled. Last-administrator updates serialized to prevent a race.
- Relay addresses cannot be replaced using user-supplied arguments; numeric/string PID contract aligned without executing process actions.
- Node HTTP redirects disabled; API responses marked no-store; browser session token no longer persisted across tab lifetime.
- Relay requires explicitly approved CIDRs and protected community instead of shipping site-specific defaults.
- Backup pipeline now fails on a failed dump and uses restricted file-creation mask.
- Security dependency updates and reproducible NuGet/npm lockfiles; patched .NET runtime baseline.

### Improved
- Login states, mobile menu with visible labels, accessible focus and dashboard error/first-device guidance; new UI automation rules are disabled by default.
- Russian and English interface and documentation, operations guide, security/threat model, contribution guide, roadmap, proposed CI and dependency update policy.
- 26 unit scenarios; 52 actual API assertions, administrator race test and 10 browser assertions with synthetic records; see [verification](docs/VERIFICATION.md) for measured scope and limits.

- Final bilingual browser regression: 54/54 (27 per language) plus 10/10 Russian legacy smoke; actual UI and disposable API, localized examples and persistent choice.

### Compatibility / limitations
- Re-login required after browser storage migration. Discovery CIDR configuration on new relays is mandatory.
- No intentional schema migration beyond the 0.5.9 schema; operator should back up and validate upgrading in a lab.
- Real Windows/relay equipment, production TLS and independent security review remain release gates.

## 0.5.9 and earlier
See preserved historical release notes in docs/CHANGELOG_0.5.*.md. These are previous records, not evidence that the current candidate passed the same runtime tests.
