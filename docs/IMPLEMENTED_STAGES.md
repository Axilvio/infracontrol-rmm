> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# Реализованные этапы — InfraControl 0.5.9

| Этап | Реализация |
|---|---|
| 1. External Server + Agent + Relay | ASP.NET Core API, React Web, PostgreSQL, Windows Agent, Windows/Linux Relay, outbound HTTPS model, Sites/Relay administration |
| 2. ПК / inventory / metrics / history | heartbeat, snapshots, SHA-256 dedup, normalized JSON diff, CPU/RAM/disk metrics, 6h–7d history graphs/downsampling, expanded Windows hardware/software/security inventory |
| 3. WOL + remote commands | Relay WOL per broadcast domain, ConfigureWakeOnLan, restart/shutdown/lock/PowerShell/CMD/services/process/Defender/Update/Ping, bulk operations |
| 4. SNMP printers | Printer-MIB page counter + indexed supplies/toner incl. CMYK + standard printer status/error decoding |
| 5. switches/routers | SNMP sysDescr/sysName, IF-MIB state/speed/64-bit counters/MAC |
| 6. network discovery | CIDR ICMP/TCP/SNMP + ARP/MAC + reverse DNS + classification, max-host/concurrency guard, Site-scoped dedup, separate fast ICMP/TCP reachability poll |
| 7. automatic topology | LLDP polling, fresh NetworkLink API, SVG connection lines, stale-link ageing |
| 8. Linux/server monitoring | SSH-key CPU/RAM/root filesystem metrics; Windows Server detection through Agent |
| 9. alerts | threshold/offline rules, duration/severity, Site scoping, incident lifecycle + acknowledgement actor/time, Telegram/HTTPS Webhook notification routing, transactional outbox/retry/dead-letter, batch evaluation, unique active-incident guard, CRUD/toggle |
| 10. automation/remediation | offline/online/alert/metric/inventory/schedule triggers → validated command actions, Site filters, persisted checkpoints/cursors, 15-minute late-commit overlap, idempotency key, paged event consumption, per-rule fault isolation |
| 11. software deployment | MSI/EXE package catalog, 2 GiB upload path, SHA-256, command-bound authenticated download, target validation, package delete guard |
| 12. RMM | unified Device card, commands, history, network interfaces, latest snapshot, timed/indefinite Maintenance, reversible soft archive/restore, bulk management, process/service lists and controls, Admin-only shell console, staged Agent/Relay self-update with rollback |
| 13. ITAM | Asset CRUD, unique Device link, inventory number, department, owner, room, lifecycle, purchase/warranty, metadata, soft archive/restore, active/archive CSV, Audit |
| 14. reports/analytics | Dashboard incl. archived + maintenance counts, site/relay health, inventory changes, current + historical metrics, active/archive CSV exports, Audit |

## Дополнительный production-контур 0.5.6

- versioned standalone DB baseline вместо `EnsureCreated`;
- liveness/readiness endpoints;
- trusted reverse-proxy CIDR validation;
- Site-aware Agent enrollment;
- Administrator user/Site/Relay management;
- DPAPI Agent/Relay identities on Windows;
- atomic command leasing + per-dispatch token, retry-safe versus at-most-once recovery;
- verified/atomic PostgreSQL and package backups;
- durable automation state and unique active-alert integrity;
- time-indexed retention for high-volume history;
- JWT issuer/audience validation;
- regression QA + cross-platform release verification scripts.
- long-running command lease heartbeat + stale-execution cancellation;
- separate Agent/Relay enrollment trust domains and ID + current per-node-secret authenticated rotation;
- protected SNMP credential storage on Windows/Linux Relay;
- structural DB baseline fingerprint before adoption;
- non-truncating batched Alert duration evaluation;
- indexed device soft archive preserving monitoring history while suppressing ingest/commands/alerts/automations;
- runtime version derived from assembly metadata and surfaced through health/Web.

- PostgreSQL advisory leases для singleton Presence/Alert/Automation/Retention/CommandRecovery cycles при нескольких API replicas;
- non-truncating paged AlertOpened/InventoryChanged automation с persisted overlap watermark;
- fail-fast Relay metrics/interfaces/links cardinality вместо silent truncation;
- RBAC-redaction privileged remote-command history/result;
- deterministic Agent inventory ordering для стабильного snapshot hash/diff;
- versioned ITAM soft-archive migration и lifecycle.

Ранее зафиксированные исключения CompanyMonitor backlog не возвращены: active-user/idle/lock history, Golden Configuration, TOTP/2FA и API tokens.

## Дополнительный production-контур 0.5.7

- timed/indefinite Maintenance с причиной, actor и auto-expiry;
- bulk Maintenance до 500 устройств;
- immediate + transactional incident suppression при старте Maintenance;
- transactional device archive command/incident cleanup;
- Relay-disable outstanding-command cancellation;
- Alert acknowledgement actor/time и active/history Web view;
- maintenance diagnostics на Dashboard/Infrastructure;
- migrations `011` / `012` с schema validation.

## Дополнительный production-контур 0.5.8

- managed Agent/Relay update artifact catalog (`Agent win-x64`, `Relay win-x64/linux-x64`);
- command-bound SHA-256 verified update download с отдельным 512 MiB artifact / ~576 MiB multipart limit;
- two-phase staged update + restarted heartbeat + lease refresh + apply-status marker + server-side target-version confirmation;
- 3-hour update recovery window и 135-minute software-install recovery;
- clean Windows Agent/Relay rollback и Linux systemd Relay rollback без смешивания старых/new assemblies;
- cleanup stage/apply/status/temp files после confirmation/stale lease;
- bounded rollback backup retention и client staging disk-space guard;
- одна active update-command на node через PostgreSQL partial unique indexes + cross-replica advisory deployment lock;
- prerelease-aware version ordering и controlled `409` при concurrent duplicate artifact upload;
- Site-scoped Web rollout только для `Outdated` nodes; disabled Relay исключаются;
- backwards-compatible Relay heartbeat для 0.5.7 → 0.5.8 rolling transition;
- transactional first-upgrade installers: backup → stop service → clean replacement → rollback; Site/Subnets и protected credentials сохраняются;
- Administrator config export без node/user secrets и с redaction privileged automation arguments;
- SHA-256 sidecars для PostgreSQL/package backups;
- отдельный `qa-update-protocol.py`, встроенный в release verification scripts;
- migrations `013` / `014` с schema validation.
## Дополнительный production-контур 0.5.9

- Telegram Bot API и generic HTTPS Webhook notification channels;
- per-alert-rule routing для open/resolve events;
- transactional `NotificationOutbox` и cross-replica singleton delivery worker;
- bounded retry/backoff + DeadLetter/retry UI;
- AES-256-GCM channel credentials с current/previous-key rotation;
- SSRF-resistant webhook DNS/connect policy, redirects disabled и private-target opt-in;
- stable event id + optional HMAC-SHA256 webhook signature;
- redacted configuration export и notification delivery diagnostics;
- migration `015` + отдельный `qa-notification-protocol.py`.

