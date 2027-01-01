using CompanyMonitor.InfraControl.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CompanyMonitor.InfraControl.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<UserAccount> Users => Set<UserAccount>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<RelayNode> Relays => Set<RelayNode>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<DeviceSnapshot> DeviceSnapshots => Set<DeviceSnapshot>();
    public DbSet<MetricSample> MetricSamples => Set<MetricSample>();
    public DbSet<InventoryChange> InventoryChanges => Set<InventoryChange>();
    public DbSet<RemoteCommand> RemoteCommands => Set<RemoteCommand>();
    public DbSet<AlertRule> AlertRules => Set<AlertRule>();
    public DbSet<AlertIncident> AlertIncidents => Set<AlertIncident>();
    public DbSet<NotificationChannel> NotificationChannels => Set<NotificationChannel>();
    public DbSet<AlertNotificationBinding> AlertNotificationBindings => Set<AlertNotificationBinding>();
    public DbSet<NotificationOutboxItem> NotificationOutbox => Set<NotificationOutboxItem>();
    public DbSet<PrinterStatus> PrinterStatuses => Set<PrinterStatus>();
    public DbSet<NetworkInterface> NetworkInterfaces => Set<NetworkInterface>();
    public DbSet<NetworkLink> NetworkLinks => Set<NetworkLink>();
    public DbSet<AutomationRule> AutomationRules => Set<AutomationRule>();
    public DbSet<AutomationRun> AutomationRuns => Set<AutomationRun>();
    public DbSet<AutomationCheckpoint> AutomationCheckpoints => Set<AutomationCheckpoint>();
    public DbSet<SoftwarePackage> SoftwarePackages => Set<SoftwarePackage>();
    public DbSet<NodeUpdatePackage> NodeUpdatePackages => Set<NodeUpdatePackage>();
    public DbSet<AssetRecord> Assets => Set<AssetRecord>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<UserAccount>().HasIndex(x => x.Username).IsUnique();
        b.Entity<Site>().HasIndex(x => x.Code).IsUnique();
        b.Entity<RelayNode>().HasIndex(x => new { x.SiteId, x.Name }).IsUnique();
        b.Entity<Device>().HasIndex(x => x.AgentId).IsUnique();
        b.Entity<Device>().HasIndex(x => new { x.SiteId, x.MacAddress });
        b.Entity<Device>().HasIndex(x => new { x.SiteId, x.IpAddress });
        b.Entity<Device>().HasIndex(x => x.RelayId);
        b.Entity<Device>().HasIndex(x => x.ArchivedAt);
        b.Entity<Device>().HasIndex(x => x.MaintenanceUntil);
        b.Entity<DeviceSnapshot>().HasIndex(x => new { x.DeviceId, x.CapturedAt });
        b.Entity<DeviceSnapshot>().HasIndex(x => x.CapturedAt);
        b.Entity<MetricSample>().HasIndex(x => new { x.DeviceId, x.Key, x.CapturedAt });
        b.Entity<MetricSample>().HasIndex(x => x.CapturedAt);
        b.Entity<MetricSample>().HasIndex(x => new { x.Key, x.CapturedAt });
        b.Entity<InventoryChange>().HasIndex(x => new { x.DeviceId, x.DetectedAt });
        b.Entity<InventoryChange>().HasIndex(x => x.DetectedAt);
        b.Entity<RemoteCommand>().HasIndex(x => new { x.Target, x.State, x.CreatedAt });
        b.Entity<RemoteCommand>().HasIndex(x => new { x.Target, x.DeviceId, x.State, x.CreatedAt });
        b.Entity<RemoteCommand>().HasIndex(x => new { x.Target, x.RelayId, x.State, x.CreatedAt });
        b.Entity<RemoteCommand>().HasIndex(x => x.DeviceId).HasDatabaseName("UX_RemoteCommands_Active_UpdateAgent_Device").IsUnique().HasFilter("\"CompletedAt\" IS NULL AND \"Type\" = 'UpdateAgent'");
        b.Entity<RemoteCommand>().HasIndex(x => x.RelayId).HasDatabaseName("UX_RemoteCommands_Active_UpdateRelay_Relay").IsUnique().HasFilter("\"CompletedAt\" IS NULL AND \"Type\" = 'UpdateRelay'");
        b.Entity<RemoteCommand>().HasIndex(x => new { x.State, x.DispatchedAt });
        b.Entity<RemoteCommand>().HasIndex(x => x.CompletedAt);
        b.Entity<AlertRule>().HasIndex(x => new { x.SiteId, x.Enabled });
        b.Entity<AlertIncident>().HasIndex(x => new { x.DeviceId, x.ResolvedAt });
        b.Entity<AlertIncident>().HasIndex(x => x.ResolvedAt);
        b.Entity<AlertIncident>().HasIndex(x => x.OpenedAt);
        b.Entity<NotificationChannel>().HasIndex(x => x.Name);
        b.Entity<AlertNotificationBinding>().HasIndex(x => new { x.AlertRuleId, x.NotificationChannelId }).IsUnique();
        b.Entity<AlertNotificationBinding>().HasIndex(x => x.NotificationChannelId);
        b.Entity<NotificationOutboxItem>().HasIndex(x => x.DedupKey).IsUnique();
        b.Entity<NotificationOutboxItem>().HasIndex(x => new { x.State, x.NextAttemptAt });
        b.Entity<NotificationOutboxItem>().HasIndex(x => x.CreatedAt);
        b.Entity<PrinterStatus>().HasKey(x => x.DeviceId);
        b.Entity<NetworkInterface>().HasIndex(x => new { x.DeviceId, x.IfIndex }).IsUnique();
        b.Entity<NetworkLink>().HasIndex(x => new { x.LocalDeviceId, x.LocalIfIndex, x.RemoteDeviceId }).IsUnique();
        b.Entity<NetworkLink>().HasIndex(x => x.LastSeenAt);
        b.Entity<AutomationRun>().HasIndex(x => new { x.AutomationRuleId, x.TriggerKey }).IsUnique();
        b.Entity<AutomationRun>().HasIndex(x => x.FinishedAt);
        b.Entity<AutomationCheckpoint>().HasIndex(x => x.UpdatedAt);
        b.Entity<SoftwarePackage>().HasIndex(x => new { x.Name, x.Version });
        b.Entity<NodeUpdatePackage>().HasIndex(x => new { x.Target, x.Platform, x.Version }).IsUnique();
        b.Entity<NodeUpdatePackage>().HasIndex(x => x.CreatedAt);
        b.Entity<AssetRecord>().HasIndex(x => x.InventoryNumber).IsUnique();
        b.Entity<AssetRecord>().HasIndex(x => x.DeviceId).IsUnique();
        b.Entity<AssetRecord>().HasIndex(x => x.ArchivedAt);
        b.Entity<AuditEntry>().HasIndex(x => x.At);
    }
}
