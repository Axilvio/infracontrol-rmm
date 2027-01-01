using System.Data.Common;
using CompanyMonitor.InfraControl.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace CompanyMonitor.InfraControl.Api.Services;

/// <summary>
/// Lightweight versioned schema migrator for the standalone InfraControl branch.
/// It can adopt the complete 0.5.1/0.5.2 schema, then applies explicit, idempotent
/// forward-only migrations. It never attempts to repair a partial schema destructively.
/// </summary>
public static class SchemaMigrator
{
    // Serializes schema adoption/migrations across concurrently starting API replicas.
    const long MigrationAdvisoryLock = 0x434D494E465241;
    public const string BaselineId = "20260820_001_Baseline_0_5_2";
    public const string CommandLeaseMigrationId = "20260820_002_CommandLeaseToken_0_5_3";
    public const string AutomationDurabilityMigrationId = "20260820_003_AutomationDurability_0_5_3";
    public const string AlertIntegrityMigrationId = "20260820_004_AlertIntegrity_0_5_3";
    public const string TimeIndexesMigrationId = "20260820_005_TimeIndexes_0_5_3";
    public const string AlertSiteScopeMigrationId = "20260820_006_AlertSiteScope_0_5_3";
    public const string UserAuthVersionMigrationId = "20260820_007_UserAuthVersion_0_5_3";
    public const string OperationalIndexesMigrationId = "20260820_008_OperationalIndexes_0_5_4";
    public const string DeviceArchiveMigrationId = "20260820_009_DeviceArchive_0_5_5";
    public const string AssetArchiveMigrationId = "20260820_010_AssetArchive_0_5_6";
    public const string TimedMaintenanceMigrationId = "20260820_011_TimedMaintenance_0_5_7";
    public const string AlertAcknowledgementMigrationId = "20260820_012_AlertAcknowledgement_0_5_7";
    public const string NodeUpdatePackagesMigrationId = "20260820_013_NodeUpdatePackages_0_5_8";
    public const string ActiveNodeUpdateUniquenessMigrationId = "20260820_014_ActiveNodeUpdateUniqueness_0_5_8";
    public const string NotificationOutboxMigrationId = "20260820_015_NotificationOutbox_0_5_9";

    static readonly string[] ExpectedTables =
    [
        "Users", "Sites", "Relays", "Devices", "DeviceSnapshots", "MetricSamples",
        "InventoryChanges", "RemoteCommands", "AlertRules", "AlertIncidents",
        "PrinterStatuses", "NetworkInterfaces", "NetworkLinks", "AutomationRules",
        "AutomationRuns", "SoftwarePackages", "Assets", "AuditEntries"
    ];

    // The baseline may only be adopted when the existing database really matches
    // the complete 0.5.2 standalone schema. Table names alone are not sufficient:
    // older/partial 0.5.x databases can have the same tables but incompatible columns.
    static readonly IReadOnlyDictionary<string,string[]> BaselineRequiredColumns = new Dictionary<string,string[]>(StringComparer.Ordinal)
    {
        ["Users"] = ["Id", "Username", "DisplayName", "Role", "PasswordHash", "Enabled", "CreatedAt"],
        ["Sites"] = ["Id", "Name", "Code", "Description", "CreatedAt"],
        ["Relays"] = ["Id", "SiteId", "Name", "SecretHash", "Version", "LastSeenAt", "CapabilitiesJson", "Enabled"],
        ["Devices"] = ["Id", "SiteId", "RelayId", "Kind", "Name", "Hostname", "IpAddress", "MacAddress", "Vendor", "Model", "SerialNumber", "OsName", "OsVersion", "AgentId", "AgentSecretHash", "AgentVersion", "State", "FirstSeenAt", "LastSeenAt", "LastInventoryAt", "LastMetricAt", "Managed", "WakeOnLanEnabled", "BroadcastAddress", "TagsJson", "MetadataJson"],
        ["DeviceSnapshots"] = ["Id", "DeviceId", "CapturedAt", "Hash", "PayloadJson"],
        ["MetricSamples"] = ["Id", "DeviceId", "Key", "Value", "Unit", "CapturedAt"],
        ["InventoryChanges"] = ["Id", "DeviceId", "DetectedAt", "Category", "Path", "OldValueJson", "NewValueJson", "Severity"],
        ["RemoteCommands"] = ["Id", "DeviceId", "RelayId", "Target", "Type", "ArgumentsJson", "State", "CreatedAt", "DispatchedAt", "DispatchAttempts", "CompletedAt", "RequestedBy", "ExitCode", "ResultText"],
        ["AlertRules"] = ["Id", "Name", "DeviceKind", "MetricKey", "Operator", "Threshold", "DurationSeconds", "Severity", "Enabled"],
        ["AlertIncidents"] = ["Id", "AlertRuleId", "DeviceId", "Severity", "Title", "Description", "OpenedAt", "ResolvedAt", "Acknowledged"],
        ["PrinterStatuses"] = ["DeviceId", "PageCount", "TonerBlackPercent", "TonerCyanPercent", "TonerMagentaPercent", "TonerYellowPercent", "SuppliesJson", "ErrorsJson", "UpdatedAt"],
        ["NetworkInterfaces"] = ["Id", "DeviceId", "IfIndex", "Name", "MacAddress", "IsUp", "SpeedBps", "InOctets", "OutOctets", "VlanId", "UpdatedAt"],
        ["NetworkLinks"] = ["Id", "LocalDeviceId", "LocalIfIndex", "RemoteDeviceId", "RemotePort", "Source", "LastSeenAt"],
        ["AutomationRules"] = ["Id", "Name", "TriggerKind", "TriggerJson", "ActionsJson", "Enabled", "CreatedAt"],
        ["AutomationRuns"] = ["Id", "AutomationRuleId", "DeviceId", "StartedAt", "FinishedAt", "Status", "LogJson"],
        ["SoftwarePackages"] = ["Id", "Name", "Version", "PackageType", "FileName", "Sha256", "SizeBytes", "StoragePath", "CreatedAt"],
        ["Assets"] = ["Id", "DeviceId", "InventoryNumber", "ResponsiblePerson", "Department", "Room", "LifecycleStatus", "PurchaseDate", "WarrantyUntil", "MetadataJson"],
        ["AuditEntries"] = ["Id", "At", "Actor", "Action", "TargetType", "TargetId", "DataJson", "IpAddress"]
    };

    static readonly MigrationStep[] ForwardMigrations =
    [
        new(CommandLeaseMigrationId, """
            ALTER TABLE "RemoteCommands"
              ADD COLUMN IF NOT EXISTS "DispatchToken" character varying(64) NULL;
            """),
        new(AutomationDurabilityMigrationId, """
            ALTER TABLE "AutomationRuns"
              ADD COLUMN IF NOT EXISTS "TriggerKey" character varying(320) NULL;
            CREATE TABLE IF NOT EXISTS "AutomationCheckpoints" (
              "Key" character varying(320) NOT NULL PRIMARY KEY,
              "ValueJson" text NOT NULL,
              "UpdatedAt" timestamp with time zone NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AutomationRuns_AutomationRuleId_TriggerKey"
              ON "AutomationRuns" ("AutomationRuleId", "TriggerKey");
            """),
        new(AlertIntegrityMigrationId, """
            WITH ranked AS (
              SELECT "Id", row_number() OVER (PARTITION BY "AlertRuleId", "DeviceId" ORDER BY "OpenedAt", "Id") AS rn
              FROM "AlertIncidents"
              WHERE "ResolvedAt" IS NULL
            )
            UPDATE "AlertIncidents" a
              SET "ResolvedAt" = CURRENT_TIMESTAMP
              FROM ranked r
              WHERE a."Id" = r."Id" AND r.rn > 1;
            CREATE UNIQUE INDEX IF NOT EXISTS "UX_AlertIncidents_Open_Rule_Device"
              ON "AlertIncidents" ("AlertRuleId", "DeviceId")
              WHERE "ResolvedAt" IS NULL;
            """),
        new(TimeIndexesMigrationId, """
            CREATE INDEX IF NOT EXISTS "IX_DeviceSnapshots_CapturedAt" ON "DeviceSnapshots" ("CapturedAt");
            CREATE INDEX IF NOT EXISTS "IX_MetricSamples_CapturedAt" ON "MetricSamples" ("CapturedAt");
            CREATE INDEX IF NOT EXISTS "IX_MetricSamples_Key_CapturedAt" ON "MetricSamples" ("Key", "CapturedAt");
            CREATE INDEX IF NOT EXISTS "IX_InventoryChanges_DetectedAt" ON "InventoryChanges" ("DetectedAt");
            CREATE INDEX IF NOT EXISTS "IX_RemoteCommands_CompletedAt" ON "RemoteCommands" ("CompletedAt");
            CREATE INDEX IF NOT EXISTS "IX_AlertIncidents_ResolvedAt" ON "AlertIncidents" ("ResolvedAt");
            CREATE INDEX IF NOT EXISTS "IX_NetworkLinks_LastSeenAt" ON "NetworkLinks" ("LastSeenAt");
            CREATE INDEX IF NOT EXISTS "IX_AutomationRuns_FinishedAt" ON "AutomationRuns" ("FinishedAt");
            CREATE INDEX IF NOT EXISTS "IX_AutomationCheckpoints_UpdatedAt" ON "AutomationCheckpoints" ("UpdatedAt");
            """),
        new(AlertSiteScopeMigrationId, """
            ALTER TABLE "AlertRules" ADD COLUMN IF NOT EXISTS "SiteId" uuid NULL;
            CREATE INDEX IF NOT EXISTS "IX_AlertRules_SiteId_Enabled" ON "AlertRules" ("SiteId", "Enabled");
            """),
        new(UserAuthVersionMigrationId, """
            ALTER TABLE "Users" ADD COLUMN IF NOT EXISTS "AuthVersion" integer NOT NULL DEFAULT 0;
            """),
        new(OperationalIndexesMigrationId, """
            CREATE INDEX IF NOT EXISTS "IX_Devices_RelayId" ON "Devices" ("RelayId");
            CREATE INDEX IF NOT EXISTS "IX_RemoteCommands_Target_DeviceId_State_CreatedAt" ON "RemoteCommands" ("Target", "DeviceId", "State", "CreatedAt");
            CREATE INDEX IF NOT EXISTS "IX_RemoteCommands_Target_RelayId_State_CreatedAt" ON "RemoteCommands" ("Target", "RelayId", "State", "CreatedAt");
            CREATE INDEX IF NOT EXISTS "IX_RemoteCommands_State_DispatchedAt" ON "RemoteCommands" ("State", "DispatchedAt");
            CREATE INDEX IF NOT EXISTS "IX_AlertIncidents_OpenedAt" ON "AlertIncidents" ("OpenedAt");
            """),
        new(DeviceArchiveMigrationId, """
            ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "ArchivedAt" timestamp with time zone NULL;
            ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "ArchivedBy" character varying(128) NULL;
            CREATE INDEX IF NOT EXISTS "IX_Devices_ArchivedAt" ON "Devices" ("ArchivedAt");
            """),
        new(AssetArchiveMigrationId, """
            ALTER TABLE "Assets" ADD COLUMN IF NOT EXISTS "ArchivedAt" timestamp with time zone NULL;
            ALTER TABLE "Assets" ADD COLUMN IF NOT EXISTS "ArchivedBy" character varying(128) NULL;
            CREATE INDEX IF NOT EXISTS "IX_Assets_ArchivedAt" ON "Assets" ("ArchivedAt");
            """),
        new(TimedMaintenanceMigrationId, """
            ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "MaintenanceStartedAt" timestamp with time zone NULL;
            ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "MaintenanceUntil" timestamp with time zone NULL;
            ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "MaintenanceReason" character varying(512) NULL;
            ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "MaintenanceBy" character varying(128) NULL;
            CREATE INDEX IF NOT EXISTS "IX_Devices_MaintenanceUntil" ON "Devices" ("MaintenanceUntil");
            """),
        new(AlertAcknowledgementMigrationId, """
            ALTER TABLE "AlertIncidents" ADD COLUMN IF NOT EXISTS "AcknowledgedAt" timestamp with time zone NULL;
            ALTER TABLE "AlertIncidents" ADD COLUMN IF NOT EXISTS "AcknowledgedBy" character varying(128) NULL;
            """),
        new(NodeUpdatePackagesMigrationId, """
            ALTER TABLE "Relays" ADD COLUMN IF NOT EXISTS "Platform" character varying(32) NOT NULL DEFAULT '';
            ALTER TABLE "Devices" ADD COLUMN IF NOT EXISTS "AgentPlatform" character varying(32) NULL;
            CREATE TABLE IF NOT EXISTS "NodeUpdatePackages" (
              "Id" uuid NOT NULL PRIMARY KEY,
              "Target" integer NOT NULL,
              "Platform" character varying(32) NOT NULL,
              "Version" character varying(64) NOT NULL,
              "FileName" character varying(260) NOT NULL,
              "Sha256" character varying(64) NOT NULL,
              "SizeBytes" bigint NOT NULL,
              "StoragePath" character varying(1024) NOT NULL,
              "CreatedBy" character varying(128) NOT NULL,
              "CreatedAt" timestamp with time zone NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_NodeUpdatePackages_Target_Platform_Version" ON "NodeUpdatePackages" ("Target", "Platform", "Version");
            CREATE INDEX IF NOT EXISTS "IX_NodeUpdatePackages_CreatedAt" ON "NodeUpdatePackages" ("CreatedAt");
            """),
        new(ActiveNodeUpdateUniquenessMigrationId, """
            CREATE UNIQUE INDEX IF NOT EXISTS "UX_RemoteCommands_Active_UpdateAgent_Device"
              ON "RemoteCommands" ("DeviceId")
              WHERE "CompletedAt" IS NULL AND "Type" = 'UpdateAgent';
            CREATE UNIQUE INDEX IF NOT EXISTS "UX_RemoteCommands_Active_UpdateRelay_Relay"
              ON "RemoteCommands" ("RelayId")
              WHERE "CompletedAt" IS NULL AND "Type" = 'UpdateRelay';
            """),
        new(NotificationOutboxMigrationId, """
            CREATE TABLE IF NOT EXISTS "NotificationChannels" (
              "Id" uuid NOT NULL PRIMARY KEY,
              "Name" character varying(200) NOT NULL,
              "Kind" integer NOT NULL,
              "Enabled" boolean NOT NULL,
              "SecretConfigEncrypted" text NOT NULL,
              "TargetHint" character varying(256) NOT NULL,
              "CreatedAt" timestamp with time zone NOT NULL,
              "UpdatedAt" timestamp with time zone NOT NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_NotificationChannels_Name" ON "NotificationChannels" ("Name");
            CREATE TABLE IF NOT EXISTS "AlertNotificationBindings" (
              "Id" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
              "AlertRuleId" uuid NOT NULL,
              "NotificationChannelId" uuid NOT NULL,
              "NotifyOnOpen" boolean NOT NULL,
              "NotifyOnResolve" boolean NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AlertNotificationBindings_AlertRuleId_NotificationChannelId" ON "AlertNotificationBindings" ("AlertRuleId", "NotificationChannelId");
            CREATE INDEX IF NOT EXISTS "IX_AlertNotificationBindings_NotificationChannelId" ON "AlertNotificationBindings" ("NotificationChannelId");
            CREATE TABLE IF NOT EXISTS "NotificationOutbox" (
              "Id" uuid NOT NULL PRIMARY KEY,
              "AlertIncidentId" uuid NOT NULL,
              "NotificationChannelId" uuid NOT NULL,
              "EventKind" integer NOT NULL,
              "DedupKey" character varying(256) NOT NULL,
              "PayloadJson" text NOT NULL,
              "State" integer NOT NULL,
              "Attempts" integer NOT NULL,
              "NextAttemptAt" timestamp with time zone NOT NULL,
              "CreatedAt" timestamp with time zone NOT NULL,
              "SentAt" timestamp with time zone NULL,
              "LastError" character varying(2000) NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_NotificationOutbox_DedupKey" ON "NotificationOutbox" ("DedupKey");
            CREATE INDEX IF NOT EXISTS "IX_NotificationOutbox_State_NextAttemptAt" ON "NotificationOutbox" ("State", "NextAttemptAt");
            CREATE INDEX IF NOT EXISTS "IX_NotificationOutbox_CreatedAt" ON "NotificationOutbox" ("CreatedAt");
            """)
    ];

    public static async Task ApplyAsync(AppDbContext db, bool autoMigrate, ILogger logger, CancellationToken ct = default)
    {
        await db.Database.OpenConnectionAsync(ct);
        await SetAdvisoryLock(db.Database.GetDbConnection(),true,ct);
        try
        {
            var present = new HashSet<string>(StringComparer.Ordinal);
            foreach (var table in ExpectedTables)
                if (await TableExists(db.Database.GetDbConnection(), table, ct)) present.Add(table);

            if (present.Count == 0)
            {
                if (!autoMigrate)
                    throw new InvalidOperationException("Database schema is empty and Database:AutoMigrate=false. Enable automatic migration for the first start.");

                logger.LogInformation("Creating InfraControl database schema at current application model");
                var createScript = db.Database.GenerateCreateScript();
                await db.Database.ExecuteSqlRawAsync(createScript, ct);
            }
            else if (present.Count != ExpectedTables.Length)
            {
                var missing = ExpectedTables.Where(x => !present.Contains(x));
                throw new InvalidOperationException($"Database schema is incomplete. Missing tables: {string.Join(", ", missing)}. Refusing automatic adoption to avoid data loss.");
            }

            if (!await TableExists(db.Database.GetDbConnection(), "InfraSchemaMigrations", ct))
            {
                if (!autoMigrate)
                    throw new InvalidOperationException($"Schema migration history is missing and Database:AutoMigrate=false. Enable it once to adopt baseline {BaselineId}.");
                await db.Database.ExecuteSqlRawAsync("""
                    CREATE TABLE "InfraSchemaMigrations" (
                        "Id" character varying(128) NOT NULL PRIMARY KEY,
                        "AppliedAt" timestamp with time zone NOT NULL
                    );
                    """, ct);
            }

            if (!await MigrationApplied(db.Database.GetDbConnection(), BaselineId, ct))
            {
                if (!autoMigrate)
                    throw new InvalidOperationException($"Database is an unversioned 0.5.x schema and Database:AutoMigrate=false. Enable it once to adopt baseline {BaselineId}.");
                await ValidateBaselineFingerprint(db.Database.GetDbConnection(), ct);
                await MarkApplied(db.Database.GetDbConnection(), BaselineId, ct);
                logger.LogInformation("Database baseline {BaselineId} adopted after structural fingerprint validation", BaselineId);
            }

            foreach (var migration in ForwardMigrations)
            {
                if (await MigrationApplied(db.Database.GetDbConnection(), migration.Id, ct)) continue;
                if (!autoMigrate)
                    throw new InvalidOperationException($"Required database migration {migration.Id} is not applied and Database:AutoMigrate=false.");

                logger.LogInformation("Applying InfraControl schema migration {MigrationId}", migration.Id);
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                try
                {
                    await db.Database.ExecuteSqlRawAsync(migration.Sql, ct);
                    var appliedAt = DateTimeOffset.UtcNow;
                    await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"InfraSchemaMigrations\" (\"Id\", \"AppliedAt\") VALUES ({migration.Id}, {appliedAt}) ON CONFLICT (\"Id\") DO NOTHING", ct);
                    await tx.CommitAsync(ct);
                }
                catch
                {
                    await tx.RollbackAsync(ct);
                    throw;
                }
            }
        }
        finally
        {
            try{await SetAdvisoryLock(db.Database.GetDbConnection(),false,CancellationToken.None);}
            finally{await db.Database.CloseConnectionAsync();}
        }
    }

    public static async Task ValidateAsync(AppDbContext db, CancellationToken ct = default)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            foreach (var table in ExpectedTables)
                if (!await TableExists(db.Database.GetDbConnection(), table, ct))
                    throw new InvalidOperationException($"Required database table {table} is missing.");
            if (!await TableExists(db.Database.GetDbConnection(), "InfraSchemaMigrations", ct))
                throw new InvalidOperationException("InfraSchemaMigrations is missing.");
            if (!await MigrationApplied(db.Database.GetDbConnection(), BaselineId, ct))
                throw new InvalidOperationException($"Required database migration {BaselineId} is not applied.");
            foreach (var migration in ForwardMigrations)
                if (!await MigrationApplied(db.Database.GetDbConnection(), migration.Id, ct))
                    throw new InvalidOperationException($"Required database migration {migration.Id} is not applied.");
            if (!await ColumnExists(db.Database.GetDbConnection(), "RemoteCommands", "DispatchToken", ct))
                throw new InvalidOperationException("RemoteCommands.DispatchToken is missing.");
            if (!await TableExists(db.Database.GetDbConnection(), "AutomationCheckpoints", ct))
                throw new InvalidOperationException("AutomationCheckpoints is missing.");
            if (!await ColumnExists(db.Database.GetDbConnection(), "AutomationRuns", "TriggerKey", ct))
                throw new InvalidOperationException("AutomationRuns.TriggerKey is missing.");
            if (!await ColumnExists(db.Database.GetDbConnection(), "AlertRules", "SiteId", ct))
                throw new InvalidOperationException("AlertRules.SiteId is missing.");
            if (!await ColumnExists(db.Database.GetDbConnection(), "Users", "AuthVersion", ct))
                throw new InvalidOperationException("Users.AuthVersion is missing.");
            if (!await IndexExists(db.Database.GetDbConnection(), "UX_AlertIncidents_Open_Rule_Device", ct))
                throw new InvalidOperationException("Unique open-alert integrity index is missing.");
            if (!await IndexExists(db.Database.GetDbConnection(), "IX_RemoteCommands_State_DispatchedAt", ct))
                throw new InvalidOperationException("Command recovery index is missing.");
            if (!await ColumnExists(db.Database.GetDbConnection(), "Devices", "ArchivedAt", ct) || !await ColumnExists(db.Database.GetDbConnection(), "Devices", "ArchivedBy", ct))
                throw new InvalidOperationException("Device archive columns are missing.");
            if (!await ColumnExists(db.Database.GetDbConnection(), "Assets", "ArchivedAt", ct) || !await ColumnExists(db.Database.GetDbConnection(), "Assets", "ArchivedBy", ct))
                throw new InvalidOperationException("Asset archive columns are missing.");
            if (!await IndexExists(db.Database.GetDbConnection(), "IX_Assets_ArchivedAt", ct))
                throw new InvalidOperationException("Asset archive index is missing.");
            if (!await ColumnExists(db.Database.GetDbConnection(), "Devices", "MaintenanceStartedAt", ct) || !await ColumnExists(db.Database.GetDbConnection(), "Devices", "MaintenanceUntil", ct) || !await ColumnExists(db.Database.GetDbConnection(), "Devices", "MaintenanceReason", ct) || !await ColumnExists(db.Database.GetDbConnection(), "Devices", "MaintenanceBy", ct))
                throw new InvalidOperationException("Timed maintenance columns are missing.");
            if (!await IndexExists(db.Database.GetDbConnection(), "IX_Devices_MaintenanceUntil", ct))
                throw new InvalidOperationException("Timed maintenance index is missing.");
            if (!await ColumnExists(db.Database.GetDbConnection(), "AlertIncidents", "AcknowledgedAt", ct) || !await ColumnExists(db.Database.GetDbConnection(), "AlertIncidents", "AcknowledgedBy", ct))
                throw new InvalidOperationException("Alert acknowledgement metadata columns are missing.");
            if (!await ColumnExists(db.Database.GetDbConnection(), "Relays", "Platform", ct) || !await ColumnExists(db.Database.GetDbConnection(), "Devices", "AgentPlatform", ct))
                throw new InvalidOperationException("Node platform columns are missing.");
            if (!await TableExists(db.Database.GetDbConnection(), "NodeUpdatePackages", ct))
                throw new InvalidOperationException("NodeUpdatePackages is missing.");
            if (!await IndexExists(db.Database.GetDbConnection(), "IX_NodeUpdatePackages_Target_Platform_Version", ct))
                throw new InvalidOperationException("Node update package uniqueness index is missing.");
            if (!await IndexExists(db.Database.GetDbConnection(), "UX_RemoteCommands_Active_UpdateAgent_Device", ct) || !await IndexExists(db.Database.GetDbConnection(), "UX_RemoteCommands_Active_UpdateRelay_Relay", ct))
                throw new InvalidOperationException("Active node update uniqueness indexes are missing.");
            if (!await TableExists(db.Database.GetDbConnection(), "NotificationChannels", ct) || !await TableExists(db.Database.GetDbConnection(), "AlertNotificationBindings", ct) || !await TableExists(db.Database.GetDbConnection(), "NotificationOutbox", ct))
                throw new InvalidOperationException("Notification outbox tables are missing.");
            if (!await IndexExists(db.Database.GetDbConnection(), "IX_AlertNotificationBindings_AlertRuleId_NotificationChannelId", ct))
                throw new InvalidOperationException("Alert notification binding uniqueness index is missing.");
            if (!await IndexExists(db.Database.GetDbConnection(), "IX_NotificationOutbox_DedupKey", ct) || !await IndexExists(db.Database.GetDbConnection(), "IX_NotificationOutbox_State_NextAttemptAt", ct))
                throw new InvalidOperationException("Notification outbox integrity indexes are missing.");
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    static async Task<bool> TableExists(DbConnection connection, string table, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT to_regclass(@qualified) IS NOT NULL";
        Add(command, "@qualified", $"public.\"{table}\"");
        return (bool)(await command.ExecuteScalarAsync(ct) ?? false);
    }

    static async Task ValidateBaselineFingerprint(DbConnection connection, CancellationToken ct)
    {
        var missing = new List<string>();
        foreach (var (table, requiredColumns) in BaselineRequiredColumns)
        {
            var actual = await GetColumns(connection, table, ct);
            foreach (var column in requiredColumns)
                if (!actual.Contains(column)) missing.Add($"{table}.{column}");
        }
        if (missing.Count > 0)
            throw new InvalidOperationException($"Database is not a complete InfraControl 0.5.2 baseline. Missing required columns: {string.Join(", ", missing)}. Refusing automatic baseline adoption.");
    }

    static async Task<HashSet<string>> GetColumns(DbConnection connection, string table, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT column_name FROM information_schema.columns WHERE table_schema='public' AND table_name=@table";
        Add(command, "@table", table);
        var result = new HashSet<string>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) result.Add(reader.GetString(0));
        return result;
    }

    static async Task<bool> ColumnExists(DbConnection connection, string table, string column, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM information_schema.columns WHERE table_schema='public' AND table_name=@table AND column_name=@column)";
        Add(command, "@table", table);
        Add(command, "@column", column);
        return (bool)(await command.ExecuteScalarAsync(ct) ?? false);
    }

    static async Task<bool> IndexExists(DbConnection connection, string index, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT to_regclass(@qualified) IS NOT NULL";
        Add(command, "@qualified", $"public.\"{index}\"");
        return (bool)(await command.ExecuteScalarAsync(ct) ?? false);
    }

    static async Task<bool> MigrationApplied(DbConnection connection, string id, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM \"InfraSchemaMigrations\" WHERE \"Id\"=@id)";
        Add(command, "@id", id);
        return (bool)(await command.ExecuteScalarAsync(ct) ?? false);
    }

    static async Task MarkApplied(DbConnection connection, string id, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO \"InfraSchemaMigrations\" (\"Id\", \"AppliedAt\") VALUES (@id, @at) ON CONFLICT (\"Id\") DO NOTHING";
        Add(command, "@id", id);
        Add(command, "@at", DateTimeOffset.UtcNow);
        await command.ExecuteNonQueryAsync(ct);
    }

    static async Task SetAdvisoryLock(DbConnection connection,bool acquire,CancellationToken ct)
    {
        await using var command=connection.CreateCommand();
        command.CommandText=acquire?"SELECT pg_advisory_lock(@key)":"SELECT pg_advisory_unlock(@key)";
        Add(command,"@key",MigrationAdvisoryLock);
        await command.ExecuteScalarAsync(ct);
    }

    static void Add(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    sealed record MigrationStep(string Id, string Sql);
}
