[Русская версия](API_REFERENCE.ru.md)

# API reference

This index is generated from the current minimal API route registrations. User endpoints under the /api group require JWT authorization; role policies below are the explicit endpoint policies. Additional checks (device ownership, privileged command/action classification, validation) remain in Program.cs and service classes. Node credentials are not user JWTs. No API payloads from a real deployment are included.

| HTTP | Route | Authentication / policy |
|---|---|---|
| GET | `/health/live` | health endpoint |
| GET | `/health/ready` | health endpoint |
| GET | `/health` | health endpoint |
| POST | `/api/auth/login` | username/password, login rate limit |
| GET | `/api/dashboard` | JWT · authenticated user; see handler |
| GET | `/api/users` | JWT · Administrator |
| POST | `/api/users` | JWT · Administrator |
| PUT | `/api/users/{id:guid}` | JWT · Administrator |
| GET | `/api/system/status` | JWT · Administrator |
| GET | `/api/system/config-export` | JWT · Administrator |
| GET | `/api/sites` | JWT · authenticated user; see handler |
| POST | `/api/sites` | JWT · Administrator |
| PUT | `/api/sites/{id:guid}` | JWT · Administrator |
| DELETE | `/api/sites/{id:guid}` | JWT · Administrator |
| GET | `/api/relays` | JWT · authenticated user; see handler |
| PUT | `/api/relays/{id:guid}` | JWT · Administrator |
| DELETE | `/api/relays/{id:guid}` | JWT · Administrator |
| GET | `/api/devices` | JWT · authenticated user; see handler |
| GET | `/api/devices/{id:guid}` | JWT · authenticated user; see handler |
| PUT | `/api/devices/{id:guid}` | JWT · Operator |
| POST | `/api/devices/maintenance/bulk` | JWT · Operator |
| POST | `/api/devices/{id:guid}/archive` | JWT · Administrator |
| POST | `/api/devices/{id:guid}/restore` | JWT · Administrator |
| GET | `/api/devices/{id:guid}/metrics/history` | JWT · authenticated user; see handler |
| POST | `/api/devices/{id:guid}/commands` | JWT · Operator |
| POST | `/api/commands/bulk` | JWT · Operator |
| GET | `/api/commands/{id:guid}` | JWT · authenticated user; see handler |
| POST | `/api/commands/{id:guid}/cancel` | JWT · Operator |
| GET | `/api/devices/{id:guid}/rdp` | JWT · authenticated user; see handler |
| GET | `/api/alerts` | JWT · authenticated user; see handler |
| GET | `/api/alert-rules` | JWT · authenticated user; see handler |
| POST | `/api/alert-rules` | JWT · Operator |
| PUT | `/api/alert-rules/{id:guid}` | JWT · Operator |
| POST | `/api/alerts/{id:guid}/ack` | JWT · Operator |
| DELETE | `/api/alert-rules/{id:guid}` | JWT · Administrator |
| GET | `/api/notification-channels` | JWT · Administrator |
| POST | `/api/notification-channels` | JWT · Administrator |
| PUT | `/api/notification-channels/{id:guid}` | JWT · Administrator |
| POST | `/api/notification-channels/rekey` | JWT · Administrator |
| DELETE | `/api/notification-channels/{id:guid}` | JWT · Administrator |
| POST | `/api/notification-channels/{id:guid}/test` | JWT · Administrator |
| GET | `/api/alert-rules/{id:guid}/notifications` | JWT · Administrator |
| PUT | `/api/alert-rules/{id:guid}/notifications` | JWT · Administrator |
| GET | `/api/notifications/deliveries` | JWT · Administrator |
| POST | `/api/notifications/deliveries/{id:guid}/retry` | JWT · Administrator |
| GET | `/api/automations` | JWT · authenticated user; see handler |
| POST | `/api/automations` | JWT · Operator |
| PUT | `/api/automations/{id:guid}` | JWT · Operator |
| DELETE | `/api/automations/{id:guid}` | JWT · Administrator |
| GET | `/api/automation-runs` | JWT · authenticated user; see handler |
| GET | `/api/updates/packages` | JWT · Administrator |
| GET | `/api/updates/status` | JWT · Administrator |
| POST | `/api/updates/packages` | JWT · Administrator |
| POST | `/api/updates/deploy` | JWT · Administrator |
| DELETE | `/api/updates/packages/{id:guid}` | JWT · Administrator |
| GET | `/api/software/packages` | JWT · authenticated user; see handler |
| POST | `/api/software/packages` | JWT · Administrator |
| POST | `/api/software/deploy` | JWT · Administrator |
| DELETE | `/api/software/packages/{id:guid}` | JWT · Administrator |
| GET | `/api/assets` | JWT · authenticated user; see handler |
| POST | `/api/assets` | JWT · Operator |
| PUT | `/api/assets/{id:guid}` | JWT · Operator |
| POST | `/api/assets/{id:guid}/archive` | JWT · Administrator |
| POST | `/api/assets/{id:guid}/restore` | JWT · Administrator |
| DELETE | `/api/assets/{id:guid}` | JWT · Administrator |
| GET | `/api/network/topology` | JWT · authenticated user; see handler |
| GET | `/api/printers` | JWT · authenticated user; see handler |
| GET | `/api/audit` | JWT · authenticated user; see handler |
| GET | `/api/reports/devices.csv` | JWT · authenticated user; see handler |
| GET | `/api/reports/assets.csv` | JWT · authenticated user; see handler |
| POST | `/api/agent/enroll` | distinct bootstrap token, enrollment rate limit |
| POST | `/api/relay/enroll` | distinct bootstrap token, enrollment rate limit |
| POST | `/api/agent/{agentId}/heartbeat` | per-agent credential + endpoint checks |
| POST | `/api/agent/{agentId}/snapshot` | per-agent credential + endpoint checks |
| GET | `/api/agent/{agentId}/packages/{packageId:guid}` | per-agent credential + endpoint checks |
| GET | `/api/agent/{agentId}/updates/{packageId:guid}` | per-agent credential + endpoint checks |
| GET | `/api/agent/{agentId}/commands` | per-agent credential + endpoint checks |
| POST | `/api/agent/{agentId}/commands/{commandId:guid}/heartbeat` | per-agent credential + endpoint checks |
| POST | `/api/agent/{agentId}/commands/{commandId:guid}/staged` | per-agent credential + endpoint checks |
| POST | `/api/agent/{agentId}/commands/result` | per-agent credential + endpoint checks |
| POST | `/api/relay/{relayId:guid}/heartbeat` | per-relay credential + endpoint checks |
| GET | `/api/relay/{relayId:guid}/devices` | per-relay credential + endpoint checks |
| GET | `/api/relay/{relayId:guid}/updates/{packageId:guid}` | per-relay credential + endpoint checks |
| GET | `/api/relay/{relayId:guid}/commands` | per-relay credential + endpoint checks |
| POST | `/api/relay/{relayId:guid}/commands/{commandId:guid}/heartbeat` | per-relay credential + endpoint checks |
| POST | `/api/relay/{relayId:guid}/commands/{commandId:guid}/staged` | per-relay credential + endpoint checks |
| POST | `/api/relay/{relayId:guid}/commands/result` | per-relay credential + endpoint checks |
| POST | `/api/relay/{relayId:guid}/discovery` | per-relay credential + endpoint checks |
| POST | `/api/relay/{relayId:guid}/presence` | per-relay credential + endpoint checks |
| POST | `/api/relay/{relayId:guid}/printer` | per-relay credential + endpoint checks |
| POST | `/api/relay/{relayId:guid}/metrics` | per-relay credential + endpoint checks |
| POST | `/api/relay/{relayId:guid}/links` | per-relay credential + endpoint checks |
| POST | `/api/relay/{relayId:guid}/interfaces` | per-relay credential + endpoint checks |

## Contracts and errors

DTOs are declared in src/Server/CompanyMonitor.InfraControl.Api/Models/Entities.cs and at the bottom of Program.cs. Commands are classified by Services/CommandCatalog.cs; authorization and input checks also happen inside handlers. Typical responses: 200 success, 201 creation, 202 queued, 204 no content, 400 malformed input, 401 missing/invalid authentication, 403 insufficient authorization, 404 missing resource, 409 conflict, 410 archived node, 413 request too large, 422 invalid lifecycle result, 503 readiness failure. Not every endpoint uses every status.

For a local disposable API, obtain a token using /api/auth/login and use an Authorization: Bearer header for user routes. Keep all credentials in local protected shell variables; never use examples as credentials or include tokens in issue reports. See scripts/smoke-api.py for the tested synthetic contract.
