[Русская версия](DATABASE_MIGRATIONS.ru.md)

# Database schema updates — InfraControl 0.5.9

## Standalone InfraControl

The API does not use `EnsureCreated()` to update an existing schema. Standalone uses its own forward-only `InfraSchemaMigrations` history.

Original baseline:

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

`20260820_011_TimedMaintenance_0_5_7` adds `MaintenanceStartedAt`, `MaintenanceUntil`, `MaintenanceReason`, `MaintenanceBy` fields and the `IX_Devices_MaintenanceUntil` index to `Devices`.

`20260820_012_AlertAcknowledgement_0_5_7` adds `AlertIncidents.AcknowledgedAt/AcknowledgedBy`.

### 0.5.8 managed node updates

`20260820_013_NodeUpdatePackages_0_5_8` adds `Relays.Platform`, `Devices.AgentPlatform`, the `NodeUpdatePackages` table, unique `(Target, Platform, Version)`, and `CreatedAt` index.

`20260820_014_ActiveNodeUpdateUniqueness_0_5_8` adds partial unique indexes: one unfinished `UpdateAgent` per `DeviceId` and one unfinished `UpdateRelay` per `RelayId`.

The baseline `ExpectedTables` deliberately excludes `NodeUpdatePackages` and notification tables: the old standalone schema is first adopted via baseline/history, and new objects appear only via forward migrations.

### 0.5.9 external notifications

`20260820_015_NotificationOutbox_0_5_9` creates:

- `NotificationChannels`;
- `AlertNotificationBindings`;
- `NotificationOutbox`;
- unique `(AlertRuleId, NotificationChannelId)`;
- unique `NotificationOutbox.DedupKey`;
- `State + NextAttemptAt` and `CreatedAt` indexes for delivery/retention.

Post-migration validation separately requires these tables/indexes. They are excluded from the pre-adoption baseline fingerprint so the 0.5.8 → 0.5.9 upgrade is not blocked before migration `015`.

## New empty DB

With `Database:AutoMigrate=true`:

1. Verify the InfraControl schema is truly empty.
2. Create current EF model schema via `GenerateCreateScript()`.
3. Create `InfraSchemaMigrations`.
4. Record baseline 0.5.2.
5. Apply forward migrations to 0.5.9 idempotently; for fresh schema most `ADD ... IF NOT EXISTS`/`CREATE ... IF NOT EXISTS` are no-ops, but migration history remains complete.

### Full standalone schema 0.5.1/0.5.2

If all baseline tables exist and `AutoMigrate=true`, existing data is not recreated. Before the baseline marker the API verifies a structural fingerprint of mandatory 0.5.2 columns; table-name matching is not sufficient. Once validated, all forward migrations to 0.5.9 are applied in order.

### What migration chain to 0.5.9 adds

- `RemoteCommands.DispatchToken`;
- `AutomationRuns.TriggerKey`;
- `AutomationCheckpoints`;
- unique automation idempotency index;
- partial unique index for a single active AlertIncident per `AlertRuleId + DeviceId`;
- time indexes for retention/event scans;
- `AlertRules.SiteId` and `SiteId + Enabled` index;
- `Users.AuthVersion` for immediate user JWT revocation;
- operational indexes for Relay/device command leasing/recovery and alert history;
- `Devices.ArchivedAt` / `Devices.ArchivedBy` and `IX_Devices_ArchivedAt` for device soft archive 0.5.5.
- `Assets.ArchivedAt` / `Assets.ArchivedBy` and `IX_Assets_ArchivedAt` for ITAM soft archive 0.5.6.
- `Devices.MaintenanceStartedAt/MaintenanceUntil/MaintenanceReason/MaintenanceBy` and `IX_Devices_MaintenanceUntil` for timed maintenance 0.5.7.
- `AlertIncidents.AcknowledgedAt/AcknowledgedBy` for traceable acknowledgement 0.5.7.
- `Relays.Platform`, `Devices.AgentPlatform`, `NodeUpdatePackages` and update catalog indexes for managed self-update 0.5.8.
- partial unique active-update indexes for `UpdateAgent` / `UpdateRelay` 0.5.8.
- `NotificationChannels`, `AlertNotificationBindings`, `NotificationOutbox` and dedup/due-delivery indexes for external notifications 0.5.9.

Before creating the unique active-alert index, migration closes historical unresolved incident duplicates, leaving the earliest incident open.

### Partial/corrupted baseline schema

If only some required baseline tables exist **or** all tables exist but required baseline columns are missing, API aborts startup. Automatic destructive repair is deliberately not performed.

### Controlled production startup

After successful migrations set:

```text
Database__AutoMigrate=false
```

In this mode startup/readiness require already-current migration history and do not apply schema changes.

## Before updating standalone 0.5.2–0.5.8 → 0.5.9

1. Stop API/worker replicas.
2. Create a `pg_dump` and package volume backup.
3. Update the application.
4. Start once with `Database__AutoMigrate=true`.
5. Check `/health/ready`.
6. Check `InfraSchemaMigrations`.
7. If policy requires controlled schema changes, return `AutoMigrate=false` and restart API.

## CompanyMonitor 0.4.0 production DB

Standalone `SchemaMigrator` **does not replace the existing EF migration chain of CompanyMonitor 0.4.0**.

When integrating InfraControl with an operational CompanyMonitor:

1. Preserve production `DbContext` and all 0.4.x EF migrations.
2. Port 0.5.9 entities/columns/indexes into the production model.
3. Create the next ordinary EF migration above the last production migration.
4. Review generated SQL on a restored database copy.
5. Create a backup.
6. Apply migration to production only after acceptance.

Do not point standalone 0.5.9 SchemaMigrator at a production 0.4.0 DB.
