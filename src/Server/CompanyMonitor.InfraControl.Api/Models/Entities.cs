using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CompanyMonitor.InfraControl.Api.Models;

public enum DeviceKind { WindowsPc, WindowsServer, LinuxServer, Printer, Switch, Router, AccessPoint, Ups, Nas, Hypervisor, Other }
public enum DeviceState { Unknown, Online, Warning, Critical, Offline, Maintenance }
public enum CommandState { Queued, Dispatched, Running, Succeeded, Failed, Cancelled }
public enum CommandTarget { Agent, Relay }
public enum AlertSeverity { Info, Warning, Critical }
public enum CompareOperator { GreaterThan, GreaterOrEqual, LessThan, LessOrEqual, Equal, NotEqual }
public enum AutomationTriggerKind { AlertOpened, DeviceOffline, DeviceOnline, MetricThreshold, Schedule, InventoryChanged }
public enum UpdateTarget { Agent, Relay }
public enum NotificationChannelKind { Webhook, Telegram }
public enum NotificationEventKind { AlertOpened, AlertResolved }
public enum NotificationDeliveryState { Pending, Sent, DeadLetter }


public sealed class UserAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(128)] public string Username { get; set; } = "";
    [MaxLength(200)] public string DisplayName { get; set; } = "";
    [MaxLength(64)] public string Role { get; set; } = "Administrator";
    [JsonIgnore, MaxLength(512)] public string PasswordHash { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public int AuthVersion { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class Site
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(160)] public string Name { get; set; } = "Default";
    [MaxLength(64)] public string Code { get; set; } = "default";
    public string? Description { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class RelayNode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SiteId { get; set; }
    [MaxLength(200)] public string Name { get; set; } = "relay";
    [JsonIgnore, MaxLength(256)] public string SecretHash { get; set; } = "";
    [MaxLength(64)] public string Version { get; set; } = "";
    [MaxLength(32)] public string Platform { get; set; } = "";
    public DateTimeOffset LastSeenAt { get; set; } = DateTimeOffset.MinValue;
    public string CapabilitiesJson { get; set; } = "[]";
    public bool Enabled { get; set; } = true;
}

public sealed class Device
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SiteId { get; set; }
    public Guid? RelayId { get; set; }
    public DeviceKind Kind { get; set; }
    [MaxLength(200)] public string Name { get; set; } = "device";
    [MaxLength(255)] public string? Hostname { get; set; }
    [MaxLength(64)] public string? IpAddress { get; set; }
    [MaxLength(32)] public string? MacAddress { get; set; }
    [MaxLength(200)] public string? Vendor { get; set; }
    [MaxLength(200)] public string? Model { get; set; }
    [MaxLength(200)] public string? SerialNumber { get; set; }
    [MaxLength(200)] public string? OsName { get; set; }
    [MaxLength(100)] public string? OsVersion { get; set; }
    [MaxLength(128)] public string? AgentId { get; set; }
    [JsonIgnore, MaxLength(256)] public string? AgentSecretHash { get; set; }
    [MaxLength(64)] public string? AgentVersion { get; set; }
    [MaxLength(32)] public string? AgentPlatform { get; set; }
    public DeviceState State { get; set; } = DeviceState.Unknown;
    public DateTimeOffset FirstSeenAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastSeenAt { get; set; } = DateTimeOffset.MinValue;
    public DateTimeOffset? LastInventoryAt { get; set; }
    public DateTimeOffset? LastMetricAt { get; set; }
    public bool Managed { get; set; }
    public bool WakeOnLanEnabled { get; set; }
    [MaxLength(128)] public string? BroadcastAddress { get; set; }
    public string TagsJson { get; set; } = "[]";
    public string MetadataJson { get; set; } = "{}";
    public DateTimeOffset? ArchivedAt { get; set; }
    [MaxLength(128)] public string? ArchivedBy { get; set; }
    public DateTimeOffset? MaintenanceStartedAt { get; set; }
    public DateTimeOffset? MaintenanceUntil { get; set; }
    [MaxLength(512)] public string? MaintenanceReason { get; set; }
    [MaxLength(128)] public string? MaintenanceBy { get; set; }
}

public sealed class DeviceSnapshot
{
    public long Id { get; set; }
    public Guid DeviceId { get; set; }
    public DateTimeOffset CapturedAt { get; set; } = DateTimeOffset.UtcNow;
    public string Hash { get; set; } = "";
    public string PayloadJson { get; set; } = "{}";
}

public sealed class MetricSample
{
    public long Id { get; set; }
    public Guid DeviceId { get; set; }
    [MaxLength(128)] public string Key { get; set; } = "";
    public double Value { get; set; }
    [MaxLength(32)] public string? Unit { get; set; }
    public DateTimeOffset CapturedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class InventoryChange
{
    public long Id { get; set; }
    public Guid DeviceId { get; set; }
    public DateTimeOffset DetectedAt { get; set; } = DateTimeOffset.UtcNow;
    [MaxLength(128)] public string Category { get; set; } = "Inventory";
    [MaxLength(256)] public string Path { get; set; } = "";
    public string? OldValueJson { get; set; }
    public string? NewValueJson { get; set; }
    public AlertSeverity Severity { get; set; } = AlertSeverity.Info;
}

public sealed class RemoteCommand
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DeviceId { get; set; }
    public Guid? RelayId { get; set; }
    public CommandTarget Target { get; set; }
    [MaxLength(96)] public string Type { get; set; } = "";
    public string ArgumentsJson { get; set; } = "{}";
    public CommandState State { get; set; } = CommandState.Queued;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DispatchedAt { get; set; }
    public int DispatchAttempts { get; set; }
    [JsonIgnore, MaxLength(64)] public string? DispatchToken { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    [MaxLength(256)] public string RequestedBy { get; set; } = "system";
    public int ExitCode { get; set; }
    public string? ResultText { get; set; }
}

public sealed class AlertRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? SiteId { get; set; }
    [MaxLength(200)] public string Name { get; set; } = "Rule";
    public DeviceKind? DeviceKind { get; set; }
    [MaxLength(128)] public string MetricKey { get; set; } = "";
    public CompareOperator Operator { get; set; }
    public double Threshold { get; set; }
    public int DurationSeconds { get; set; } = 300;
    public AlertSeverity Severity { get; set; } = AlertSeverity.Warning;
    public bool Enabled { get; set; } = true;
}

public sealed class AlertIncident
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AlertRuleId { get; set; }
    public Guid DeviceId { get; set; }
    public AlertSeverity Severity { get; set; }
    [MaxLength(256)] public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public DateTimeOffset OpenedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ResolvedAt { get; set; }
    public bool Acknowledged { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    [MaxLength(128)] public string? AcknowledgedBy { get; set; }
}

public sealed class NotificationChannel
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(200)] public string Name { get; set; } = "Channel";
    public NotificationChannelKind Kind { get; set; }
    public bool Enabled { get; set; } = true;
    [JsonIgnore] public string SecretConfigEncrypted { get; set; } = "";
    [MaxLength(256)] public string TargetHint { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AlertNotificationBinding
{
    public long Id { get; set; }
    public Guid AlertRuleId { get; set; }
    public Guid NotificationChannelId { get; set; }
    public bool NotifyOnOpen { get; set; } = true;
    public bool NotifyOnResolve { get; set; } = true;
}

public sealed class NotificationOutboxItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AlertIncidentId { get; set; }
    public Guid NotificationChannelId { get; set; }
    public NotificationEventKind EventKind { get; set; }
    [MaxLength(256)] public string DedupKey { get; set; } = "";
    public string PayloadJson { get; set; } = "{}";
    public NotificationDeliveryState State { get; set; } = NotificationDeliveryState.Pending;
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SentAt { get; set; }
    [MaxLength(2000)] public string? LastError { get; set; }
}

public sealed class PrinterStatus
{
    public Guid DeviceId { get; set; }
    public int? PageCount { get; set; }
    public int? TonerBlackPercent { get; set; }
    public int? TonerCyanPercent { get; set; }
    public int? TonerMagentaPercent { get; set; }
    public int? TonerYellowPercent { get; set; }
    public string? SuppliesJson { get; set; }
    public string? ErrorsJson { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class NetworkInterface
{
    public long Id { get; set; }
    public Guid DeviceId { get; set; }
    public int IfIndex { get; set; }
    [MaxLength(256)] public string Name { get; set; } = "";
    [MaxLength(32)] public string? MacAddress { get; set; }
    public bool IsUp { get; set; }
    public long SpeedBps { get; set; }
    public long InOctets { get; set; }
    public long OutOctets { get; set; }
    public int? VlanId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class NetworkLink
{
    public long Id { get; set; }
    public Guid LocalDeviceId { get; set; }
    public int? LocalIfIndex { get; set; }
    public Guid RemoteDeviceId { get; set; }
    [MaxLength(200)] public string? RemotePort { get; set; }
    [MaxLength(32)] public string Source { get; set; } = "LLDP";
    public DateTimeOffset LastSeenAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AutomationRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(200)] public string Name { get; set; } = "Automation";
    public AutomationTriggerKind TriggerKind { get; set; }
    public string TriggerJson { get; set; } = "{}";
    public string ActionsJson { get; set; } = "[]";
    public bool Enabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AutomationRun
{
    public long Id { get; set; }
    public Guid AutomationRuleId { get; set; }
    public Guid? DeviceId { get; set; }
    [MaxLength(320)] public string? TriggerKey { get; set; }
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FinishedAt { get; set; }
    public string Status { get; set; } = "Running";
    public string LogJson { get; set; } = "[]";
}


public sealed class AutomationCheckpoint
{
    [Key, MaxLength(320)] public string Key { get; set; } = "";
    public string ValueJson { get; set; } = "{}";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class SoftwarePackage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(200)] public string Name { get; set; } = "";
    [MaxLength(100)] public string Version { get; set; } = "";
    [MaxLength(16)] public string PackageType { get; set; } = "MSI";
    [MaxLength(260)] public string FileName { get; set; } = "";
    [MaxLength(64)] public string Sha256 { get; set; } = "";
    public long SizeBytes { get; set; }
    [JsonIgnore, MaxLength(1024)] public string StoragePath { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}


public sealed class NodeUpdatePackage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public UpdateTarget Target { get; set; }
    [MaxLength(32)] public string Platform { get; set; } = "win-x64";
    [MaxLength(64)] public string Version { get; set; } = "";
    [MaxLength(260)] public string FileName { get; set; } = "";
    [MaxLength(64)] public string Sha256 { get; set; } = "";
    public long SizeBytes { get; set; }
    [JsonIgnore, MaxLength(1024)] public string StoragePath { get; set; } = "";
    [MaxLength(128)] public string CreatedBy { get; set; } = "system";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AssetRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? DeviceId { get; set; }
    [MaxLength(160)] public string InventoryNumber { get; set; } = "";
    [MaxLength(160)] public string? ResponsiblePerson { get; set; }
    [MaxLength(160)] public string? Department { get; set; }
    [MaxLength(160)] public string? Room { get; set; }
    [MaxLength(64)] public string LifecycleStatus { get; set; } = "InUse";
    public DateTimeOffset? PurchaseDate { get; set; }
    public DateTimeOffset? WarrantyUntil { get; set; }
    public string MetadataJson { get; set; } = "{}";
    public DateTimeOffset? ArchivedAt { get; set; }
    [MaxLength(128)] public string? ArchivedBy { get; set; }
}

public sealed class AuditEntry
{
    public long Id { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    [MaxLength(256)] public string Actor { get; set; } = "system";
    [MaxLength(160)] public string Action { get; set; } = "";
    [MaxLength(160)] public string? TargetType { get; set; }
    [MaxLength(128)] public string? TargetId { get; set; }
    public string? DataJson { get; set; }
    [MaxLength(64)] public string? IpAddress { get; set; }
}

public sealed record AgentEnrollRequest(string EnrollmentToken,string MachineName,string? DisplayName,string? MacAddress,string? IpAddress,string Version,string? ExistingAgentId,string? SiteCode=null,string? ExistingAgentSecret=null);
public sealed record AgentEnrollResponse(Guid DeviceId,string AgentId,string AgentSecret);
public sealed record RelayEnrollRequest(string EnrollmentToken,string Name,string SiteCode,string Version,string[] Capabilities,Guid? ExistingRelayId=null,string? ExistingRelaySecret=null);
public sealed record RelayEnrollResponse(Guid RelayId,string RelaySecret);
public sealed record RelayHeartbeatDto(string Version,string Platform,string[] Capabilities);
public sealed record HeartbeatDto(string? IpAddress,string? MacAddress,string? Hostname,string? OsName,string? OsVersion,string? AgentVersion,Dictionary<string,double>? Metrics,bool IsServer=false,string? AgentPlatform=null);
public sealed record SnapshotDto(DateTimeOffset CapturedAt,JsonElement Payload);
public sealed record MetricDto(string Key,double Value,string? Unit,DateTimeOffset? CapturedAt);
public sealed record CommandResultDto(Guid CommandId,bool Success,int ExitCode,string? Output,string? DispatchToken=null);
public sealed record RelayDiscoveryDevice(string IpAddress,string? MacAddress,string? Hostname,string? Vendor,string? Model,string? SerialNumber,DeviceKind Kind,bool Online,Dictionary<string,string>? Metadata);
public sealed record RelayDiscoveryDto(Guid RelayId,DateTimeOffset CapturedAt,List<RelayDiscoveryDevice> Devices);
public sealed record PrinterStatusDto(Guid DeviceId,int? PageCount,int? TonerBlackPercent,int? TonerCyanPercent,int? TonerMagentaPercent,int? TonerYellowPercent,string? SuppliesJson,string? ErrorsJson);
public sealed record NetworkInterfaceDto(Guid DeviceId,int IfIndex,string Name,string? MacAddress,bool IsUp,long SpeedBps,long InOctets,long OutOctets,int? VlanId);
public sealed record NetworkLinkDto(Guid LocalDeviceId,int? LocalIfIndex,string? RemoteChassis,string? RemotePort,string? RemoteSystemName,string Source);
public sealed record RelayMetricDto(Guid DeviceId,string Key,double Value,string? Unit,DateTimeOffset? CapturedAt);
public sealed record RelayPresenceDevice(Guid DeviceId,bool Online,double? LatencyMs);
public sealed record RelayPresenceDto(DateTimeOffset CapturedAt,List<RelayPresenceDevice> Devices);
