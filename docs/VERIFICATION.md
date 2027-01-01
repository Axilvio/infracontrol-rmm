[Русская версия](VERIFICATION.ru.md)

# Verification — 0.6.0-rc.1 candidate

Date: 2027-01-01. Source provenance: supplied 0.5.9 archive, SHA-256 `7d9cb2593831156a1cec759b6917cf5501880ba18c308bb3015f7ea4e0c25366`. Its 119 manifest entries were verified. The original archive remained unchanged. Changes were made in a separate private copy.

## rc.2 security maintenance verification

The public rc.1 GitHub Actions run [#53202925208](https://github.com/Axilvio/infracontrol-rmm/actions/runs/53202925208) passed all three jobs. Its disposable Compose job built, started and removed PostgreSQL, API, backup and web services, and passed 52 HTTP assertions, 54 bilingual browser checks and the administrator race. The preceding local measurements below are historical rc.1 evidence.

The first actual web-runtime Trivy scan blocked the candidate on Alpine 3.24 busybox-family findings (CVE-2026-124747, CVE-2026-140044 and CVE-2026-38754; also lower-severity findings). We verified the patched packages in the official Alpine 3.24 repository for x86_64 and aarch64 and require minimum versions 1.37.0-r35 for busybox, busybox-binsh and ssl_client and 1.4-r0 for zlib. These packages are resolved from the official stable repository at build time; a new image variance is rechecked by CI.

For rc.2 the nginx image is pinned to official stable 1.30.9-alpine OCI index `sha256:83cc137be6094da4a311e2882a048eb15d463ff06250f4c05dd611d27468bdce`, checked against the public Docker registry digest and bytes. Upstream [security advisories](https://nginx.org/en/security_advisories.html) list relevant affected versions and fixes, including CVE-2026-137663. Not all features are enabled by our config; no exploit reproduction is claimed. The CI verifies the built web runtime with Trivy 0.77.0, reports all severities, and fails fixable HIGH/CRITICAL. Scan scope excludes other image layers, native services, production networks and independent penetration testing. The actual rc.2 CI outcome is linked separately by its release notes; do not infer a future result from this file.


## Observed results
| Check | Result | Scope |
|---|---|---|
| Baseline actual build | Failed before changes | API 5 compiler errors; Agent NuGet downgrade; Relay HTTP factory and DNS compile issues; Web CSS type declaration error |
| API/Agent/Relay Release compilation | PASS, each 0 warnings and 0 errors | Linux .NET SDK 10.0.405, runtime 10.0.16, locked dependencies |
| Self-contained node cross-publish | 3/3 PASS | Windows x64 Agent and Relay: PE32+; Linux x64 Relay: ELF; not installed/executed |
| Web TypeScript + Vite | PASS | Node 24.24.0, Vite 8.4.6, compiled production assets |
| Legacy static/protocol suites | 3/3 PASS | Static artifacts, managed update protocol, notification protocol; source/protocol model checks, not real updates or external notifications |
| xUnit policy regression | 26/26 PASS | PID parsing contract, RBAC fail-closed classification, trusted proxy, hashing, relay target binding and package command separation |
| API integration | 52/52 PASS | Real API + temporary PostgreSQL 16.16, new schema and synthetic fixture only; HTTP/readiness, login, no-cache, RBAC, enrollment, per-node credentials, redaction, heartbeat, command queue cancellation, target binding, disabled users |
| Last-admin race | PASS | Real concurrent API updates: one succeeds, one is denied, exactly one active Administrator remains |
| Browser/UI | 10/10 PASS | Actual compiled React app + local API, headless Chrome 151; login/wrong password, role session storage, device filter, 390px mobile layout, logout and no unhandled page errors |
| npm audit | 0 findings returned | Current registry advisory source, includes declared dev dependencies; baseline had 1 critical and 2 high; not a security guarantee |
| NuGet package audit | No vulnerable packages reported | API, Agent, Relay and test project, direct/transitive against current NuGet source; patched 10.0.16 known advisory |
| Compose config | PASS | Official checksum-verified Docker Compose 5.8.0 CLI config validation, not a container runtime or Docker daemon test |
| YAML/shell/source hygiene | PASS | Workflow/config syntax, generated secret-file permissions and distinct keys, and targeted source regex hygiene; not an exhaustive secret scanner or security audit |

The PostgreSQL/Chrome/Compose test toolchains were isolated and are not shipped. Database and test processes were stopped after each run. Scripts are reproducible against a suitable local environment; consult GitHub Actions for CI status. This table records local baseline results before bilingual localization. Authentication secrets and the synthetic database are not in the release tree. Screenshots in docs/screenshots were captured from the actual application with fictional device names and TEST-NET documentation addresses.

## Bilingual localization retest (2027-01-01 UTC)

The final RU/EN build was compiled with TypeScript and Vite (42 modules). On a new isolated PostgreSQL 17.12 database, the actual API passed 52/52 integration assertions. API Release compilation succeeded with zero warnings and errors; policy tests passed 26/26 and all three static/protocol suites passed. After the mobile login brand fix, the final compiled UI passed **54/54 bilingual browser checks** (27 per language) plus the existing **10/10** Russian browser smoke; the actual concurrent administrator test passed again. Headless Chrome 151.0.7922.34 loaded the real UI and real API. Both browser defaults, all 13 authenticated navigation sections, device details, wrong-password notices, safe confirmation dismissal, preserved canonical command values, session isolation, persistent language selection, 390 px login/dashboard/navigation layout and sign-out were checked. Browser requests other than local reads and login were blocked by the bilingual harness, and no such attempts or unhandled browser errors occurred. The screenshots in this version were captured from this final run, using synthetic TEST-NET device records only.

The application translates interface text, known errors and display values; user-entered names, command identifiers, JSON, unrecognized diagnostic text and protocol data are intentionally not translated. Historical source QA records remain archival. The updated CI includes the bilingual smoke, but GitHub execution is still a separate check.

## Not verified / release gates
- Actual Docker container build/start/stop and backup container runtime; Compose config syntax did pass.
- Windows service installation, upgrade, uninstall, native command execution, driver/telemetry behavior, real rollback and code signing.
- Real network scans, SNMP/LLDP/WOL, SSH, production reverse-proxy/TLS/certificate chains and external notification delivery.
- Large real inventories, migration from existing production instances, backup recovery drill, penetration testing or independent security audit. The owner confirmed rights and authorized Apache-2.0; this is not an independent legal review.
- GitHub CI runs, deploys, public distribution, endorsements, customers, stars or downloads.

No real endpoints, live scanning or remote commands were executed during these local tests. All managed operations were validated at authorization/queue boundaries using fake records, and benign queued fixture commands were cancelled before dispatch. The implementation is a release candidate, not an assurance of zero bugs or vulnerabilities.
