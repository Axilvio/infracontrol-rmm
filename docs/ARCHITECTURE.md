[Русская версия](ARCHITECTURE.ru.md)

# Architecture and data flow

| Component | Source | Responsibilities |
|---|---|---|
| API | src/Server | ASP.NET Core minimal APIs; EF Core/Npgsql; JWT user/RBAC; per-node authentication; persistent queues, audit, schema migrations and background workers |
| Web | src/Web | React/TypeScript SPA; same-origin requests via Nginx; dashboard, devices, sites, alerts, software, assets, automation and admin views |
| Agent | src/Agent | Windows x64 service; outbound HTTPS enrollment, heartbeat, snapshots, command polling, local actions and managed updates |
| Relay | src/Relay | Windows/Linux service; outbound HTTPS, authorized IPv4 discovery, SNMP, WOL, configured SSH monitoring, command lifecycle |
| PostgreSQL | docker-compose.yml | Device/site/users, inventory snapshots/metrics, remote commands, alerts/notifications, package metadata, ITAM, audit and migration state |
| Package storage | package_storage volume | Binary packages, archival/backup and authenticated command-bound downloads |

### Protocol boundaries
End users log in with username/password. Passwords are PBKDF2-SHA256 with per-user random salt. API returns a JWT whose role, enabled state and auth version are checked against the database on each authenticated user request. Web stores it in sessionStorage for the tab (not an HttpOnly cookie; XSS remains a threat). Agents and relays register using different shared enrollment credentials, receive unique secrets, and authenticate by per-node headers. Redirects are disabled on node HTTP clients. TLS, trusted proxy boundaries and host restrictions are deployment responsibilities.

Remote commands pass through role and target validation, persist in PostgreSQL, are leased by polling nodes, include a dispatch token, carry progress/result and use retry policies. Some dangerous actions are not automatically repeated after ambiguous execution. At-most-once recovery is not a universal exactly-once guarantee. The relay target IP, MAC, broadcast and kind derive from registered data, not caller override. Device ownership/authorization remains the operator's responsibility.

Notifications store encrypted credentials using an external AES-GCM master key, use a durable outbox and can be retried. Webhook target policy blocks known private targets by default; use restrictive egress and inspect configuration. The server is single-organization, supports site grouping, and is not tenant-isolated SaaS. Sites do not restrict per-user data access.

### API families
User endpoints: `/api/auth/login`, `/api/dashboard`, `/api/users`, `/api/sites`, `/api/relays`, `/api/devices`, `/api/commands`, `/api/alert-rules`, `/api/automations`, `/api/software`, `/api/updates`, `/api/assets`, `/api/audit`, `/api/system`. Node endpoints start `/api/agent/` and `/api/relay/`. Health: `/health/live`, `/health/ready`. The API source is authoritative for exact path, verb, DTO and authorization; no OpenAPI spec is advertised yet.

### Storage lifecycle
Migrations are versioned and guarded; partial unsupported schema fails closed instead of being destructively recreated. Metrics, snapshots, changes, commands and audit records have configurable retention. See [migration reference](DATABASE_MIGRATIONS.md), [notifications](NOTIFICATIONS.md), [operations](OPERATIONS.md).
