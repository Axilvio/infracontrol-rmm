[English version](DATABASE_MIGRATIONS.md)

# Обновление схемы БД — InfraControl 0.5.9

## Standalone InfraControl

API не использует `EnsureCreated()` для обновления существующей схемы. Standalone-ветка использует собственную forward-only историю `InfraSchemaMigrations`.

Исходный baseline:

```text
20260820_001_Baseline_0_5_2
```

Forward migrations 0.5.3–0.5.9:

```text
20260820_002_CommandLeaseToken_0_5_3
20260820_003_AutomationDurability_0_5_3
20260820_004_AlertIntegrity_0_5_3
20260820_005_TimeIndexes_0_5_3
20260820_006_AlertSiteScope_0_5_3
20260820_007_UserAuthVersion_0_5_3
20260820_008_OperationalIndexes_0_5_4
20260820_009_DeviceArchive_0_5_5
20260820_010_AssetArchive_0_5_6
20260820_011_TimedMaintenance_0_5_7
20260820_012_AlertAcknowledgement_0_5_7
20260820_013_NodeUpdatePackages_0_5_8
20260820_014_ActiveNodeUpdateUniqueness_0_5_8
20260820_015_NotificationOutbox_0_5_9
```

### 0.5.7 maintenance / acknowledgement

`20260820_011_TimedMaintenance_0_5_7` добавляет в `Devices` поля `MaintenanceStartedAt`, `MaintenanceUntil`, `MaintenanceReason`, `MaintenanceBy` и индекс `IX_Devices_MaintenanceUntil`.

`20260820_012_AlertAcknowledgement_0_5_7` добавляет `AlertIncidents.AcknowledgedAt/AcknowledgedBy`.

### 0.5.8 managed node updates

`20260820_013_NodeUpdatePackages_0_5_8` добавляет `Relays.Platform`, `Devices.AgentPlatform`, таблицу `NodeUpdatePackages`, unique `(Target, Platform, Version)` и индекс `CreatedAt`.

`20260820_014_ActiveNodeUpdateUniqueness_0_5_8` добавляет partial unique indexes: один незавершённый `UpdateAgent` на `DeviceId` и один незавершённый `UpdateRelay` на `RelayId`.

`ExpectedTables` baseline намеренно не содержит `NodeUpdatePackages` или notification-таблицы: существующая старая standalone schema сначала принимается по baseline/history, после чего новые объекты появляются только через forward migrations.

### 0.5.9 external notifications

`20260820_015_NotificationOutbox_0_5_9` создаёт:

- `NotificationChannels`;
- `AlertNotificationBindings`;
- `NotificationOutbox`;
- unique `(AlertRuleId, NotificationChannelId)`;
- unique `NotificationOutbox.DedupKey`;
- индексы `State + NextAttemptAt` и `CreatedAt` для delivery/retention.

Schema validation после migration отдельно требует эти таблицы/индексы. Они не входят в pre-adoption baseline fingerprint, поэтому upgrade 0.5.8 → 0.5.9 не блокируется до применения migration `015`.

## Новая пустая БД

При `Database:AutoMigrate=true`:

1. проверяется, что InfraControl schema действительно пустая;
2. current EF model schema создаётся через `GenerateCreateScript()`;
3. создаётся `InfraSchemaMigrations`;
4. регистрируется baseline 0.5.2;
5. forward migrations до 0.5.9 выполняются идемпотентно; для fresh schema большинство `ADD ... IF NOT EXISTS`/`CREATE ... IF NOT EXISTS` становятся no-op, но migration history остаётся полной.

### Полная standalone schema 0.5.1/0.5.2

Если все baseline-таблицы присутствуют и `AutoMigrate=true`, существующие данные не пересоздаются. Перед baseline marker API проверяет structural fingerprint обязательных колонок 0.5.2; совпадения только по именам таблиц недостаточно. После успешной проверки последовательно применяются все forward migrations до 0.5.9.

### Что добавляет migration chain до 0.5.9

- `RemoteCommands.DispatchToken`;
- `AutomationRuns.TriggerKey`;
- `AutomationCheckpoints`;
- unique automation idempotency index;
- partial unique index одного active AlertIncident на `AlertRuleId + DeviceId`;
- time indexes для retention/event scans;
- `AlertRules.SiteId` и index `SiteId + Enabled`;
- `Users.AuthVersion` для немедленного отзыва пользовательских JWT;
- operational indexes для Relay/device command leasing/recovery и alert history;
- `Devices.ArchivedAt` / `Devices.ArchivedBy` и `IX_Devices_ArchivedAt` для soft archive устройств 0.5.5.
- `Assets.ArchivedAt` / `Assets.ArchivedBy` и `IX_Assets_ArchivedAt` для soft archive ITAM 0.5.6.
- `Devices.MaintenanceStartedAt/MaintenanceUntil/MaintenanceReason/MaintenanceBy` и `IX_Devices_MaintenanceUntil` для timed Maintenance 0.5.7.
- `AlertIncidents.AcknowledgedAt/AcknowledgedBy` для трассируемого acknowledgement 0.5.7.
- `Relays.Platform`, `Devices.AgentPlatform`, `NodeUpdatePackages` и update catalog indexes для managed self-update 0.5.8.
- partial unique active-update indexes для `UpdateAgent` / `UpdateRelay` 0.5.8.
- `NotificationChannels`, `AlertNotificationBindings`, `NotificationOutbox` и индексы dedup/due-delivery для внешних уведомлений 0.5.9.

Перед созданием unique active-alert index migration закрывает исторические дубли unresolved incidents, оставляя самый ранний incident открытым.

### Частичная/повреждённая baseline schema

Если присутствует только часть обязательных baseline-таблиц **или** таблицы присутствуют, но не хватает обязательных baseline-колонок, API прекращает запуск. Автоматический destructive repair намеренно не выполняется.

### Controlled production startup

После успешного применения всех migrations можно установить:

```text
Database__AutoMigrate=false
```

В этом режиме startup/readiness требуют уже полностью актуальную migration history и не применяют изменения схемы.

## Перед обновлением standalone 0.5.2–0.5.8 → 0.5.9

1. остановить API/worker replicas;
2. создать `pg_dump` и backup package volume;
3. обновить приложение;
4. первый запуск выполнить с `Database__AutoMigrate=true`;
5. проверить `/health/ready`;
6. проверить таблицу `InfraSchemaMigrations`;
7. при политике controlled schema changes вернуть `AutoMigrate=false` и перезапустить API.

## CompanyMonitor 0.4.0 production DB

Standalone `SchemaMigrator` **не является заменой существующей EF migration chain CompanyMonitor 0.4.0**.

При слиянии InfraControl с рабочим CompanyMonitor:

1. сохранить production `DbContext` и все EF migrations 0.4.x;
2. перенести entities/columns/indexes 0.5.9 в production model;
3. создать следующую нормальную EF migration поверх последней production migration;
4. проверить generated SQL на восстановленной копии production DB;
5. выполнить backup;
6. только после acceptance применить migration к production.

Не направляйте standalone 0.5.9 SchemaMigrator на production DB 0.4.0.
