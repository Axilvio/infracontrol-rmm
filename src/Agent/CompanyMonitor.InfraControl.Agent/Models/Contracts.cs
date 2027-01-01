using System.Text.Json;
namespace CompanyMonitor.InfraControl.Agent.Models;

public sealed record AgentEnrollRequest(string EnrollmentToken,string MachineName,string? DisplayName,string? MacAddress,string? IpAddress,string Version,string? ExistingAgentId,string? SiteCode=null,string? ExistingAgentSecret=null);
public sealed record AgentEnrollResponse(Guid DeviceId,string AgentId,string AgentSecret);
public sealed record AgentIdentity(Guid DeviceId,string AgentId,string AgentSecret,string ServerUrl,string? SiteCode=null);
public sealed record HeartbeatDto(string? IpAddress,string? MacAddress,string? Hostname,string? OsName,string? OsVersion,string? AgentVersion,Dictionary<string,double>? Metrics,bool IsServer=false,string? AgentPlatform=null);
public sealed record SnapshotDto(DateTimeOffset CapturedAt,JsonElement Payload);
public sealed record RemoteCommand(Guid Id,string Type,JsonElement Arguments,string DispatchToken);
public sealed record CommandResultDto(Guid CommandId,bool Success,int ExitCode,string? Output,string? DispatchToken=null);

public sealed class AgentSettings
{
    public string ServerUrl { get; set; } = "https://monitor.example.com";
    public string EnrollmentToken { get; set; } = "CHANGE-ME";
    public string DisplayName { get; set; } = Environment.MachineName;
    public string SiteCode { get; set; } = "main";
    public string IdentityFile { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"CompanyMonitor","InfraControl","identity.dat");
    public string BootstrapTokenFile { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"CompanyMonitor","InfraControl","bootstrap.dat");
    public int HeartbeatSeconds { get; set; } = 30;
    public int InventoryHours { get; set; } = 24;
    public int CommandTimeoutSeconds { get; set; } = 300;
    public int PackageTimeoutSeconds { get; set; } = 1800;
    public bool AllowInsecureHttp { get; set; } = false;
}
