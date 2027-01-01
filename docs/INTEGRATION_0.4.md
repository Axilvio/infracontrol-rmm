> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# Интеграция InfraControl 0.5.9 с CompanyMonitor 0.4.0

0.5.9 — самостоятельная InfraControl/NMS ветка. При переносе в рабочий CompanyMonitor 0.4.0 нужно сохранить более зрелые существующие подсистемы 0.4.0:

- auth/RBAC/session revoke;
- software/driver package storage и deployments;
- staged Agent update + rollback;
- HelpDesk;
- approvals для опасных массовых операций;
- Secrets Vault;
- текущие PostgreSQL migrations и backup volumes.

## Что переносить из 0.5.9

1. Universal Device Registry и расширенный `DeviceKind`.
2. Site/Relay administration и `SiteCode` enrollment.
3. `PrinterStatus`, `NetworkInterface`, `NetworkLink`.
4. Relay discovery/SNMP/WOL/SSH workers и discovery safety limits.
5. Relay API: discovery/printer/interfaces/links/metrics/commands.
6. Network/Printer/Infrastructure Web pages и расширенный Dashboard.
7. Maintenance mode.
8. Network/device Alert и Automation triggers.
9. WOL configuration/bulk RMM improvements.
10. ClientAddressResolver trusted-proxy model.
11. ITAM improvements, если production-модель 0.4 ещё не покрывает эти поля.
12. Device/Asset soft archive lifecycle и соответствующие индексы.
13. Durable automation checkpoints/idempotency/late-commit overlap.
14. Multi-replica background-worker advisory leases.
15. Privileged-command result redaction и Agent inventory deterministic ordering.
16. Managed Agent/Relay update catalog, platform/version heartbeat и two-phase staged confirmation.
17. Update artifact validation, command-bound download и active-update uniqueness indexes.
18. Config export без auth/node secrets и backup SHA-256 sidecars.
19. Notification channels/bindings, transactional outbox, AES-GCM key management, Telegram/Webhook sender и Web Notifications.


## Notification subsystem 0.5.9

При merge перенесите `NotificationChannels`, `AlertNotificationBindings`, transactional `NotificationOutbox`, `NotificationWorker`, AES-GCM key management и Web Notifications. Для production EF chain создайте нормальную следующую migration вместо запуска standalone migration `015` напрямую. `NOTIFICATION_MASTER_KEY` должен находиться во внешнем secret store/окружении и резервироваться отдельно от PostgreSQL. Webhook network policy/SSRF guard и HMAC signing следует переносить вместе с sender, а не заменять обычным unrestricted `HttpClient`.

## База данных — критическое правило

Standalone 0.5.9 больше не использует `EnsureCreated()`. В нём есть собственный versioned `SchemaMigrator` для пустой/standalone DB и adoption полной standalone 0.5.1 schema.

**Не применять standalone `SchemaMigrator` к production DB CompanyMonitor 0.4.0.**

Для production merge:

1. взять актуальную последнюю EF migration рабочей 0.4.0;
2. добавить только необходимые новые entities/properties/indexes;
3. создать следующую EF migration штатным способом;
4. просмотреть migration SQL вручную;
5. прогнать upgrade на восстановленной копии production backup;
6. проверить Agent/Relay/API/Web acceptance matrix;
7. сделать свежий production backup;
8. применить migration в maintenance window.

Подробности standalone baseline: `DATABASE_MIGRATIONS.md`.

## Deployment

Standalone compose использует отдельную DB `company_monitor_infracontrol`, package и backup volumes. Не меняйте connection string standalone API на production 0.4 DB до завершения migration merge.

При merge также сохраните production rollout/rollback subsystem 0.4 вместо упрощённого standalone package orchestration, но перенесите из 0.5.9 command-bound download, two-phase Agent/Relay update trust, update catalog и request-size hardening. Production updater/rollback 0.4.0 при этом остаётся источником истины для существующего rollout-контура; standalone self-update нужно интегрировать, а не слепо заменять им production-механику.
