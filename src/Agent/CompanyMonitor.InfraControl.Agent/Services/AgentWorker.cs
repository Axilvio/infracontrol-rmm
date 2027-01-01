using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Reflection;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO.Compression;
using System.Security.Cryptography;
using CompanyMonitor.InfraControl.Agent.Collectors;
using CompanyMonitor.InfraControl.Agent.Models;

namespace CompanyMonitor.InfraControl.Agent.Services;

public sealed class AgentWorker(AgentSettings settings,IdentityStore store,InventoryCollector collector,CommandExecutor executor,IHttpClientFactory factory,ILogger<AgentWorker> log):BackgroundService
{
    AgentIdentity? id;
    string enrollmentToken="";
    DateTimeOffset lastInventory=DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        enrollmentToken=store.LoadEnrollmentToken()??settings.EnrollmentToken;
        ValidateSettings();
        if(store.LoadEnrollmentToken() is null&&IsValidBootstrap(settings.EnrollmentToken))
        {
            store.SaveEnrollmentToken(settings.EnrollmentToken);
            enrollmentToken=settings.EnrollmentToken;
            log.LogWarning("Enrollment bootstrap token was migrated to the protected token store. Reinstall/update Agent config to remove the plaintext Agent:EnrollmentToken value.");
        }
        var loaded=store.Load();
        var identityMatches=loaded is not null&&string.Equals(loaded.ServerUrl.TrimEnd('/'),settings.ServerUrl.TrimEnd('/'),StringComparison.OrdinalIgnoreCase)&&string.Equals(loaded.SiteCode??"main",settings.SiteCode,StringComparison.OrdinalIgnoreCase);
        id=identityMatches?loaded:null;
        string? pendingExistingAgentId=identityMatches?null:loaded?.AgentId;
        string? pendingExistingAgentSecret=identityMatches?null:loaded?.AgentSecret;
        var failures=0;
        while(!ct.IsCancellationRequested)
        {
            try
            {
                if(id is null)
                {
                    id=await Enroll(pendingExistingAgentId,pendingExistingAgentSecret,ct);
                    pendingExistingAgentId=null;pendingExistingAgentSecret=null;
                    log.LogInformation("Agent enrolled successfully for {Machine}",Environment.MachineName);
                }
                // Publish the actually running binary version before confirming a staged self-update.
                // The server independently validates that UpdateAgent success matches this heartbeat.
                await Heartbeat(ct);
                await ConfirmPendingUpdate(ct);
                await ProcessCommands(ct);
                if(DateTimeOffset.UtcNow-lastInventory>TimeSpan.FromHours(Math.Max(1,settings.InventoryHours)))
                {
                    await Inventory(ct);lastInventory=DateTimeOffset.UtcNow;
                }
                failures=0;
            }
            catch(HttpRequestException ex) when(ex.StatusCode==HttpStatusCode.Unauthorized)
            {
                log.LogWarning("Agent secret rejected by server; identity will be re-enrolled for {Machine}",Environment.MachineName);
                pendingExistingAgentId=id?.AgentId??pendingExistingAgentId;pendingExistingAgentSecret=id?.AgentSecret??pendingExistingAgentSecret;id=null;failures++;
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}
            catch(Exception ex)
            {
                failures++;
                log.LogError(ex,id is null?"Agent enrollment/reconnect failed":"Agent cycle failed");
            }
            var delay=id is null||failures>0?RetryDelay(failures):TimeSpan.FromSeconds(Math.Max(10,settings.HeartbeatSeconds));
            try{await Task.Delay(delay,ct);}catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}
        }
    }

    void ValidateSettings()
    {
        if(!Uri.TryCreate(settings.ServerUrl,UriKind.Absolute,out var uri)||uri.Scheme is not ("http" or "https"))throw new InvalidOperationException("Agent:ServerUrl must be an absolute HTTP/HTTPS URL");
        if(uri.Scheme!="https"&&!settings.AllowInsecureHttp)throw new InvalidOperationException("Agent:ServerUrl must use HTTPS. Set Agent:AllowInsecureHttp=true only for an isolated test environment.");
        if(string.IsNullOrWhiteSpace(settings.SiteCode))throw new InvalidOperationException("Agent:SiteCode is required");
    }

    HttpClient Client()
    {
        var c=factory.CreateClient("server");c.BaseAddress=new Uri(settings.ServerUrl.TrimEnd('/')+"/");c.DefaultRequestHeaders.TryAddWithoutValidation("X-Agent-Secret",id!.AgentSecret);return c;
    }

    async Task<AgentIdentity> Enroll(string? existingAgentId,string? existingAgentSecret,CancellationToken ct)
    {
        if(!IsValidBootstrap(enrollmentToken))throw new InvalidOperationException("Agent enrollment/re-enrollment requires a protected bootstrap token. Re-run install-agent.ps1 with -EnrollmentToken.");
        var (ip,mac)=InventoryCollector.PrimaryNetwork();using var c=factory.CreateClient("server");c.BaseAddress=new Uri(settings.ServerUrl.TrimEnd('/')+"/");
        var req=new AgentEnrollRequest(enrollmentToken,Environment.MachineName,string.IsNullOrWhiteSpace(settings.DisplayName)?Environment.MachineName:settings.DisplayName,mac,ip,CurrentVersion(),existingAgentId,settings.SiteCode,existingAgentSecret);
        using var r=await c.PostAsJsonAsync("api/agent/enroll",req,ct);r.EnsureSuccessStatusCode();
        var e=await r.Content.ReadFromJsonAsync<AgentEnrollResponse>(cancellationToken:ct)??throw new InvalidOperationException("Empty enrollment");
        var result=new AgentIdentity(e.DeviceId,e.AgentId,e.AgentSecret,settings.ServerUrl,settings.SiteCode);store.Save(result);return result;
    }

    async Task Heartbeat(CancellationToken ct)
    {
        var (ip,mac)=InventoryCollector.PrimaryNetwork();var metrics=await collector.MetricsAsync(ct);var win=WindowsProductInfo();var hb=new HeartbeatDto(ip,mac,Environment.MachineName,win.Name??Environment.OSVersion.Platform.ToString(),win.Version??Environment.OSVersion.VersionString,CurrentVersion(),metrics,win.IsServer,CurrentPlatform());
        using var c=Client();using var r=await c.PostAsJsonAsync($"api/agent/{id!.AgentId}/heartbeat",hb,ct);r.EnsureSuccessStatusCode();
    }

    async Task Inventory(CancellationToken ct)
    {
        var payload=await collector.CollectAsync(ct);using var doc=JsonDocument.Parse(JsonSerializer.Serialize(payload));var dto=new SnapshotDto(DateTimeOffset.UtcNow,doc.RootElement.Clone());
        using var c=Client();using var r=await c.PostAsJsonAsync($"api/agent/{id!.AgentId}/snapshot",dto,ct);r.EnsureSuccessStatusCode();
    }

    async Task ProcessCommands(CancellationToken ct)
    {
        using var c=Client();var cmds=await c.GetFromJsonAsync<List<RemoteCommand>>($"api/agent/{id!.AgentId}/commands",ct)??[];
        foreach(var cmd in cmds)
        {
            var isUpdate=cmd.Type.Equals("UpdateAgent",StringComparison.OrdinalIgnoreCase);
            var seconds=cmd.Type.Equals("InstallPackage",StringComparison.OrdinalIgnoreCase)||isUpdate?settings.PackageTimeoutSeconds:settings.CommandTimeoutSeconds;
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(seconds,10,7200)));
            using var leaseCts=CancellationTokenSource.CreateLinkedTokenSource(ct);
            var leaseState=new CommandLeaseState();
            var leaseTask=KeepCommandLeaseAlive(cmd,c,leaseCts.Token,timeout,leaseState);
            CommandResultDto result;string? applyUpdateScript=null;string? targetVersion=null;
            try
            {
                if(cmd.Type.Equals("InstallPackage",StringComparison.OrdinalIgnoreCase))result=await InstallPackage(cmd,c,timeout.Token);
                else if(isUpdate){var staged=await StageSelfUpdate(cmd,c,timeout.Token);result=staged.Result;applyUpdateScript=staged.ApplyScript;targetVersion=GetArgument(cmd.Arguments,"version");}
                else result=await executor.Execute(cmd,timeout.Token);
            }
            catch(OperationCanceledException) when(!ct.IsCancellationRequested){result=new(cmd.Id,false,124,"Command timed out");}
            finally
            {
                leaseCts.Cancel();
                try{await leaseTask;}catch(OperationCanceledException) when(leaseCts.IsCancellationRequested){}
            }
            if(leaseState.Lost)
            {
                log.LogWarning("Command {CommandId} finished after its server lease was rejected; stale result is discarded",cmd.Id);
                continue;
            }

            if(isUpdate&&result.Success&&applyUpdateScript is not null&&!string.IsNullOrWhiteSpace(targetVersion))
            {
                using var stagedResponse=await c.PostAsJsonAsync($"api/agent/{id.AgentId}/commands/{cmd.Id}/staged",new{dispatchToken=cmd.DispatchToken},ct);
                if(stagedResponse.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden)
                {
                    log.LogWarning("Server rejected staged update command {CommandId} with {Status}; updater will not run",cmd.Id,stagedResponse.StatusCode);
                    continue;
                }
                stagedResponse.EnsureSuccessStatusCode();
                SavePendingUpdate(new PendingUpdateConfirmation(cmd.Id,cmd.DispatchToken,targetVersion,DateTimeOffset.UtcNow));
                try
                {
                    log.LogWarning("Agent update {CommandId} is staged and acknowledged; starting detached updater",cmd.Id);
                    StartDetachedPowerShell(applyUpdateScript);
                    return;
                }
                catch(Exception ex)
                {
                    DeletePendingUpdate();
                    var failed=new CommandResultDto(cmd.Id,false,1,"Could not start staged updater: "+ex.Message,cmd.DispatchToken);
                    using var failureResponse=await c.PostAsJsonAsync($"api/agent/{id.AgentId}/commands/result",failed,ct);
                    if(failureResponse.StatusCode is not (HttpStatusCode.Conflict or HttpStatusCode.Forbidden))failureResponse.EnsureSuccessStatusCode();
                    throw;
                }
            }

            result=result with { DispatchToken=cmd.DispatchToken };
            using var r=await c.PostAsJsonAsync($"api/agent/{id.AgentId}/commands/result",result,ct);
            if(r.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden)
            {
                log.LogWarning("Server rejected stale result for command {CommandId} with {Status}; result is discarded",cmd.Id,r.StatusCode);
                continue;
            }
            r.EnsureSuccessStatusCode();
            if(cmd.Type.Equals("ForceInventory",StringComparison.OrdinalIgnoreCase)&&result.Success){await Inventory(ct);lastInventory=DateTimeOffset.UtcNow;}
        }
    }

    async Task ConfirmPendingUpdate(CancellationToken ct)
    {
        var pending=LoadPendingUpdate();if(pending is null||id is null)return;
        var statusPath=UpdateStatusPath(pending.CommandId);string status;
        if(File.Exists(statusPath)){try{status=(await File.ReadAllTextAsync(statusPath,ct)).Trim();}catch(Exception ex){log.LogWarning(ex,"Could not read Agent update apply-status marker {Path}",statusPath);return;}}
        else if(DateTimeOffset.UtcNow-pending.CreatedAt>TimeSpan.FromHours(2))status="failed: updater did not produce an apply-status marker within two hours";
        else
        {
            // The replacement service can start before the detached updater has written its stability marker.
            // Keep the staged command alive during that window instead of letting server recovery race the updater.
            try
            {
                using var c=Client();using var lease=await c.PostAsJsonAsync($"api/agent/{id.AgentId}/commands/{pending.CommandId}/heartbeat",new{dispatchToken=pending.DispatchToken},ct);
                if(lease.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden)
                {
                    log.LogWarning("Pending Agent update lease {CommandId} is stale ({Status}); dropping local receipt",pending.CommandId,lease.StatusCode);
                    DeletePendingUpdate();CleanupUpdateArtifacts(pending.CommandId);return;
                }
                lease.EnsureSuccessStatusCode();
            }
            catch(HttpRequestException ex){log.LogWarning(ex,"Could not refresh pending Agent update lease {CommandId}; receipt retained",pending.CommandId);}
            return;
        }
        var applied=status.Equals("success",StringComparison.OrdinalIgnoreCase);
        var active=applied&&string.Equals(CurrentVersion(),pending.TargetVersion,StringComparison.OrdinalIgnoreCase);
        var result=new CommandResultDto(pending.CommandId,active,active?0:1,active?$"Agent update confirmed at version {CurrentVersion()}":$"Agent update not confirmed: status={status}; running={CurrentVersion()}; target={pending.TargetVersion}",pending.DispatchToken);
        try
        {
            using var c=Client();using var r=await c.PostAsJsonAsync($"api/agent/{id.AgentId}/commands/result",result,ct);
            if(r.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden)
            {
                log.LogWarning("Pending update confirmation {CommandId} is stale ({Status}); dropping local receipt",pending.CommandId,r.StatusCode);
                DeletePendingUpdate();CleanupUpdateArtifacts(pending.CommandId);return;
            }
            r.EnsureSuccessStatusCode();DeletePendingUpdate();CleanupUpdateArtifacts(pending.CommandId);
            log.LogInformation(active?"Agent update {CommandId} confirmed successfully":"Agent update {CommandId} reported rollback/failed apply",pending.CommandId);
        }
        catch(HttpRequestException ex){log.LogWarning(ex,"Could not confirm pending Agent update {CommandId}; receipt retained for retry",pending.CommandId);}
    }

    static string? GetArgument(JsonElement args,string key)=>args.ValueKind==JsonValueKind.Object&&args.TryGetProperty(key,out var value)?value.GetString():null;

    async Task KeepCommandLeaseAlive(RemoteCommand cmd,HttpClient c,CancellationToken ct,CancellationTokenSource executionCts,CommandLeaseState leaseState)
    {
        while(!ct.IsCancellationRequested)
        {
            try
            {
                using var r=await c.PostAsJsonAsync($"api/agent/{id!.AgentId}/commands/{cmd.Id}/heartbeat",new{dispatchToken=cmd.DispatchToken},ct);
                if(r.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
                {
                    log.LogWarning("Command lease {CommandId} was rejected with {Status}; cancelling stale local execution",cmd.Id,r.StatusCode);
                    leaseState.Lost=true;
                    executionCts.Cancel();
                    return;
                }
                r.EnsureSuccessStatusCode();
                await Task.Delay(TimeSpan.FromSeconds(30),ct);
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}
            catch(Exception ex)
            {
                log.LogWarning(ex,"Could not refresh command lease {CommandId}; execution continues but a long outage may expire the lease",cmd.Id);
                try{await Task.Delay(TimeSpan.FromSeconds(15),ct);}catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}
            }
        }
    }

    async Task<CommandResultDto> InstallPackage(RemoteCommand cmd,HttpClient c,CancellationToken ct)
    {
        string? path=null;
        try
        {
            string? A(string k)=>cmd.Arguments.ValueKind==JsonValueKind.Object&&cmd.Arguments.TryGetProperty(k,out var v)?v.GetString():null;
            var packageId=A("packageId")??throw new InvalidOperationException("packageId required");var type=(A("packageType")??"").ToUpperInvariant();var fileName=Path.GetFileName(A("fileName")??"package.bin");var expected=(A("sha256")??"").ToUpperInvariant();var silent=A("silentArgs")??"";
            var dir=Path.Combine(Path.GetTempPath(),"CompanyMonitor","packages");Directory.CreateDirectory(dir);path=Path.Combine(dir,Guid.NewGuid()+"-"+fileName);
            using(var response=await c.GetAsync($"api/agent/{id!.AgentId}/packages/{packageId}?commandId={cmd.Id}&dispatchToken={Uri.EscapeDataString(cmd.DispatchToken)}",HttpCompletionOption.ResponseHeadersRead,ct)){response.EnsureSuccessStatusCode();await using var input=await response.Content.ReadAsStreamAsync(ct);await using var output=File.Create(path);await input.CopyToAsync(output,ct);}
            await using(var fs=File.OpenRead(path)){var actual=Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(fs,ct));if(!actual.Equals(expected,StringComparison.OrdinalIgnoreCase))return new(cmd.Id,false,3,$"SHA256 mismatch: {actual}");}
            var psi=new System.Diagnostics.ProcessStartInfo{UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
            if(type=="MSI"){psi.FileName="msiexec.exe";psi.ArgumentList.Add("/i");psi.ArgumentList.Add(path);psi.ArgumentList.Add("/qn");psi.ArgumentList.Add("/norestart");}
            else if(type=="EXE")psi.FileName=path;
            else return new(cmd.Id,false,2,"Unsupported package type");
            foreach(var arg in SplitArgs(silent))psi.ArgumentList.Add(arg);
            using var p=System.Diagnostics.Process.Start(psi)??throw new InvalidOperationException("Installer did not start");
            using var reg=ct.Register(()=>{try{if(!p.HasExited)p.Kill(true);}catch{}});
            var stdoutTask=p.StandardOutput.ReadToEndAsync(ct);var stderrTask=p.StandardError.ReadToEndAsync(ct);await p.WaitForExitAsync(ct);var stdout=await stdoutTask;var stderr=await stderrTask;
            var ok=p.ExitCode is 0 or 1641 or 3010;return new(cmd.Id,ok,p.ExitCode,Trim((stdout+"\n"+stderr).Trim()));
        }
        catch(Exception ex) when(ex is not OperationCanceledException){return new(cmd.Id,false,1,Trim(ex.ToString()));}
        finally{if(path is not null)try{File.Delete(path);}catch{}}
    }


    sealed record PendingUpdateConfirmation(Guid CommandId,string DispatchToken,string TargetVersion,DateTimeOffset CreatedAt);
    string PendingUpdatePath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"CompanyMonitor","InfraControl","pending-update.dat");
    string UpdateRootPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"CompanyMonitor","InfraControl","updates");
    string UpdateStatusPath(Guid commandId)=>Path.Combine(UpdateRootPath,"status-"+commandId.ToString("N")+".txt");
    void DeleteUpdateStatus(Guid commandId){try{var p=UpdateStatusPath(commandId);if(File.Exists(p))File.Delete(p);}catch(Exception ex){log.LogWarning(ex,"Could not remove Agent update apply-status marker");}}
    void CleanupUpdateArtifacts(Guid commandId)
    {
        try
        {
            var token=commandId.ToString("N");DeleteUpdateStatus(commandId);
            var stage=Path.Combine(UpdateRootPath,"stage-"+token);if(Directory.Exists(stage))Directory.Delete(stage,true);
            var apply=Path.Combine(UpdateRootPath,"apply-"+token+".ps1");if(File.Exists(apply))File.Delete(apply);
            var zip=Path.Combine(UpdateRootPath,token+".zip");if(File.Exists(zip))File.Delete(zip);
        }
        catch(Exception ex){log.LogWarning(ex,"Could not clean Agent update staging artifacts for {CommandId}",commandId);}
    }

    void SavePendingUpdate(PendingUpdateConfirmation pending)
    {
        var path=PendingUpdatePath;Directory.CreateDirectory(Path.GetDirectoryName(path)!);var bytes=JsonSerializer.SerializeToUtf8Bytes(pending);if(OperatingSystem.IsWindows())bytes=ProtectedData.Protect(bytes,null,DataProtectionScope.LocalMachine);var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllBytes(tmp,bytes);File.Move(tmp,path,true);}finally{try{if(File.Exists(tmp))File.Delete(tmp);}catch{}}
    }

    PendingUpdateConfirmation? LoadPendingUpdate()
    {
        try{if(!File.Exists(PendingUpdatePath))return null;var bytes=File.ReadAllBytes(PendingUpdatePath);if(OperatingSystem.IsWindows())bytes=ProtectedData.Unprotect(bytes,null,DataProtectionScope.LocalMachine);return JsonSerializer.Deserialize<PendingUpdateConfirmation>(bytes);}catch(Exception ex){log.LogWarning(ex,"Pending Agent update receipt is unreadable; removing it");DeletePendingUpdate();return null;}
    }
    void DeletePendingUpdate(){try{if(File.Exists(PendingUpdatePath))File.Delete(PendingUpdatePath);}catch(Exception ex){log.LogWarning(ex,"Could not remove pending Agent update receipt");}}

    async Task<(CommandResultDto Result,string? ApplyScript)> StageSelfUpdate(RemoteCommand cmd,HttpClient c,CancellationToken ct)
    {
        string? zipPath=null,stage=null;
        try
        {
            string? A(string k)=>cmd.Arguments.ValueKind==JsonValueKind.Object&&cmd.Arguments.TryGetProperty(k,out var v)?v.GetString():null;
            var packageId=A("packageId")??throw new InvalidOperationException("packageId required");var expected=(A("sha256")??"").ToUpperInvariant();var version=A("version")??"unknown";var platform=A("platform")??"";
            if(!platform.Equals(CurrentPlatform(),StringComparison.OrdinalIgnoreCase))return(new(cmd.Id,false,2,$"Update platform mismatch: {platform} != {CurrentPlatform()}"),null);
            var root=UpdateRootPath;Directory.CreateDirectory(root);var token=cmd.Id.ToString("N");zipPath=Path.Combine(root,token+".zip");stage=Path.Combine(root,"stage-"+token);var statusPath=UpdateStatusPath(cmd.Id);DeleteUpdateStatus(cmd.Id);if(Directory.Exists(stage))Directory.Delete(stage,true);Directory.CreateDirectory(stage);
            using(var response=await c.GetAsync($"api/agent/{id!.AgentId}/updates/{packageId}?commandId={cmd.Id}&dispatchToken={Uri.EscapeDataString(cmd.DispatchToken)}",HttpCompletionOption.ResponseHeadersRead,ct)){response.EnsureSuccessStatusCode();await using var input=await response.Content.ReadAsStreamAsync(ct);await using var output=File.Create(zipPath);await input.CopyToAsync(output,ct);}
            await using(var fs=File.OpenRead(zipPath)){var actual=Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(fs,ct));if(!actual.Equals(expected,StringComparison.OrdinalIgnoreCase))return(new(cmd.Id,false,3,$"Update SHA256 mismatch: {actual}"),null);}
            EnsureUpdateDiskSpace(zipPath,root);
            ExtractUpdateArchive(zipPath,stage,"CompanyMonitor.InfraControl.Agent.exe");
            var script=BuildWindowsUpdateScript(stage,version,statusPath);var scriptPath=Path.Combine(root,"apply-"+token+".ps1");await File.WriteAllTextAsync(scriptPath,script,ct);
            return(new(cmd.Id,true,0,$"Agent {version} update staged; service replacement scheduled"),scriptPath);
        }
        catch(Exception ex) when(ex is not OperationCanceledException){if(stage is not null)try{if(Directory.Exists(stage))Directory.Delete(stage,true);}catch{}return(new(cmd.Id,false,1,Trim(ex.ToString())),null);}
        finally{if(zipPath is not null)try{File.Delete(zipPath);}catch{}}
    }

    static void EnsureUpdateDiskSpace(string zipPath,string root)
    {
        using var zip=ZipFile.OpenRead(zipPath);var expanded=zip.Entries.Sum(x=>x.Length);if(expanded>1L*1024*1024*1024)throw new InvalidDataException("Expanded update exceeds 1 GiB");var driveRoot=Path.GetPathRoot(Path.GetFullPath(root));if(string.IsNullOrWhiteSpace(driveRoot))return;var drive=new DriveInfo(driveRoot);var required=expanded+new FileInfo(zipPath).Length+256L*1024*1024;if(drive.AvailableFreeSpace<required)throw new IOException($"Insufficient disk space for update staging: need {required} bytes, available {drive.AvailableFreeSpace}");
    }

    static void ExtractUpdateArchive(string zipPath,string destination,string requiredExe)
    {
        using var zip=ZipFile.OpenRead(zipPath);var root=Path.GetFullPath(destination)+Path.DirectorySeparatorChar;var found=false;long total=0;
        foreach(var entry in zip.Entries)
        {
            total+=entry.Length;if(total>1L*1024*1024*1024)throw new InvalidDataException("Expanded update exceeds 1 GiB");var target=Path.GetFullPath(Path.Combine(destination,entry.FullName));if(!target.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Unsafe update archive path");if(string.IsNullOrEmpty(entry.Name)){Directory.CreateDirectory(target);continue;}Directory.CreateDirectory(Path.GetDirectoryName(target)!);entry.ExtractToFile(target,true);if(string.Equals(entry.FullName.Replace('\\','/'),requiredExe,StringComparison.OrdinalIgnoreCase))found=true;
        }
        if(!found)throw new InvalidDataException($"Update archive must contain {requiredExe} at archive root");
    }

    static string BuildWindowsUpdateScript(string stage,string version,string statusPath)
    {
        static string Q(string v)=>v.Replace("'","''");var install=AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);var backup=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"CompanyMonitor","InfraControl","updates","backup-agent-"+DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
        return $@"$ErrorActionPreference='Stop'
Start-Sleep -Seconds 4
$service='CompanyMonitorInfraAgent'
$install='{Q(install)}'
$stage='{Q(stage)}'
$backup='{Q(backup)}'
$status='{Q(statusPath)}'
try {{
  Stop-Service -Name $service -Force -ErrorAction SilentlyContinue
  Start-Sleep -Seconds 2
  New-Item -ItemType Directory -Force $backup | Out-Null
  Copy-Item -Path (Join-Path $install '*') -Destination $backup -Recurse -Force
  Get-ChildItem -LiteralPath $install -Force | Remove-Item -Recurse -Force
  Copy-Item -Path (Join-Path $stage '*') -Destination $install -Recurse -Force
  if(Test-Path (Join-Path $backup 'appsettings.json')){{Copy-Item (Join-Path $backup 'appsettings.json') (Join-Path $install 'appsettings.json') -Force}}
  Start-Service -Name $service
  Start-Sleep -Seconds 12
  if((Get-Service -Name $service).Status -ne 'Running'){{throw 'Updated Agent service did not remain Running'}}
  Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
  Set-Content -LiteralPath $status -Value 'success' -Encoding ASCII
  Get-ChildItem -LiteralPath (Split-Path $backup -Parent) -Directory -Filter 'backup-agent-*' | Sort-Object LastWriteTimeUtc -Descending | Select-Object -Skip 2 | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
  exit 0
}} catch {{
  try {{Stop-Service -Name $service -Force -ErrorAction SilentlyContinue}} catch {{}}
  try {{Get-ChildItem -LiteralPath $install -Force | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue; Copy-Item -Path (Join-Path $backup '*') -Destination $install -Recurse -Force; Start-Service -Name $service}} catch {{}}
  try {{Set-Content -LiteralPath $status -Value ('failed: ' + $_.Exception.Message) -Encoding ASCII}} catch {{}}
  exit 1
}}";
    }

    static void StartDetachedPowerShell(string scriptPath)
    {
        var psi=new ProcessStartInfo{FileName="powershell.exe",UseShellExecute=false,CreateNoWindow=true};psi.ArgumentList.Add("-NoProfile");psi.ArgumentList.Add("-NonInteractive");psi.ArgumentList.Add("-ExecutionPolicy");psi.ArgumentList.Add("Bypass");psi.ArgumentList.Add("-File");psi.ArgumentList.Add(scriptPath);Process.Start(psi);
    }

    static string CurrentPlatform()=>OperatingSystem.IsWindows()&&RuntimeInformation.OSArchitecture==Architecture.X64?"win-x64":"unsupported";

    static string CurrentVersion()=>Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]??Assembly.GetExecutingAssembly().GetName().Version?.ToString()??"unknown";

    static TimeSpan RetryDelay(int failures)
    {
        var exp=Math.Min(6,Math.Max(0,failures-1));
        var seconds=Math.Min(300,5*(1<<exp));
        return TimeSpan.FromSeconds(seconds+Random.Shared.NextDouble()*Math.Min(10,seconds*.2));
    }

    static bool IsValidBootstrap(string? value)=>!string.IsNullOrWhiteSpace(value)&&value.Length>=24&&!value.Contains("CHANGE-ME",StringComparison.OrdinalIgnoreCase)&&!value.Contains("replace-with",StringComparison.OrdinalIgnoreCase);

    static (string? Name,string? Version,bool IsServer) WindowsProductInfo()
    {
        if(!OperatingSystem.IsWindows())return(null,null,false);
        try
        {
            const string key=@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            var name=Microsoft.Win32.Registry.GetValue(key,"ProductName",null)?.ToString();
            var display=Microsoft.Win32.Registry.GetValue(key,"DisplayVersion",null)?.ToString();
            var build=Microsoft.Win32.Registry.GetValue(key,"CurrentBuildNumber",null)?.ToString();
            var version=string.Join(" ",new[]{display,build is null?null:$"build {build}"}.Where(x=>!string.IsNullOrWhiteSpace(x)));
            return(name,string.IsNullOrWhiteSpace(version)?null:version,name?.Contains("Server",StringComparison.OrdinalIgnoreCase)==true);
        }
        catch{return(null,null,false);}
    }

    sealed class CommandLeaseState { public volatile bool Lost; }

    static IEnumerable<string> SplitArgs(string value)
    {
        var current=new System.Text.StringBuilder();var quoted=false;for(var i=0;i<value.Length;i++){var ch=value[i];if(ch=='\"'){quoted=!quoted;continue;}if(char.IsWhiteSpace(ch)&&!quoted){if(current.Length>0){yield return current.ToString();current.Clear();}}else current.Append(ch);}if(current.Length>0)yield return current.ToString();
    }
    static string Trim(string value)=>value.Length<=65535?value:value[..65535];
}
