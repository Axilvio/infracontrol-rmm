[Русская версия](OPERATIONS.ru.md)

# Operations and troubleshooting

## Administrative roles

| Capability | Administrator | IT Engineer |
|---|---|---|
| Device inventory, telemetry, audit, sites | Read | Read |
| Standard device operations, inventory, alerts/acknowledgment | Yes | Yes |
| Arbitrary shell (PowerShell/CMD/SSH) and deployment/update APIs | Yes | Denied |
| Read or modify the actions of privileged automation rules | Yes | Denied/redacted |
| Users, site/relay administration, notification credentials, update management | Yes | Denied |

Permissions are enforced by the server, not just menu visibility. IT Engineer is a powerful operator role, not read-only, and may perform restart, shutdown, service operations and process actions. Review exact `CommandCatalog` and API policies. There is no tenant isolation, SSO or MFA implemented. Restrict panel access and use strong credentials. Last active Administrator cannot be disabled through the serialized user-security update path.

## Troubleshooting

| Symptom | Check |
|---|---|
| Web cannot load | Host loopback ports; `docker compose ps`, Web/API logs and `/health/ready` |
| API startup fails | Required non-placeholder secrets, PostgreSQL connection, schema compatibility and package write/free space |
| Login rejected | Username, initial generated password, account enabled, clock skew and rate limiter; no default hardcoded password |
| Agent absent | Service logs, correct SiteCode, valid HTTPS and unique Agent enrollment token; previous identity proof on existing managed device |
| Relay absent | Correct distinct relay token, protected SNMP credential, explicit valid CIDR scope, service status/network route |
| Command not delivered | Device managed and online, correct role, target type, relay assigned/enabled, command state, maintenance/archive status |
| Update fails | Trusted package platform/version, unmodified SHA-256, disk capacity, service health, rollback and status confirmation |
| Notifications fail | External encryption key configured, target policy, provider connectivity, delivery/dead-letter state; avoid sending sample messages to real recipients |
| Unexpected client IP | Verify actual trusted proxy hop and overwriting of forwarded headers; never widen trust just to fix the display |
| Network topology incomplete | Relay reachability and SNMP support; LLDP varies; do not broaden scans outside approved subnets |

## Health and task monitoring
`/health/live` reports process availability/version; `/health/ready` verifies schema/package storage. Admin diagnostics: `/api/system/status`. Use alerts for sustained errors rather than health polling every second. Review audit logs, notification dead letters and stale commands. Backup/restoration drill should verify source artifacts and database separately.

See [deployment](DEPLOYMENT.md), [nodes](NODES.md), [security](../SECURITY.md).
