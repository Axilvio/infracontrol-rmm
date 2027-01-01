using System.Text.Json;
namespace CompanyMonitor.InfraControl.Relay.Models;
public enum DeviceKind { WindowsPc, WindowsServer, LinuxServer, Printer, Switch, Router, AccessPoint, Ups, Nas, Hypervisor, Other }
public sealed record RelayEnrollRequest(string EnrollmentToken,string Name,string SiteCode,string Version,string[] Capabilities,Guid? ExistingRelayId=null,string? ExistingRelaySecret=null);
public sealed record RelayEnrollResponse(Guid RelayId,string RelaySecret);
public sealed record RelayHeartbeatDto(string Version,string Platform,string[] Capabilities);
public sealed record RemoteCommand(Guid Id,Guid DeviceId,string Type,JsonElement Arguments,string DispatchToken);
public sealed record CommandResultDto(Guid CommandId,bool Success,int ExitCode,string? Output,string? DispatchToken=null);
public sealed record RelayDiscoveryDevice(string IpAddress,string? MacAddress,string? Hostname,string? Vendor,string? Model,string? SerialNumber,DeviceKind Kind,bool Online,Dictionary<string,string>? Metadata);
public sealed record RelayDiscoveryDto(Guid RelayId,DateTimeOffset CapturedAt,List<RelayDiscoveryDevice> Devices);
public sealed record ServerDevice(Guid Id,string Name,string? Hostname,string? IpAddress,string? MacAddress,string? Vendor,string? Model,string? SerialNumber,DeviceKind Kind);
public sealed record PrinterStatusDto(Guid DeviceId,int? PageCount,int? TonerBlackPercent,int? TonerCyanPercent,int? TonerMagentaPercent,int? TonerYellowPercent,string? SuppliesJson,string? ErrorsJson);
public sealed record NetworkInterfaceDto(Guid DeviceId,int IfIndex,string Name,string? MacAddress,bool IsUp,long SpeedBps,long InOctets,long OutOctets,int? VlanId);

public sealed record NetworkLinkDto(Guid LocalDeviceId,int? LocalIfIndex,string? RemoteChassis,string? RemotePort,string? RemoteSystemName,string Source);
public sealed record RelayMetricDto(Guid DeviceId,string Key,double Value,string? Unit,DateTimeOffset? CapturedAt);
public sealed record RelayPresenceDevice(Guid DeviceId,bool Online,double? LatencyMs);
public sealed record RelayPresenceDto(DateTimeOffset CapturedAt,List<RelayPresenceDevice> Devices);
