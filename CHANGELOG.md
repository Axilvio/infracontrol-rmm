[Русская версия](CHANGELOG.ru.md)

# Changelog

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
