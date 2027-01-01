using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Win32;

namespace CompanyMonitor.InfraControl.Agent.Collectors;

public sealed class InventoryCollector
{
    public async Task<Dictionary<string,object?>> CollectAsync(CancellationToken ct)
    {
        var result=new Dictionary<string,object?>
        {
            ["machineName"]=Environment.MachineName,
            ["os"]=Environment.OSVersion.ToString(),
            ["architecture"]=System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString(),
            ["framework"]=System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            ["drives"]=DriveInfo.GetDrives().Where(x=>x.IsReady).OrderBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).Select(x=>new{x.Name,total=x.TotalSize,free=x.AvailableFreeSpace,format=x.DriveFormat,type=x.DriveType.ToString()}).ToArray(),
            ["network"]=NetworkInterface.GetAllNetworkInterfaces().Where(x=>x.OperationalStatus==OperationalStatus.Up).OrderBy(x=>x.Id,StringComparer.OrdinalIgnoreCase).Select(n=>new{name=n.Name,description=n.Description,mac=NormalizeMac(n.GetPhysicalAddress().ToString()),speed=n.Speed,addresses=n.GetIPProperties().UnicastAddresses.Select(a=>a.Address.ToString()).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray(),gateways=n.GetIPProperties().GatewayAddresses.Select(a=>a.Address.ToString()).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray(),dns=n.GetIPProperties().DnsAddresses.Select(a=>a.ToString()).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray()}).ToArray(),
            ["software"]=ReadInstalledSoftware(),
            ["collectedAt"]=DateTimeOffset.UtcNow
        };

        if(OperatingSystem.IsWindows())
        {
            var cim=await PowerShellJson(@"
$ErrorActionPreference='SilentlyContinue'
$physical=@(Get-PhysicalDisk | Sort-Object FriendlyName,SerialNumber | ForEach-Object {
  $d=$_; $r=$d | Get-StorageReliabilityCounter
  [ordered]@{friendlyName=$d.FriendlyName;serial=$d.SerialNumber;health=$d.HealthStatus;operational=@($d.OperationalStatus);media=$d.MediaType;bus=$d.BusType;size=$d.Size;temperature=$r.Temperature;wear=$r.Wear;readErrorsTotal=$r.ReadErrorsTotal;writeErrorsTotal=$r.WriteErrorsTotal;powerOnHours=$r.PowerOnHours}
})
$thermal=@(Get-CimInstance -Namespace root/wmi MSAcpi_ThermalZoneTemperature | ForEach-Object {[math]::Round(($_.CurrentTemperature/10)-273.15,1) } | Where-Object {$_ -gt 0 -and $_ -lt 150})
$defender=$null
if(Get-Command Get-MpComputerStatus -ErrorAction SilentlyContinue){$m=Get-MpComputerStatus;$defender=[ordered]@{antivirusEnabled=$m.AntivirusEnabled;realTimeProtectionEnabled=$m.RealTimeProtectionEnabled;antispywareEnabled=$m.AntispywareEnabled;signatureVersion=$m.AntivirusSignatureVersion;signatureLastUpdated=$m.AntivirusSignatureLastUpdated;quickScanAge=$m.QuickScanAge;fullScanAge=$m.FullScanAge}}
$firewall=@()
if(Get-Command Get-NetFirewallProfile -ErrorAction SilentlyContinue){$firewall=@(Get-NetFirewallProfile | Select-Object Name,Enabled,DefaultInboundAction,DefaultOutboundAction)}
[ordered]@{
 computer=(Get-CimInstance Win32_ComputerSystem | Select-Object Manufacturer,Model,TotalPhysicalMemory,Domain,PartOfDomain,SystemType)
 bios=(Get-CimInstance Win32_BIOS | Select-Object Manufacturer,SMBIOSBIOSVersion,SerialNumber,ReleaseDate)
 baseboard=(Get-CimInstance Win32_BaseBoard | Select-Object Manufacturer,Product,SerialNumber,Version)
 cpu=@(Get-CimInstance Win32_Processor | Sort-Object DeviceID | Select-Object Name,Manufacturer,NumberOfCores,NumberOfLogicalProcessors,MaxClockSpeed,ProcessorId)
 memory=@(Get-CimInstance Win32_PhysicalMemory | Sort-Object DeviceLocator,BankLabel | Select-Object Manufacturer,PartNumber,SerialNumber,Capacity,Speed,ConfiguredClockSpeed,DeviceLocator)
 disks=@(Get-CimInstance Win32_DiskDrive | Sort-Object Index,DeviceID | Select-Object Model,SerialNumber,Size,InterfaceType,MediaType,Status,FirmwareRevision)
 physicalDisks=$physical
 gpu=@(Get-CimInstance Win32_VideoController | Sort-Object Name,PNPDeviceID | Select-Object Name,AdapterRAM,DriverVersion,VideoProcessor,Status)
 monitors=@(Get-CimInstance -Namespace root/wmi WmiMonitorID | Sort-Object InstanceName | ForEach-Object {[ordered]@{manufacturer=([Text.Encoding]::ASCII.GetString($_.ManufacturerName)).Trim([char]0);product=([Text.Encoding]::ASCII.GetString($_.ProductCodeID)).Trim([char]0);serial=([Text.Encoding]::ASCII.GetString($_.SerialNumberID)).Trim([char]0)}})
 usb=@(Get-PnpDevice -PresentOnly | Where-Object {$_.InstanceId -like 'USB*'} | Sort-Object InstanceId | Select-Object Class,FriendlyName,InstanceId,Status)
 drivers=@(Get-CimInstance Win32_PnPSignedDriver | Where-Object {$_.DeviceName} | Select-Object DeviceName,Manufacturer,DriverVersion,DriverDate,InfName | Sort-Object DeviceName)
 hotfixes=@(Get-HotFix | Sort-Object HotFixID | Select-Object HotFixID,InstalledOn,Description)
 services=@(Get-Service | Sort-Object Name | Select-Object Name,Status,StartType)
 defender=$defender
 firewall=@($firewall | Sort-Object Name)
 thermalZonesC=$thermal
 lastBoot=(Get-CimInstance Win32_OperatingSystem).LastBootUpTime
} | ConvertTo-Json -Depth 7 -Compress",ct);
            if(cim is not null)result["windows"]=cim.RootElement.Clone();
        }
        return result;
    }

    public async Task<Dictionary<string,double>> MetricsAsync(CancellationToken ct)
    {
        var m=new Dictionary<string,double>();
        var total=GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;var used=GC.GetTotalMemory(false);if(total>0)m["agent.memory_percent"]=used*100d/total;
        var drives=DriveInfo.GetDrives().Where(x=>x.IsReady&&x.TotalSize>0).ToList();if(drives.Count>0)m["disk.free_percent_min"]=drives.Min(x=>x.AvailableFreeSpace*100d/x.TotalSize);
        if(OperatingSystem.IsWindows())
        {
            var doc=await PowerShellJson(@"
$c=Get-CimInstance Win32_Processor|Measure-Object LoadPercentage -Average
$o=Get-CimInstance Win32_OperatingSystem
$t=@(Get-CimInstance -Namespace root/wmi MSAcpi_ThermalZoneTemperature -ErrorAction SilentlyContinue | ForEach-Object {($_.CurrentTemperature/10)-273.15} | Where-Object {$_ -gt 0 -and $_ -lt 150})
[ordered]@{cpu=[double]$c.Average;mem=[double](100*(1-($o.FreePhysicalMemory/$o.TotalVisibleMemorySize)));uptime=[double]((Get-Date)-$o.LastBootUpTime).TotalSeconds;temp=if($t.Count){[double](($t|Measure-Object -Maximum).Maximum)}else{$null}}|ConvertTo-Json -Compress",ct);
            if(doc is not null)
            {
                if(doc.RootElement.TryGetProperty("cpu",out var c)&&c.TryGetDouble(out var cv))m["cpu.load"]=cv;
                if(doc.RootElement.TryGetProperty("mem",out var r)&&r.TryGetDouble(out var rv))m["memory.used_percent"]=rv;
                if(doc.RootElement.TryGetProperty("uptime",out var u)&&u.TryGetDouble(out var uv))m["system.uptime_seconds"]=uv;
                if(doc.RootElement.TryGetProperty("temp",out var t)&&t.ValueKind==JsonValueKind.Number&&t.TryGetDouble(out var tv))m["temperature.max_c"]=tv;
            }
        }
        return m;
    }

    static object[] ReadInstalledSoftware()
    {
        if(!OperatingSystem.IsWindows())return[];
        var rows=new List<SoftwareRow>();
        foreach(var hive in new[]{RegistryHive.LocalMachine,RegistryHive.CurrentUser})
        foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32})
        try
        {
            using var root=RegistryKey.OpenBaseKey(hive,view);using var key=root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");if(key is null)continue;
            foreach(var name in key.GetSubKeyNames())
            {
                using var app=key.OpenSubKey(name);var display=app?.GetValue("DisplayName")?.ToString();if(string.IsNullOrWhiteSpace(display))continue;
                rows.Add(new SoftwareRow(display.Trim(),app?.GetValue("DisplayVersion")?.ToString()?.Trim(),app?.GetValue("Publisher")?.ToString()?.Trim(),app?.GetValue("InstallLocation")?.ToString()?.Trim()));
            }
        }
        catch{}
        return rows.GroupBy(x=>$"{x.Name}\u001f{x.Version}\u001f{x.Publisher}",StringComparer.OrdinalIgnoreCase).Select(x=>x.First()).OrderBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ThenBy(x=>x.Version,StringComparer.OrdinalIgnoreCase).ThenBy(x=>x.Publisher,StringComparer.OrdinalIgnoreCase).Cast<object>().ToArray();
    }

    static async Task<JsonDocument?> PowerShellJson(string script,CancellationToken ct)
    {
        try
        {
            var psi=new System.Diagnostics.ProcessStartInfo{FileName="powershell.exe",RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,CreateNoWindow=true};psi.ArgumentList.Add("-NoProfile");psi.ArgumentList.Add("-NonInteractive");psi.ArgumentList.Add("-ExecutionPolicy");psi.ArgumentList.Add("Bypass");psi.ArgumentList.Add("-Command");psi.ArgumentList.Add(script);
            using var p=System.Diagnostics.Process.Start(psi)??throw new InvalidOperationException("PowerShell start failed");using var reg=ct.Register(()=>{try{if(!p.HasExited)p.Kill(true);}catch{}});
            var outputTask=p.StandardOutput.ReadToEndAsync(ct);var errorTask=p.StandardError.ReadToEndAsync(ct);await p.WaitForExitAsync(ct);var text=await outputTask;_ = await errorTask;if(p.ExitCode!=0||string.IsNullOrWhiteSpace(text))return null;return JsonDocument.Parse(text);
        }
        catch(OperationCanceledException){throw;}
        catch{return null;}
    }

    public static (string? Ip,string? Mac) PrimaryNetwork()
    {
        var n=NetworkInterface.GetAllNetworkInterfaces().Where(x=>x.OperationalStatus==OperationalStatus.Up&&x.NetworkInterfaceType!=NetworkInterfaceType.Loopback).Select(x=>new{N=x,P=x.GetIPProperties()}).FirstOrDefault(x=>x.P.GatewayAddresses.Any(g=>g.Address.AddressFamily==AddressFamily.InterNetwork));
        if(n is null)return(null,null);return(n.P.UnicastAddresses.FirstOrDefault(x=>x.Address.AddressFamily==AddressFamily.InterNetwork)?.Address.ToString(),NormalizeMac(n.N.GetPhysicalAddress().ToString()));
    }

    static string? NormalizeMac(string? value)
    {
        if(string.IsNullOrWhiteSpace(value))return null;var hex=new string(value.Where(Uri.IsHexDigit).ToArray());if(hex.Length!=12)return value;return string.Join(':',Enumerable.Range(0,6).Select(i=>hex.Substring(i*2,2).ToUpperInvariant()));
    }

    sealed record SoftwareRow(string Name,string? Version,string? Publisher,string? InstallLocation);
}
