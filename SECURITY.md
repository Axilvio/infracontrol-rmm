[Русская версия](SECURITY.ru.md)

# Security policy

## Safety and support status
InfraControl is a remote administration platform. Use it only with explicit authorization of system/network owners. Do not use it as an unrestricted Internet-facing command service. The distributed code is a release candidate, not an independently certified security product; no security response SLA or supported production release is promised yet. The maintainer should publish contact and supported-release information at release time.

## Reporting
Use private GitHub vulnerability reporting if the maintainer enables it. Until then contact the maintainer privately using a verified channel. Do not open a public issue with exploit details, authentication data, office IP ranges, or customer data. Share affected version, isolated reproduction, impact and proposed remediation, with sensitive values removed. Keep disclosure coordinated until a fix/advisory is available.

## Trust boundaries / threat model
- **Management server compromise:** administrators can perform elevated operations through agents/relays. Restrict management plane access by VPN/VLAN, network allowlists and trusted TLS. Avoid granting excessive roles, separate administrators and operators, and rotate credentials promptly.
- **Enrollment leakage:** shared bootstrap tokens can enroll new nodes; use distinct randomized keys, protect them locally, and rotate after approved onboarding. Existing identity requires the corresponding previous per-node credential. Keep node identity files isolated.
- **Browser token leakage:** bearer tokens stay in per-tab sessionStorage, not persistent localStorage; XSS could still access them. Use same-origin dashboard, restrictive CSP, HTTPS, no third-party scripts, and short-lived authenticated sessions. Cookie-based sessions, MFA and SSO are roadmap items. 
- **Device targeting:** relay addresses derive from the registered device and discovery is restricted to explicitly configured subnets. SNMP v2c traffic is not encrypted; use restricted read-only credential and network segmentation. SSH host key management and service privileges require local review.
- **Package/update supply chain:** integrity is checked with SHA-256, but this is not publisher-signature verification. Only approved operators may supply binaries; build from trusted code and verify package provenance independently. Do not distribute unsigned third-party binaries indiscriminately.
- **Outbound notifications:** protect the AES-GCM master key outside PostgreSQL; keep private webhook target permission disabled unless explicitly needed. Restrict egress as well as relying on in-app DNS and redirect rules. No provider credentials are committed.
- **Backup and logging:** databases may contain inventory, user metadata and remote-operation history; encrypt off-host backup storage, restrict logs, redact private data and test restore. Local backups are not sufficient for disaster recovery.
- **Availability:** rate limit authentication/enrollment, monitor storage and queue limits, and use patched dependency/runtime versions. Serialized last-administrator and user session protections are not a substitute for organizational separation and independent testing.
- **Unresolved validation:** Windows installation, production TLS, real endpoints, live SNMP, updates, disaster recovery and a complete adversarial review require further isolated tests. Multi-tenant isolation is not implemented. See [verification](docs/VERIFICATION.md) and the [historical security design reference](docs/SECURITY.md).

## Release security baseline
Use .NET 10.0.16 or later supported security patches; see the [Microsoft advisory](https://github.com/dotnet/runtime/security/advisories/GHSA-jhxf-6qff-p2jg). The dependency audit of this release candidate is a point-in-time check only. Always re-run dependency auditing before deployment.

For rc.2, the official nginx runtime is pinned to stable 1.30.9-alpine; [upstream advisories](https://nginx.org/en/security_advisories.html). CI additionally examines the built web image using pinned Trivy and gates fixable HIGH/CRITICAL findings. The scan is not a comprehensive assessment of the entire stack.
The first web-image scan blocked known Alpine busybox-family vulnerabilities; patched package minimum versions are set in the web Dockerfile and revalidated by CI. See [Alpine Security Tracker](https://security.alpinelinux.org/srcpkg/busybox).
