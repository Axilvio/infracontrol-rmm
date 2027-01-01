[Русская версия](SECURITY.ru.md)

# Security model — InfraControl 0.5.9

- Web operator traffic: HTTPS + JWT; API validates issuer, audience, signature, lifetime and a 30-second clock skew.
- On every authenticated request JWT is checked against current `Enabled`, `Role`, `AuthVersion`; disabling a user or changing their role/password immediately invalidates previously issued tokens.
- Agent and Relay use **separate** bootstrap credentials (`AGENT_ENROLLMENT_TOKEN` / `RELAY_ENROLLMENT_TOKEN`) only for enrollment/re-enrollment; ordinary polling/commands use a unique secret for the particular node.
- Windows Agent: bootstrap and per-device identity use DPAPI LocalMachine in separate files; installer removes plaintext bootstrap token from deployed `appsettings.json`.
- Windows Relay: bootstrap token, SNMP community and Relay identity use DPAPI LocalMachine; state writes are atomic.
- Linux Relay: bootstrap credential, SNMP community and state live outside public config with owner-only `0600`; systemd service is restricted by `NoNewPrivileges`, `ProtectSystem`, `ProtectHome`, `PrivateTmp`.
- Rotation/transfer of existing managed Agent requires preserved `ExistingAgentId + current AgentSecret`; bootstrap token + MAC/hostname are insufficient. Initial installation may still adopt a discovered Device without Agent identity.
- Rotation/transfer of existing Relay requires preserved `RelayId + current RelaySecret`; after proof, deliberate Site/Name changes are allowed. A bootstrap token + known Relay ID/name cannot hijack existing identity. Disabled Relay cannot re-enroll until explicitly enabled by an administrator.
- Agent/Relay do not delete the protected old identity before successful re-enrollment; per-node proof survives temporary API unavailability/service restarts.
- Agent/Relay require HTTPS by default. `AllowInsecureHttp=true` is only for isolated lab testing.
- Central API/Web Compose ports are published only on host loopback; external access must use an HTTPS reverse proxy.
- `X-Real-IP` / `X-Forwarded-For` are accepted only from a peer in `Proxy:TrustedProxyCidrs`; rate limiting and Audit use the same resolver.
- Do not expose WinRM, SMB, RDP, SSH or SNMP merely for InfraControl.
- Remote commands pass server-side allowlist/RBAC. Queue lease is acquired atomically, each delivery has a separate `DispatchToken`, long execution extends lease by heartbeat, stale result from an earlier attempt cannot close a new one. Explicit lease loss cancels local execution. Potentially dangerous at-most-once commands are not requeued after unknown results.
- Privileged PowerShell/CMD/SSH/deployment arguments/results are redacted for `IT Engineer`; cancelling queued privileged commands also requires `Administrator`.
- Software package downloads are bound to a specific `device/agent + packageId + commandId + dispatchToken`; Agent checks SHA-256.
- Managed self-update downloads are bound to a particular `Agent/Relay + packageId + commandId + dispatchToken`; SHA-256 is checked before extraction. ZIP limit 512 MiB compressed / 1 GiB expanded; traversal, `appsettings*.json`, Relay identity/bootstrap/SNMP/known-host state are prohibited and executable at archive root is required.
- Self-update uses staged two-phase confirmation: server marks command Running, external updater performs replacement/rollback and writes apply-status marker; after restart Agent/Relay first sends heartbeat with the actually running version and extends staged lease until stability marker arrives. API marks Succeeded only if heartbeat matches target version. Update recovery window is three hours; lost staged/final HTTP response and normal restart do not cause false success/premature recovery.
- PostgreSQL partial unique indexes + advisory transaction lock permit one active self-update command per Agent/Relay. Update commands remain at-most-once with no auto-requeue.
- SNMP write is not implemented: devices are queried read-only. SNMPv2c community is stored outside plaintext appsettings (DPAPI on Windows Relay / `0600` credential file on Linux); use a management VLAN/VPN for untrusted networks.
- Relay SSH uses `BatchMode`, server-side key mapping and `StrictHostKeyChecking=accept-new`; Web commands cannot supply arbitrary private key paths.
- Audit records operator, action, object and validated client IP.
- Soft archive is a separate admin state: only `Administrator` can archive/restore; archive cancels active commands, closes incidents and blocks ordinary Agent ingest/new dispatch, but preserves forensic/history data. Enrollment/discovery cannot automatically claim archived identity.
- Startup rejects placeholder/short JWT, enrollment, admin and PostgreSQL credentials.

A future production hardening layer includes per-site enrollment credentials (tokens currently separated by trust domain, not Site) and mTLS Agent/Relay certificates. These are not claimed as implemented in standalone 0.5.9.

## Maintenance and incident integrity — 0.5.7

Maintenance suppresses monitoring reactions, not authorization. Entry/exit requires `Operator`; archive remains `Administrator`-only. Timed maintenance ends automatically through singleton PresenceWorker. Open incidents close transactionally on entering maintenance, actor/reason/time are preserved in Audit. Acknowledgement preserves initial `AcknowledgedBy/AcknowledgedAt` and repeated ACK cannot overwrite them.

Disabling Office Relay is an administrative lifecycle operation: outstanding Relay commands are cancelled in the same transaction so a disabled executor cannot leave permanently leased/queued tasks.

## Notification credentials and outbound webhook — 0.5.9

Notification channel credentials are encrypted with AES-256-GCM using `NOTIFICATION_MASTER_KEY` not stored in PostgreSQL. API does not return `SecretConfigEncrypted`, bot tokens, bearer/HMAC secrets or include them in config export. Planned rotation supports temporary `NOTIFICATION_PREVIOUS_MASTER_KEY` and transactional rekey. DB backup without master key cannot restore notification credentials.

Generic Webhook requires HTTPS. Redirects disabled. `SocketsHttpHandler.ConnectCallback` resolves DNS before connection and blocks loopback, link-local, RFC1918, CGNAT, IPv6 ULA, multicast/unspecified and IPv4-mapped variants of local addresses by default. Private targets require explicit `ALLOW_PRIVATE_NOTIFICATION_TARGETS=true`. Custom webhook headers cannot override authorization, proxy, framing/hop-by-hop or `X-InfraControl-*` security headers.

A webhook can use separate HMAC secret. `X-InfraControl-Signature` contains HMAC-SHA256 of the exact UTF-8 bytes of JSON body. Transactional-outbox delivery is at-least-once, so consumer must deduplicate via stable `X-InfraControl-Event-Id`. See [notifications](NOTIFICATIONS.md).

## Update trust and first-upgrade — 0.5.8

Update catalog requires Administrator. Artifact hash protects against corruption/tampering in storage relative to recorded server metadata; TLS and per-node command-bound authorization protect delivery. This is **not a separate offline code-signing PKI**: an independent supply-chain trust root would require pinned signing public keys in Agent/Relay and detached artifact signatures. 0.5.9 does not claim that PKI.

Manual installers do not overwrite existing Site/Subnet values with defaults and reuse existing DPAPI/root-only bootstrap/SNMP credential files. First 0.5.7 → 0.5.8 transition uses a rollback copy, stops service before clean replacement; old tree/unit/service are restored on failure. Update ZIP must not contain runtime appsettings or identity/trust files. Administrator config export additionally redacts privileged automation arguments to avoid arbitrary PowerShell/CMD/SSH script appearing in non-secret export.
