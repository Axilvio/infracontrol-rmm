using System.Diagnostics;
using System.ServiceProcess;
using System.Text.Json;
using CompanyMonitor.InfraControl.Agent.Models;

namespace CompanyMonitor.InfraControl.Agent.Services;

public sealed class CommandExecutor(ILogger<CommandExecutor> log)
{
    public async Task<CommandResultDto> Execute(RemoteCommand cmd,CancellationToken ct)
    {
        try
        {
            string? A(string k)=>cmd.Arguments.ValueKind==JsonValueKind.Object&&cmd.Arguments.TryGetProperty(k,out var v)?v.GetString():null;
            switch(cmd.Type.ToLowerInvariant())
            {
                case "powershell": return await ProcessResult(cmd.Id,"powershell.exe",["-NoProfile","-NonInteractive","-ExecutionPolicy","Bypass","-Command",A("script")??""],ct);
                case "cmd": return await ProcessResult(cmd.Id,"cmd.exe",["/d","/s","/c",A("command")??""],ct);
                case "restart": Process.Start(new ProcessStartInfo("shutdown.exe","/r /t 5 /f"){UseShellExecute=false,CreateNoWindow=true});return new(cmd.Id,true,0,"Restart scheduled");
                case "shutdown": Process.Start(new ProcessStartInfo("shutdown.exe","/s /t 5 /f"){UseShellExecute=false,CreateNoWindow=true});return new(cmd.Id,true,0,"Shutdown scheduled");
                case "lock": Process.Start(new ProcessStartInfo("rundll32.exe","user32.dll,LockWorkStation"){UseShellExecute=false,CreateNoWindow=true});return new(cmd.Id,true,0,"Lock requested");
                case "gpupdate": return await ProcessResult(cmd.Id,"gpupdate.exe",["/force"],ct);
                case "flushdns": return await ProcessResult(cmd.Id,"ipconfig.exe",["/flushdns"],ct);
                case "defenderscan": return await ProcessResult(cmd.Id,"powershell.exe",["-NoProfile","-NonInteractive","-Command","Start-MpScan -ScanType QuickScan"],ct);
                case "windowsupdatescan": return await ProcessResult(cmd.Id,"powershell.exe",["-NoProfile","-NonInteractive","-Command","UsoClient StartScan"],ct);
                case "servicelist": return ServiceList(cmd.Id);
                case "servicestart": return Service(cmd.Id,A("name"),true);
                case "servicestop": return Service(cmd.Id,A("name"),false);
                case "processlist": return ProcessList(cmd.Id);
                case "processkill": if(!CommandArguments.TryReadPositivePid(cmd.Arguments,out var pid))return new(cmd.Id,false,2,"positive pid required");using(var target=Process.GetProcessById(pid))target.Kill(true);return new(cmd.Id,true,0,$"Killed {pid}");
                case "forceinventory": return new(cmd.Id,true,0,"ForceInventory accepted");
                case "configurewakeonlan": return await ProcessResult(cmd.Id,"powershell.exe",["-NoProfile","-NonInteractive","-ExecutionPolicy","Bypass","-Command",WakeOnLanScript],ct);
                default:return new(cmd.Id,false,2,$"Unsupported command: {cmd.Type}");
            }
        }
        catch(OperationCanceledException){throw;}
        catch(Exception ex){log.LogWarning(ex,"Command {CommandId} failed",cmd.Id);return new(cmd.Id,false,1,Trim(ex.ToString()));}
    }

    const string WakeOnLanScript=@"
$ErrorActionPreference='Continue'
$rows=@()
$adapters=@(Get-NetAdapter -Physical -ErrorAction SilentlyContinue)
foreach($a in $adapters){
  $changed=$false;$errors=@()
  try{if(Get-Command Enable-NetAdapterPowerManagement -ErrorAction SilentlyContinue){Enable-NetAdapterPowerManagement -Name $a.Name -WakeOnMagicPacket -NoRestart -ErrorAction Stop;$changed=$true}elseif(Get-Command Set-NetAdapterPowerManagement -ErrorAction SilentlyContinue){Set-NetAdapterPowerManagement -Name $a.Name -WakeOnMagicPacket Enabled -NoRestart -ErrorAction Stop;$changed=$true}}catch{$errors+=$_.Exception.Message}
  try{
    $props=@(Get-NetAdapterAdvancedProperty -Name $a.Name -ErrorAction SilentlyContinue | Where-Object {$_.RegistryKeyword -match 'WakeOnMagicPacket|WakeOnPattern'})
    foreach($p in $props){try{Set-NetAdapterAdvancedProperty -Name $a.Name -RegistryKeyword $p.RegistryKeyword -RegistryValue 1 -NoRestart -ErrorAction Stop;$changed=$true}catch{$errors+=$_.Exception.Message}}
  }catch{$errors+=$_.Exception.Message}
  try{& powercfg.exe /deviceenableawake $a.InterfaceDescription 2>$null | Out-Null}catch{$errors+=$_.Exception.Message}
  $rows += [pscustomobject]@{name=$a.Name;description=$a.InterfaceDescription;status=$a.Status;configured=$changed;errors=$errors}
}
$armed=@(& powercfg.exe /devicequery wake_armed 2>$null)
[pscustomobject]@{adapters=$rows;wakeArmed=$armed} | ConvertTo-Json -Depth 5 -Compress
";


    static CommandResultDto ServiceList(Guid id)
    {
        var rows=new List<ServiceRow>();
        foreach(var service in ServiceController.GetServices().Take(2000))
        {
            try{rows.Add(new(service.ServiceName,service.DisplayName,service.Status.ToString(),service.CanStop));}
            catch{}
            finally{service.Dispose();}
        }
        rows.Sort((a,b)=>string.Compare(a.DisplayName,b.DisplayName,StringComparison.OrdinalIgnoreCase));
        return new(id,true,0,Trim(JsonSerializer.Serialize(rows)));
    }

    static CommandResultDto ProcessList(Guid id)
    {
        var rows=new List<ProcessRow>();
        foreach(var process in Process.GetProcesses().Take(2000))
        {
            try{rows.Add(new(process.Id,process.ProcessName,process.WorkingSet64,process.StartTime.ToUniversalTime()));}
            catch
            {
                try{rows.Add(new(process.Id,process.ProcessName,null,null));}catch{}
            }
            finally{process.Dispose();}
        }
        rows.Sort((a,b)=>string.Compare(a.Name,b.Name,StringComparison.OrdinalIgnoreCase));
        return new(id,true,0,Trim(JsonSerializer.Serialize(rows)));
    }

    static CommandResultDto Service(Guid id,string? name,bool start)
    {
        if(string.IsNullOrWhiteSpace(name))return new(id,false,2,"service name required");using var s=new ServiceController(name);
        if(start){if(s.Status!=ServiceControllerStatus.Running){s.Start();s.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(30));}}
        else if(s.Status!=ServiceControllerStatus.Stopped){s.Stop();s.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(30));}
        return new(id,true,0,$"{name}: {s.Status}");
    }

    static async Task<CommandResultDto> ProcessResult(Guid id,string file,IEnumerable<string> args,CancellationToken ct)
    {
        var psi=new ProcessStartInfo{FileName=file,RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,CreateNoWindow=true};foreach(var a in args)psi.ArgumentList.Add(a);
        using var p=Process.Start(psi)??throw new InvalidOperationException($"Cannot start {file}");using var reg=ct.Register(()=>{try{if(!p.HasExited)p.Kill(true);}catch{}});
        var stdoutTask=p.StandardOutput.ReadToEndAsync(ct);var stderrTask=p.StandardError.ReadToEndAsync(ct);await p.WaitForExitAsync(ct);var stdout=await stdoutTask;var stderr=await stderrTask;
        return new(id,p.ExitCode==0,p.ExitCode,Trim((stdout+"\n"+stderr).Trim()));
    }
    sealed record ServiceRow(string Name,string DisplayName,string Status,bool CanStop);
    sealed record ProcessRow(int Pid,string Name,long? MemoryBytes,DateTime? StartedAt);
    static string Trim(string value)=>value.Length<=65535?value:value[..65535];
}
