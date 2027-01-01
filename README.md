<div align="center">

# InfraControl

**Self-hosted RMM, network monitoring and IT asset management for small IT teams.**

Windows endpoints · Office Relay · Linux metrics · SNMP · Inventory · Alerts · Automation

`v0.6.0-rc.1` · **Release candidate; not yet production-certified**

[Русская версия](README.ru.md) · [Installation](docs/DEPLOYMENT.md) · [Architecture](docs/ARCHITECTURE.md) · [API](docs/API_REFERENCE.md) · [Security](SECURITY.md) · [Contributing](CONTRIBUTING.md) · [All documentation](docs/INDEX.md)

</div>

## One console, your own infrastructure

InfraControl brings together remote monitoring and management (RMM), network monitoring (NMS) and IT asset management (ITAM). It is designed for an administrator responsible for Windows workstations, servers, printers, switches and multiple office sites, without exposing inbound management ports on endpoints. The API, database, web console and optional relay are self-hosted.

![InfraControl dashboard running against a synthetic local test database](docs/screenshots/dashboard-desktop-en.png)

*Actual 0.6.0-rc.1 interface, populated by the test harness with fictional devices and documentation-only IP addresses; not a production screenshot. See [device view](docs/screenshots/devices-desktop-en.png) and [mobile dashboard](docs/screenshots/dashboard-mobile-en.png).*

### What can it do?

| Area | Implemented capability |
|---|---|
| Endpoint management | Windows agent heartbeats, hardware/software inventory, metrics, historical changes and authenticated command queue |
| Network monitoring | Office Relay, explicitly scoped IPv4 CIDR discovery, ICMP/TCP, SNMP v2c, printers, interfaces, LLDP topology |
| Multi-site administration | Site registry, relay status, device filters, maintenance and archive workflows |
| IT automation | Rule-based alerts and scheduled/event-driven automation, task history, audited bulk operations |
| Software & updates | Agent MSI/EXE packages and managed agent/relay updates with SHA-256 integrity and command-bound downloads |
| ITAM | Device-linked assets, lifecycle and warranty records, CSV reports |
| Notifications | Telegram and HTTPS Webhook channels, durable outbox, retries, deduplication identifiers and encrypted credentials |
| Security | Password hashing, separate enrollment credentials, per-node secrets, JWT/RBAC, TLS deployment guidance, audit log |

Capabilities are present in the implementation. Lab verification is deliberately distinguished from Windows service, real-device or production deployment validation in [verification](docs/VERIFICATION.md).

## Architecture at a glance

```mermaid
flowchart TD
    O[IT administrator] -->|HTTPS| P[Reverse proxy]
    P --> W[React dashboard]
    P --> A[ASP.NET Core API]
    A --> D[(PostgreSQL)]
    A --> S[(Package storage)]
    N[Windows Agent] -->|outbound HTTPS polling| P
    R[Office Relay] -->|outbound HTTPS polling| P
    R -->|authorized CIDRs only| L[Printers / switches / Linux hosts]
```

The relay runs inside each authorized network. No required inbound WinRM, SMB, RDP or SSH exposure at the endpoints. This is not a remote desktop streaming service or a public SaaS platform. Treat the management plane as high trust; commands and software deployment can materially alter managed devices.

## Local evaluation in minutes

**Prerequisites:** Linux/macOS shell (or WSL), Docker Engine, Docker Compose (v2-compatible or v5), OpenSSL and an accessible internet connection for image/dependency pulls. Port 8080 and 5080 on the host's loopback interface must be free. Use a disposable environment for evaluation.

From the extracted source tree:

```bash
bash scripts/init-env.sh
docker compose up -d --build
curl -fsS http://127.0.0.1:5080/health/ready
```

Open **http://127.0.0.1:8080** on the same host. Username is `admin`; the generated password is in your local `.env` file. Never commit or share the file. The first start initializes an empty database. This local HTTP workflow is for viewing the console only. Do not enroll real nodes until you configure trusted HTTPS, isolate the server, rotate/access-protect the generated secrets and authorize an explicit network scope.

Next: [production deployment and upgrading](docs/DEPLOYMENT.md), [install the first agent/relay](docs/NODES.md), [operations and troubleshooting](docs/OPERATIONS.md).

## For developers

- .NET 10.0.405 SDK (security-patched 10.0.16 runtime), ASP.NET Core, EF Core/Npgsql.
- React 19, TypeScript, Vite, Node.js 24 LTS; pinned npm and NuGet lockfiles.
- PostgreSQL 16, Docker Compose, Nginx. Windows Agent and Windows/Linux Office Relay.
- The web console supports Russian and English. Choose a language in the interface; the preference is retained locally. Technical documentation is available in both languages.

```bash
bash scripts/verify-release.sh
```

The script compiles all components and runs the protocol and unit suites. See [developer guide](docs/DEVELOPMENT.md) for precise commands, isolated API smoke and the planned CI workflow. Do not point the smoke test at an existing installation.

## Project status

This is a release candidate rebuilt from the 0.5.9 baseline. Current work is focused on secure defaults, reproducible builds, test coverage, installation clarity and a usable first-run experience. Remaining release gates include real Windows installation/upgrade, real-device relay compatibility, production TLS/reverse-proxy validation and independent security review. No claims are made about production deployments, customer counts or independent certification.

- [Roadmap](ROADMAP.md)
- [Changes](CHANGELOG.md)
- [Report a bug or propose a feature](CONTRIBUTING.md)
- [Vulnerability reporting and authorized-use requirements](SECURITY.md)
- [Apache-2.0 license](LICENSE) · [Third-party dependencies](docs/THIRD_PARTY.md)

