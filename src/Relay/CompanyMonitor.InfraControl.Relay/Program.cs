using System.Reflection;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using CompanyMonitor.InfraControl.Relay.Models;
using CompanyMonitor.InfraControl.Relay.Services;
using Microsoft.Extensions.Options;

var builder=Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(o=>o.ServiceName="CompanyMonitorInfraRelay");
builder.Services.AddSystemd();
builder.Services.Configure<RelaySettings>(builder.Configuration.GetSection("Relay"));
builder.Services.AddSingleton<SnmpClient>();
builder.Services.AddSingleton<NetworkScanner>();
builder.Services.AddSingleton<SnmpPoller>();
builder.Services.AddHttpClient("server",c=>c.Timeout=TimeSpan.FromSeconds(30)).ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler{AllowAutoRedirect=false});
builder.Services.AddHostedService<RelayWorker>();
await builder.Build().RunAsync();

sealed class RelayWorker(IOptions<RelaySettings> options,IHttpClientFactory factory,NetworkScanner scanner,SnmpPoller poller,ILogger<RelayWorker> log):BackgroundService
{
    readonly RelaySettings s=options.Value;
    static readonly JsonSerializerOptions JsonOptions=new(JsonSerializerDefaults.Web){Converters={new JsonStringEnumConverter()}};
    RelayState? state;
    string enrollmentToken="";
    string snmpCommunity="";
    DateTimeOffset lastDiscovery=DateTimeOffset.MinValue,lastSnmp=DateTimeOffset.MinValue,lastPresence=DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        enrollmentToken=await LoadEnrollmentToken(ct)??s.EnrollmentToken;
        snmpCommunity=await LoadSnmpCommunity(ct)??s.SnmpCommunity;
        ValidateSettings();
        if(!File.Exists(BootstrapPath)&&IsValidBootstrap(s.EnrollmentToken))
        {
            await SaveEnrollmentToken(s.EnrollmentToken,ct);
            enrollmentToken=s.EnrollmentToken;
            log.LogWarning("Relay enrollment bootstrap token was migrated to protected/root-only storage. Remove the plaintext Relay:EnrollmentToken value from the deployed configuration.");
        }
        if(!File.Exists(SnmpCommunityPath)&&IsValidSnmpCommunity(s.SnmpCommunity))
        {
            await SaveSnmpCommunity(s.SnmpCommunity,ct);
            snmpCommunity=s.SnmpCommunity;
            log.LogWarning("Relay SNMP community was migrated to protected/root-only storage. Remove the plaintext Relay:SnmpCommunity value from the deployed configuration.");
        }
        var failures=0;
        Guid? pendingExistingRelayId=null;
        string? pendingExistingRelaySecret=null;
        while(!ct.IsCancellationRequested)
        {
            try
            {
                if(state is null)
                {
                    state=await LoadOrEnroll(pendingExistingRelayId,pendingExistingRelaySecret,ct);
                    pendingExistingRelayId=null;pendingExistingRelaySecret=null;
                    log.LogInformation("Relay {Name} enrolled/loaded successfully",s.Name);
                }
                // Publish the actually running Relay version before confirming a staged self-update.
                await Post($"/api/relay/{state.RelayId}/heartbeat",new RelayHeartbeatDto(CurrentVersion(),CurrentPlatform(),Capabilities()),ct);
                await ConfirmPendingUpdate(ct);
                await ProcessCommands(ct);
                if(DateTimeOffset.UtcNow-lastPresence>TimeSpan.FromSeconds(Math.Max(15,s.PresencePollSeconds)))
                {
                    await PollPresence(ct);lastPresence=DateTimeOffset.UtcNow;
                }
                if(DateTimeOffset.UtcNow-lastDiscovery>TimeSpan.FromMinutes(Math.Max(1,s.DiscoveryMinutes)))
                {
                    await Discover(ct);lastDiscovery=DateTimeOffset.UtcNow;
                }
                if(DateTimeOffset.UtcNow-lastSnmp>TimeSpan.FromSeconds(Math.Max(30,s.SnmpPollSeconds)))
                {
                    await PollManaged(ct);lastSnmp=DateTimeOffset.UtcNow;
                }
                failures=0;
            }
            catch(HttpRequestException ex) when(ex.StatusCode==HttpStatusCode.Unauthorized)
            {
                log.LogWarning("Relay secret rejected by server; identity will be re-enrolled using the persisted RelayId");
                pendingExistingRelayId=state?.RelayId??pendingExistingRelayId;pendingExistingRelaySecret=state?.RelaySecret??pendingExistingRelaySecret;
                state=null;failures++;
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}
            catch(Exception ex)
            {
                failures++;
                log.LogError(ex,state is null?"Relay enrollment/reconnect failed":"Relay cycle failed");
            }
            try{await Task.Delay(failures>0||state is null?RetryDelay(failures):TimeSpan.FromSeconds(10),ct);}
            catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}
        }
    }

    void ValidateSettings()
    {
        if(!Uri.TryCreate(s.ServerUrl,UriKind.Absolute,out var uri)||uri.Scheme is not ("http" or "https"))throw new InvalidOperationException("Relay:ServerUrl must be an absolute HTTP/HTTPS URL");
        if(uri.Scheme!="https"&&!s.AllowInsecureHttp)throw new InvalidOperationException("Relay:ServerUrl must use HTTPS. Set Relay:AllowInsecureHttp=true only for an isolated test environment.");
        if(string.IsNullOrWhiteSpace(s.SiteCode))throw new InvalidOperationException("Relay:SiteCode is required");
        if(s.Subnets.Count==0)throw new InvalidOperationException("Relay:Subnets must contain at least one CIDR");
        foreach(var subnet in s.Subnets)ValidateSubnet(subnet);
        if(s.MaxDiscoveryHosts is <1 or >65536)throw new InvalidOperationException("Relay:MaxDiscoveryHosts must be between 1 and 65536");
        if(s.DiscoveryConcurrency is <1 or >256)throw new InvalidOperationException("Relay:DiscoveryConcurrency must be between 1 and 256");
        if(s.PollConcurrency is <1 or >32)throw new InvalidOperationException("Relay:PollConcurrency must be between 1 and 32");
        if(s.PresencePollSeconds is <15 or >3600)throw new InvalidOperationException("Relay:PresencePollSeconds must be between 15 and 3600");
        if(s.PresenceConcurrency is <1 or >128)throw new InvalidOperationException("Relay:PresenceConcurrency must be between 1 and 128");
        if(!IsValidSnmpCommunity(snmpCommunity))throw new InvalidOperationException("Relay SNMP community is missing. Configure protected SnmpCommunityFile or a non-placeholder Relay:SnmpCommunity for one-time migration.");
    }

    HttpClient Client()
    {
        var c=factory.CreateClient("server");
        c.BaseAddress=new Uri(s.ServerUrl.TrimEnd('/')+"/");
        if(state!=null)c.DefaultRequestHeaders.TryAddWithoutValidation("X-Relay-Secret",state.RelaySecret);
        return c;
    }

    async Task<RelayState> LoadOrEnroll(Guid? existingRelayId,string? existingRelaySecret,CancellationToken ct)
    {
        if(existingRelayId is null&&File.Exists(StatePath))
        {
            try
            {
                var bytes=await File.ReadAllBytesAsync(StatePath,ct);
                RelayState? loaded=null;
                if(OperatingSystem.IsWindows())
                {
                    try{loaded=JsonSerializer.Deserialize<RelayState>(ProtectedData.Unprotect(bytes,null,DataProtectionScope.LocalMachine));}
                    catch(CryptographicException)
                    {
                        // Migrate a legacy plaintext state file once, then immediately protect it.
                        loaded=JsonSerializer.Deserialize<RelayState>(bytes);
                        if(loaded is not null)await SaveState(loaded,ct);
                    }
                }
                else loaded=JsonSerializer.Deserialize<RelayState>(bytes);
                if(loaded!=null)
                {
                    var legacyIdentity=string.IsNullOrWhiteSpace(loaded.Name)||string.IsNullOrWhiteSpace(loaded.SiteCode);
                    if(legacyIdentity)
                    {
                        loaded=loaded with { Name=s.Name, SiteCode=s.SiteCode };
                        await SaveState(loaded,ct);
                        return loaded;
                    }
                    if(string.Equals(loaded.Name,s.Name,StringComparison.OrdinalIgnoreCase)&&string.Equals(loaded.SiteCode,s.SiteCode,StringComparison.OrdinalIgnoreCase))return loaded;
                    existingRelayId=loaded.RelayId;existingRelaySecret=loaded.RelaySecret;
                    log.LogInformation("Relay configuration identity changed; re-enrolling RelayId {RelayId} from {OldName}/{OldSite} to {NewName}/{NewSite}",loaded.RelayId,loaded.Name,loaded.SiteCode,s.Name,s.SiteCode);
                }
            }
            catch(Exception ex){log.LogWarning(ex,"Relay state file is invalid; a new identity will be enrolled");}
        }
        if(!IsValidBootstrap(enrollmentToken))throw new InvalidOperationException("Relay enrollment/re-enrollment requires a protected/root-only bootstrap token. Re-run the Relay installer with ENROLLMENT_TOKEN/-EnrollmentToken.");
        using var c=Client();
        var req=new RelayEnrollRequest(enrollmentToken,s.Name,s.SiteCode,CurrentVersion(),Capabilities(),existingRelayId,existingRelaySecret);
        using var r=await c.PostAsJsonAsync("api/relay/enroll",req,ct);r.EnsureSuccessStatusCode();
        var e=await r.Content.ReadFromJsonAsync<RelayEnrollResponse>(cancellationToken:ct)??throw new InvalidOperationException("Empty relay enrollment");
        var st=new RelayState(e.RelayId,e.RelaySecret,s.Name,s.SiteCode);
        await SaveState(st,ct);
        return st;
    }

    async Task SaveState(RelayState st,CancellationToken ct)
    {
        var dir=Path.GetDirectoryName(StatePath);if(!string.IsNullOrWhiteSpace(dir))Directory.CreateDirectory(dir);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(st);
        if(OperatingSystem.IsWindows())bytes=ProtectedData.Protect(bytes,null,DataProtectionScope.LocalMachine);
        var tmp=StatePath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            await File.WriteAllBytesAsync(tmp,bytes,ct);
            File.Move(tmp,StatePath,true);
            if(!OperatingSystem.IsWindows())
            {
                try{File.SetUnixFileMode(StatePath,UnixFileMode.UserRead|UnixFileMode.UserWrite);}catch(Exception ex){log.LogWarning(ex,"Could not restrict relay state file permissions");}
            }
        }
        finally{try{if(File.Exists(tmp))File.Delete(tmp);}catch{}}
    }

    string StatePath=>ResolvePath(s.StateFile);
    string BootstrapPath=>ResolvePath(s.BootstrapTokenFile);
    string SnmpCommunityPath=>ResolvePath(s.SnmpCommunityFile);

    async Task<string?> LoadEnrollmentToken(CancellationToken ct)
    {
        try
        {
            if(!File.Exists(BootstrapPath))return null;
            var bytes=await File.ReadAllBytesAsync(BootstrapPath,ct);
            if(OperatingSystem.IsWindows())bytes=ProtectedData.Unprotect(bytes,null,DataProtectionScope.LocalMachine);
            return System.Text.Encoding.UTF8.GetString(bytes);
        }
        catch(Exception ex){log.LogWarning(ex,"Could not read Relay bootstrap token");return null;}
    }

    async Task SaveEnrollmentToken(string token,CancellationToken ct)
    {
        var dir=Path.GetDirectoryName(BootstrapPath);if(!string.IsNullOrWhiteSpace(dir))Directory.CreateDirectory(dir);
        var bytes=System.Text.Encoding.UTF8.GetBytes(token);
        if(OperatingSystem.IsWindows())bytes=ProtectedData.Protect(bytes,null,DataProtectionScope.LocalMachine);
        var tmp=BootstrapPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            await File.WriteAllBytesAsync(tmp,bytes,ct);
            File.Move(tmp,BootstrapPath,true);
            if(!OperatingSystem.IsWindows())File.SetUnixFileMode(BootstrapPath,UnixFileMode.UserRead|UnixFileMode.UserWrite);
        }
        finally{try{if(File.Exists(tmp))File.Delete(tmp);}catch{}}
    }

    async Task<string?> LoadSnmpCommunity(CancellationToken ct)
    {
        try
        {
            if(!File.Exists(SnmpCommunityPath))return null;
            var bytes=await File.ReadAllBytesAsync(SnmpCommunityPath,ct);
            if(OperatingSystem.IsWindows())bytes=ProtectedData.Unprotect(bytes,null,DataProtectionScope.LocalMachine);
            return System.Text.Encoding.UTF8.GetString(bytes);
        }
        catch(Exception ex){log.LogWarning(ex,"Could not read protected Relay SNMP community");return null;}
    }

    async Task SaveSnmpCommunity(string community,CancellationToken ct)
    {
        var dir=Path.GetDirectoryName(SnmpCommunityPath);if(!string.IsNullOrWhiteSpace(dir))Directory.CreateDirectory(dir);
        var bytes=System.Text.Encoding.UTF8.GetBytes(community);
        if(OperatingSystem.IsWindows())bytes=ProtectedData.Protect(bytes,null,DataProtectionScope.LocalMachine);
        var tmp=SnmpCommunityPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            await File.WriteAllBytesAsync(tmp,bytes,ct);
            File.Move(tmp,SnmpCommunityPath,true);
            if(!OperatingSystem.IsWindows())File.SetUnixFileMode(SnmpCommunityPath,UnixFileMode.UserRead|UnixFileMode.UserWrite);
        }
        finally{try{if(File.Exists(tmp))File.Delete(tmp);}catch{}}
    }

    static bool IsValidSnmpCommunity(string? value)=>!string.IsNullOrWhiteSpace(value)&&value.Length<=255&&value is not "CHANGE-ME" and not "replace-with-strong-community";

    static string ResolvePath(string path)=>Path.IsPathRooted(path)?Path.GetFullPath(path):Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,path));
    async Task ProcessCommands(CancellationToken ct)
    {
        using var c=Client();
        var cmds=await c.GetFromJsonAsync<List<RemoteCommand>>($"api/relay/{state!.RelayId}/commands",JsonOptions,ct)??[];
        foreach(var cmd in cmds)
        {
            var isUpdate=cmd.Type.Equals("UpdateRelay",StringComparison.OrdinalIgnoreCase);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            var commandTimeout=isUpdate?Math.Max(s.CommandTimeoutSeconds,1800):s.CommandTimeoutSeconds;
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(commandTimeout,10,7200)));
            using var leaseCts=CancellationTokenSource.CreateLinkedTokenSource(ct);
            var leaseState=new CommandLeaseState();
            var leaseTask=KeepCommandLeaseAlive(cmd,c,leaseCts.Token,timeout,leaseState);
            CommandResultDto result;string? applyUpdateScript=null;string? targetVersion=null;
            try
            {
                if(isUpdate){var staged=await StageSelfUpdate(cmd,c,timeout.Token);result=staged.Result;applyUpdateScript=staged.ApplyScript;targetVersion=GetArgument(cmd.Arguments,"version");}
                else result=await Execute(cmd,timeout.Token);
            }
            catch(OperationCanceledException) when(!ct.IsCancellationRequested){result=new(cmd.Id,false,124,"Relay command timed out");}catch(Exception ex){result=new(cmd.Id,false,1,Trim(ex.ToString()));}
            finally
            {
                leaseCts.Cancel();
                try{await leaseTask;}catch(OperationCanceledException) when(leaseCts.IsCancellationRequested){}
            }
            if(leaseState.Lost)
            {
                log.LogWarning("Relay command {CommandId} finished after its server lease was rejected; stale result is discarded",cmd.Id);
                continue;
            }

            if(isUpdate&&result.Success&&applyUpdateScript is not null&&!string.IsNullOrWhiteSpace(targetVersion))
            {
                using var stagedResponse=await c.PostAsJsonAsync($"api/relay/{state.RelayId}/commands/{cmd.Id}/staged",new{dispatchToken=cmd.DispatchToken},ct);
                if(stagedResponse.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden)
                {
                    log.LogWarning("Server rejected staged Relay update {CommandId} with {Status}; updater will not run",cmd.Id,stagedResponse.StatusCode);
                    continue;
                }
                stagedResponse.EnsureSuccessStatusCode();
                await SavePendingUpdate(new PendingUpdateConfirmation(cmd.Id,cmd.DispatchToken,targetVersion,DateTimeOffset.UtcNow),ct);
                try
                {
                    log.LogWarning("Relay update {CommandId} is staged and acknowledged; starting detached updater",cmd.Id);
                    StartDetachedUpdater(applyUpdateScript);
                    return;
                }
                catch(Exception ex)
                {
                    DeletePendingUpdate();
                    var failed=new CommandResultDto(cmd.Id,false,1,"Could not start staged updater: "+ex.Message,cmd.DispatchToken);
                    using var failureResponse=await c.PostAsJsonAsync($"api/relay/{state.RelayId}/commands/result",failed,ct);
                    if(failureResponse.StatusCode is not (HttpStatusCode.Conflict or HttpStatusCode.Forbidden))failureResponse.EnsureSuccessStatusCode();
                    throw;
                }
            }

            result=result with { DispatchToken=cmd.DispatchToken };
            using var r=await c.PostAsJsonAsync($"api/relay/{state.RelayId}/commands/result",result,ct);
            if(r.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden)
            {
                log.LogWarning("Server rejected stale Relay result for command {CommandId} with {Status}; result is discarded",cmd.Id,r.StatusCode);
                continue;
            }
            r.EnsureSuccessStatusCode();
        }
    }

    sealed record PendingUpdateConfirmation(Guid CommandId,string DispatchToken,string TargetVersion,DateTimeOffset CreatedAt);
    string PendingUpdatePath=>Path.Combine(UpdateRoot(),"pending-update.dat");
    string UpdateStatusPath(Guid commandId)=>Path.Combine(UpdateRoot(),"status-"+commandId.ToString("N")+".txt");
    void DeleteUpdateStatus(Guid commandId){try{var p=UpdateStatusPath(commandId);if(File.Exists(p))File.Delete(p);}catch(Exception ex){log.LogWarning(ex,"Could not remove Relay update apply-status marker");}}
    void CleanupUpdateArtifacts(Guid commandId)
    {
        try
        {
            var root=UpdateRoot();var token=commandId.ToString("N");DeleteUpdateStatus(commandId);
            var stage=Path.Combine(root,"stage-"+token);if(Directory.Exists(stage))Directory.Delete(stage,true);
            foreach(var ext in new[]{".ps1",".sh"}){var apply=Path.Combine(root,"apply-"+token+ext);if(File.Exists(apply))File.Delete(apply);}
            var zip=Path.Combine(root,token+".zip");if(File.Exists(zip))File.Delete(zip);
        }
        catch(Exception ex){log.LogWarning(ex,"Could not clean Relay update staging artifacts for {CommandId}",commandId);}
    }

    async Task SavePendingUpdate(PendingUpdateConfirmation pending,CancellationToken ct)
    {
        Directory.CreateDirectory(UpdateRoot());var bytes=JsonSerializer.SerializeToUtf8Bytes(pending);if(OperatingSystem.IsWindows())bytes=ProtectedData.Protect(bytes,null,DataProtectionScope.LocalMachine);var tmp=PendingUpdatePath+"."+Guid.NewGuid().ToString("N")+".tmp";try{await File.WriteAllBytesAsync(tmp,bytes,ct);File.Move(tmp,PendingUpdatePath,true);if(!OperatingSystem.IsWindows())File.SetUnixFileMode(PendingUpdatePath,UnixFileMode.UserRead|UnixFileMode.UserWrite);}finally{try{if(File.Exists(tmp))File.Delete(tmp);}catch{}}
    }
    PendingUpdateConfirmation? LoadPendingUpdate()
    {
        try{if(!File.Exists(PendingUpdatePath))return null;var bytes=File.ReadAllBytes(PendingUpdatePath);if(OperatingSystem.IsWindows())bytes=ProtectedData.Unprotect(bytes,null,DataProtectionScope.LocalMachine);return JsonSerializer.Deserialize<PendingUpdateConfirmation>(bytes);}catch(Exception ex){log.LogWarning(ex,"Pending Relay update receipt is unreadable; removing it");DeletePendingUpdate();return null;}
    }
    void DeletePendingUpdate(){try{if(File.Exists(PendingUpdatePath))File.Delete(PendingUpdatePath);}catch(Exception ex){log.LogWarning(ex,"Could not remove pending Relay update receipt");}}

    async Task ConfirmPendingUpdate(CancellationToken ct)
    {
        var pending=LoadPendingUpdate();
        if(pending is null||state is null)return;
        var statusPath=UpdateStatusPath(pending.CommandId);
        string status;
        if(File.Exists(statusPath))
        {
            try{status=(await File.ReadAllTextAsync(statusPath,ct)).Trim();}
            catch(Exception ex){log.LogWarning(ex,"Could not read Relay update apply-status marker {Path}",statusPath);return;}
        }
        else if(DateTimeOffset.UtcNow-pending.CreatedAt>TimeSpan.FromHours(2))
        {
            status="failed: updater did not produce an apply-status marker within two hours";
        }
        else
        {
            try
            {
                using var c=Client();
                using var lease=await c.PostAsJsonAsync($"api/relay/{state.RelayId}/commands/{pending.CommandId}/heartbeat",new{dispatchToken=pending.DispatchToken},ct);
                if(lease.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden)
                {
                    log.LogWarning("Pending Relay update lease {CommandId} is stale ({Status}); dropping local receipt",pending.CommandId,lease.StatusCode);
                    DeletePendingUpdate();CleanupUpdateArtifacts(pending.CommandId);return;
                }
                lease.EnsureSuccessStatusCode();
            }
            catch(HttpRequestException ex){log.LogWarning(ex,"Could not refresh pending Relay update lease {CommandId}; receipt retained",pending.CommandId);}
            return;
        }
        var applied=status.Equals("success",StringComparison.OrdinalIgnoreCase);
        var active=applied&&string.Equals(CurrentVersion(),pending.TargetVersion,StringComparison.OrdinalIgnoreCase);
        var result=new CommandResultDto(pending.CommandId,active,active?0:1,active?$"Relay update confirmed at version {CurrentVersion()}":$"Relay update not confirmed: status={status}; running={CurrentVersion()}; target={pending.TargetVersion}",pending.DispatchToken);
        try
        {
            using var c=Client();using var r=await c.PostAsJsonAsync($"api/relay/{state.RelayId}/commands/result",result,ct);
            if(r.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden){log.LogWarning("Pending Relay update confirmation {CommandId} is stale ({Status}); dropping local receipt",pending.CommandId,r.StatusCode);DeletePendingUpdate();CleanupUpdateArtifacts(pending.CommandId);return;}
            r.EnsureSuccessStatusCode();DeletePendingUpdate();CleanupUpdateArtifacts(pending.CommandId);log.LogInformation(active?"Relay update {CommandId} confirmed successfully":"Relay update {CommandId} reported rollback/failed apply",pending.CommandId);
        }
        catch(HttpRequestException ex){log.LogWarning(ex,"Could not confirm pending Relay update {CommandId}; receipt retained for retry",pending.CommandId);}
    }

    static string? GetArgument(JsonElement args,string key)=>args.ValueKind==JsonValueKind.Object&&args.TryGetProperty(key,out var value)?value.GetString():null;

    async Task KeepCommandLeaseAlive(RemoteCommand cmd,HttpClient c,CancellationToken ct,CancellationTokenSource executionCts,CommandLeaseState leaseState)
    {
        while(!ct.IsCancellationRequested)
        {
            try
            {
                using var r=await c.PostAsJsonAsync($"api/relay/{state!.RelayId}/commands/{cmd.Id}/heartbeat",new{dispatchToken=cmd.DispatchToken},ct);
                if(r.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
                {
                    log.LogWarning("Relay command lease {CommandId} was rejected with {Status}; cancelling stale local execution",cmd.Id,r.StatusCode);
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
                log.LogWarning(ex,"Could not refresh Relay command lease {CommandId}; execution continues but a long outage may expire the lease",cmd.Id);
                try{await Task.Delay(TimeSpan.FromSeconds(15),ct);}catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}
            }
        }
    }

    async Task<CommandResultDto> Execute(RemoteCommand cmd,CancellationToken ct)
    {
        string? A(string key)=>cmd.Arguments.ValueKind==JsonValueKind.Object&&cmd.Arguments.TryGetProperty(key,out var v)?v.GetString():null;
        switch(cmd.Type.ToLowerInvariant())
        {
            case "wakeonlan":
                await WakeOnLan.SendAsync(A("mac")??throw new InvalidOperationException("mac required"),A("broadcast"),9,ct);
                return new(cmd.Id,true,0,"Magic packet sent");
            case "ping":
                using(var p=new System.Net.NetworkInformation.Ping())
                {
                    var r=await p.SendPingAsync(A("ip")??throw new InvalidOperationException("ip required"),TimeSpan.FromMilliseconds(1000),[],new System.Net.NetworkInformation.PingOptions(64,true),ct);
                    return new(cmd.Id,r.Status==System.Net.NetworkInformation.IPStatus.Success,r.Status==System.Net.NetworkInformation.IPStatus.Success?0:1,$"{r.Status} {r.RoundtripTime}ms");
                }
            case "networkdiscover":
                await Discover(ct);return new(cmd.Id,true,0,"Discovery complete");
            case "snmprefresh":
                await PollManaged(ct,cmd.DeviceId);return new(cmd.Id,true,0,"SNMP refresh complete");
            case "sshcommand":
                return await Ssh(cmd,A("ip"),A("command"),ct);
            default:
                return new(cmd.Id,false,2,$"Unsupported relay command: {cmd.Type}");
        }
    }

    async Task<CommandResultDto> Ssh(RemoteCommand cmd,string? ip,string? command,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(ip)||string.IsNullOrWhiteSpace(command))return new(cmd.Id,false,2,"ip/command required");
        if(!s.SshKeys.TryGetValue(ip,out var config))return new(cmd.Id,false,3,$"SSH host {ip} is not configured on this Relay");
        var (user,key)=ParseSsh(config);
        if(string.IsNullOrWhiteSpace(user))return new(cmd.Id,false,3,$"SSH user is not configured for {ip}");
        var psi=BuildSsh(user,ip,key,command);
        using var p=System.Diagnostics.Process.Start(psi)??throw new InvalidOperationException("ssh start failed");using var kill=ct.Register(()=>{try{if(!p.HasExited)p.Kill(true);}catch{}});
        var stdoutTask=p.StandardOutput.ReadToEndAsync(ct);var stderrTask=p.StandardError.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);var stdout=await stdoutTask;var stderr=await stderrTask;
        return new(cmd.Id,p.ExitCode==0,p.ExitCode,Trim((stdout+"\n"+stderr).Trim()));
    }

    async Task Discover(CancellationToken ct)
    {
        var devices=await scanner.ScanAsync(s.Subnets,snmpCommunity,s.MaxDiscoveryHosts,s.DiscoveryConcurrency,ct);
        using var c=Client();var captured=DateTimeOffset.UtcNow;
        foreach(var batch in devices.Chunk(1000))
        {
            using var r=await c.PostAsJsonAsync($"api/relay/{state!.RelayId}/discovery",new RelayDiscoveryDto(state.RelayId,captured,batch.ToList()),ct);r.EnsureSuccessStatusCode();
        }
        log.LogInformation("Discovery: {Count} devices in {Batches} batch(es)",devices.Count,(devices.Count+999)/1000);
    }

    async Task PollPresence(CancellationToken ct)
    {
        using var c=Client();
        var devices=await c.GetFromJsonAsync<List<ServerDevice>>($"api/relay/{state!.RelayId}/devices",JsonOptions,ct)??[];
        var rows=new System.Collections.Concurrent.ConcurrentBag<RelayPresenceDevice>();
        await Parallel.ForEachAsync(devices.Where(x=>!string.IsNullOrWhiteSpace(x.IpAddress)),new ParallelOptions{MaxDegreeOfParallelism=Math.Clamp(s.PresenceConcurrency,1,128),CancellationToken=ct},async(d,token)=>
        {
            var (online,latency)=await Probe(d.IpAddress!,token);rows.Add(new RelayPresenceDevice(d.Id,online,latency));
        });
        var snapshot=rows.ToList();var captured=DateTimeOffset.UtcNow;
        foreach(var batch in snapshot.Chunk(1000))
        {
            using var response=await c.PostAsJsonAsync($"api/relay/{state.RelayId}/presence",new RelayPresenceDto(captured,batch.ToList()),ct);
            if(!response.IsSuccessStatusCode)log.LogWarning("Presence ingest failed {Status}",response.StatusCode);
        }
    }

    static async Task<(bool Online,double? LatencyMs)> Probe(string address,CancellationToken ct)
    {
        if(!IPAddress.TryParse(address,out var ip))return(false,null);
        try
        {
            using var ping=new System.Net.NetworkInformation.Ping();var sw=System.Diagnostics.Stopwatch.StartNew();
            var result=await ping.SendPingAsync(ip,TimeSpan.FromMilliseconds(800),[],new System.Net.NetworkInformation.PingOptions(64,true),ct);sw.Stop();
            if(result.Status==System.Net.NetworkInformation.IPStatus.Success)return(true,result.RoundtripTime>=0?result.RoundtripTime:sw.Elapsed.TotalMilliseconds);
        }
        catch(OperationCanceledException){throw;}catch{}
        foreach(var port in new[]{22,80,443,445,9100,3389})
        {
            try
            {
                using var tcp=new System.Net.Sockets.TcpClient();using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromMilliseconds(300));var sw=System.Diagnostics.Stopwatch.StartNew();await tcp.ConnectAsync(ip,port,timeout.Token);sw.Stop();return(true,sw.Elapsed.TotalMilliseconds);
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch{}
        }
        return(false,null);
    }

    async Task PollManaged(CancellationToken ct,Guid? onlyDeviceId=null)
    {
        using var c=Client();var devices=await c.GetFromJsonAsync<List<ServerDevice>>($"api/relay/{state!.RelayId}/devices",JsonOptions,ct)??[];
        var supported=devices.Where(x=>x.Kind is DeviceKind.Printer or DeviceKind.Switch or DeviceKind.Router or DeviceKind.AccessPoint or DeviceKind.LinuxServer);
        if(onlyDeviceId.HasValue)supported=supported.Where(x=>x.Id==onlyDeviceId.Value);
        await Parallel.ForEachAsync(supported,new ParallelOptions{MaxDegreeOfParallelism=Math.Clamp(s.PollConcurrency,1,32),CancellationToken=ct},async(d,token)=>
        {
            if(d.Kind==DeviceKind.Printer)
            {
                var p=await poller.PollPrinter(d,snmpCommunity,token);
                if(p!=null){using var pr=await c.PostAsJsonAsync($"api/relay/{state.RelayId}/printer",p,token);if(!pr.IsSuccessStatusCode)log.LogWarning("Printer ingest failed {Status}",pr.StatusCode);}
            }
            else if(d.Kind is DeviceKind.Switch or DeviceKind.Router or DeviceKind.AccessPoint)
            {
                var rows=await poller.PollInterfaces(d,snmpCommunity,token);
                if(rows.Count>0){using var ir=await c.PostAsJsonAsync($"api/relay/{state.RelayId}/interfaces",rows,token);if(!ir.IsSuccessStatusCode)log.LogWarning("Interface ingest failed {Status}",ir.StatusCode);}
                var links=await poller.PollLldp(d,snmpCommunity,token);
                if(links.Count>0){using var lr=await c.PostAsJsonAsync($"api/relay/{state.RelayId}/links",links,token);if(!lr.IsSuccessStatusCode)log.LogWarning("LLDP ingest failed {Status}",lr.StatusCode);}
            }
            else if(d.Kind==DeviceKind.LinuxServer&&d.IpAddress is not null&&s.SshKeys.TryGetValue(d.IpAddress,out var ssh))
            {
                var metrics=await LinuxMetrics(d,ssh,token);
                if(metrics.Count>0){using var mr=await c.PostAsJsonAsync($"api/relay/{state.RelayId}/metrics",metrics,token);if(!mr.IsSuccessStatusCode)log.LogWarning("Linux metrics ingest failed {Status}",mr.StatusCode);}
            }
        });
    }

    async Task<List<RelayMetricDto>> LinuxMetrics(ServerDevice d,string config,CancellationToken ct)
    {
        var (user,key)=ParseSsh(config);if(string.IsNullOrWhiteSpace(user)||string.IsNullOrWhiteSpace(d.IpAddress))return[];
        const string command="grep '^cpu ' /proc/stat; sleep 1; grep '^cpu ' /proc/stat; awk '/MemTotal/{t=$2}/MemAvailable/{a=$2}END{printf \"mem %.2f\\n\",100*(t-a)/t}' /proc/meminfo; df -P / | awk 'NR==2{gsub(/%/,\"\",$5); printf \"disk %.2f\\n\",100-$5}'";
        try
        {
            var psi=BuildSsh(user,d.IpAddress,key,command);using var proc=System.Diagnostics.Process.Start(psi);if(proc is null)return[];using var kill=ct.Register(()=>{try{if(!proc.HasExited)proc.Kill(true);}catch{}});
            var outputTask=proc.StandardOutput.ReadToEndAsync(ct);var errorTask=proc.StandardError.ReadToEndAsync(ct);await proc.WaitForExitAsync(ct);var output=await outputTask;_ = await errorTask;if(proc.ExitCode!=0)return[];
            var lines=output.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);var rows=new List<RelayMetricDto>();
            var cpuLines=lines.Where(x=>x.StartsWith("cpu ",StringComparison.Ordinal)).Take(2).ToArray();
            if(cpuLines.Length==2&&TryCpu(cpuLines[0],cpuLines[1],out var cpu))rows.Add(new RelayMetricDto(d.Id,"cpu.load",cpu,"%",DateTimeOffset.UtcNow));
            foreach(var line in lines.Where(x=>x.StartsWith("mem ",StringComparison.Ordinal)||x.StartsWith("disk ",StringComparison.Ordinal)))
            {
                var x=line.Split(' ',2,StringSplitOptions.RemoveEmptyEntries);if(x.Length!=2||!double.TryParse(x[1],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var v))continue;
                var keyName=x[0]=="mem"?"memory.used_percent":"disk.free_percent_min";rows.Add(new RelayMetricDto(d.Id,keyName,v,"%",DateTimeOffset.UtcNow));
            }
            return rows;
        }
        catch(Exception ex){log.LogDebug(ex,"Linux metrics failed {Ip}",d.IpAddress);return[];}
    }

    System.Diagnostics.ProcessStartInfo BuildSsh(string user,string ip,string? key,string command)
    {
        var known=ResolvePath(s.KnownHostsFile);
        var psi=new System.Diagnostics.ProcessStartInfo{FileName="ssh",RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,CreateNoWindow=true};
        psi.ArgumentList.Add("-o");psi.ArgumentList.Add("BatchMode=yes");
        psi.ArgumentList.Add("-o");psi.ArgumentList.Add("ConnectTimeout=8");
        psi.ArgumentList.Add("-o");psi.ArgumentList.Add("StrictHostKeyChecking=accept-new");
        psi.ArgumentList.Add("-o");psi.ArgumentList.Add($"UserKnownHostsFile={known}");
        if(!string.IsNullOrWhiteSpace(key)){psi.ArgumentList.Add("-i");psi.ArgumentList.Add(key);}
        psi.ArgumentList.Add($"{user}@{ip}");psi.ArgumentList.Add(command);return psi;
    }

    static (string User,string? Key) ParseSsh(string config)
    {
        var p=config.Split('|',2,StringSplitOptions.TrimEntries);return(p.ElementAtOrDefault(0)??"",p.Length>1&&!string.IsNullOrWhiteSpace(p[1])?p[1]:null);
    }

    static bool TryCpu(string first,string second,out double cpu)
    {
        cpu=0;static long[] Parse(string s)=>s.Split(' ',StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(x=>long.TryParse(x,out var n)?n:0).ToArray();
        var a=Parse(first);var b=Parse(second);if(a.Length<5||b.Length<5)return false;var totalA=a.Sum();var totalB=b.Sum();var idleA=a[3]+(a.Length>4?a[4]:0);var idleB=b[3]+(b.Length>4?b[4]:0);var dt=totalB-totalA;var di=idleB-idleA;if(dt<=0)return false;cpu=Math.Clamp((dt-di)*100d/dt,0,100);return true;
    }

    static void ValidateSubnet(string cidr)
    {
        var parts=cidr.Split('/',2,StringSplitOptions.TrimEntries);
        if(parts.Length!=2||!IPAddress.TryParse(parts[0],out var ip)||ip.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork||!int.TryParse(parts[1],out var prefix)||prefix is <16 or >30)
            throw new InvalidOperationException($"Unsupported Relay subnet '{cidr}'. Use IPv4 CIDR /16 through /30.");
    }

    sealed class CommandLeaseState { public volatile bool Lost; }

    static TimeSpan RetryDelay(int failures)
    {
        var exp=Math.Min(6,Math.Max(0,failures-1));
        var seconds=Math.Min(300,5*(1<<exp));
        return TimeSpan.FromSeconds(seconds+Random.Shared.NextDouble()*Math.Min(10,seconds*.2));
    }

    static bool IsValidBootstrap(string? value)=>!string.IsNullOrWhiteSpace(value)&&value.Length>=24&&!value.Contains("CHANGE-ME",StringComparison.OrdinalIgnoreCase)&&!value.Contains("replace-with",StringComparison.OrdinalIgnoreCase);

    async Task<(CommandResultDto Result,string? ApplyScript)> StageSelfUpdate(RemoteCommand cmd,HttpClient c,CancellationToken ct)
    {
        string? zipPath=null,stage=null;
        try
        {
            string? A(string k)=>cmd.Arguments.ValueKind==JsonValueKind.Object&&cmd.Arguments.TryGetProperty(k,out var v)?v.GetString():null;
            var packageId=A("packageId")??throw new InvalidOperationException("packageId required");var expected=(A("sha256")??"").ToUpperInvariant();var version=A("version")??"unknown";var platform=A("platform")??"";if(!platform.Equals(CurrentPlatform(),StringComparison.OrdinalIgnoreCase))return(new(cmd.Id,false,2,$"Update platform mismatch: {platform} != {CurrentPlatform()}"),null);
            var root=UpdateRoot();Directory.CreateDirectory(root);if(!OperatingSystem.IsWindows())try{File.SetUnixFileMode(root,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);}catch{}var token=cmd.Id.ToString("N");zipPath=Path.Combine(root,token+".zip");stage=Path.Combine(root,"stage-"+token);var statusPath=UpdateStatusPath(cmd.Id);DeleteUpdateStatus(cmd.Id);if(Directory.Exists(stage))Directory.Delete(stage,true);Directory.CreateDirectory(stage);
            using(var response=await c.GetAsync($"api/relay/{state!.RelayId}/updates/{packageId}?commandId={cmd.Id}&dispatchToken={Uri.EscapeDataString(cmd.DispatchToken)}",HttpCompletionOption.ResponseHeadersRead,ct)){response.EnsureSuccessStatusCode();await using var input=await response.Content.ReadAsStreamAsync(ct);await using var output=File.Create(zipPath);await input.CopyToAsync(output,ct);}
            await using(var fs=File.OpenRead(zipPath)){var actual=Convert.ToHexString(await SHA256.HashDataAsync(fs,ct));if(!actual.Equals(expected,StringComparison.OrdinalIgnoreCase))return(new(cmd.Id,false,3,$"Update SHA256 mismatch: {actual}"),null);}
            EnsureUpdateDiskSpace(zipPath,root);
            ExtractUpdateArchive(zipPath,stage,OperatingSystem.IsWindows()?"CompanyMonitor.InfraControl.Relay.exe":"CompanyMonitor.InfraControl.Relay");var scriptPath=OperatingSystem.IsWindows()?Path.Combine(root,"apply-"+token+".ps1"):Path.Combine(root,"apply-"+token+".sh");var script=OperatingSystem.IsWindows()?BuildWindowsUpdateScript(stage,version,statusPath):BuildLinuxUpdateScript(stage,version,statusPath);await File.WriteAllTextAsync(scriptPath,script,ct);if(!OperatingSystem.IsWindows())File.SetUnixFileMode(scriptPath,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);return(new(cmd.Id,true,0,$"Relay {version} update staged; service replacement scheduled"),scriptPath);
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
        foreach(var entry in zip.Entries){total+=entry.Length;if(total>1L*1024*1024*1024)throw new InvalidDataException("Expanded update exceeds 1 GiB");var target=Path.GetFullPath(Path.Combine(destination,entry.FullName));if(!target.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Unsafe update archive path");if(string.IsNullOrEmpty(entry.Name)){Directory.CreateDirectory(target);continue;}Directory.CreateDirectory(Path.GetDirectoryName(target)!);entry.ExtractToFile(target,true);if(string.Equals(entry.FullName.Replace('\\','/'),requiredExe,StringComparison.OrdinalIgnoreCase))found=true;}if(!found)throw new InvalidDataException($"Update archive must contain {requiredExe} at archive root");
    }

    static string BuildWindowsUpdateScript(string stage,string version,string statusPath)
    {
        static string Q(string v)=>v.Replace("'","''");var install=AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);var backup=Path.Combine(UpdateRoot(),"backup-relay-"+DateTime.UtcNow.ToString("yyyyMMddHHmmss"));return $@"$ErrorActionPreference='Stop'
Start-Sleep -Seconds 4
$service='CompanyMonitorInfraRelay'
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
  if((Get-Service -Name $service).Status -ne 'Running'){{throw 'Updated Relay service did not remain Running'}}
  Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
  Set-Content -LiteralPath $status -Value 'success' -Encoding ASCII
  Get-ChildItem -LiteralPath (Split-Path $backup -Parent) -Directory -Filter 'backup-relay-*' | Sort-Object LastWriteTimeUtc -Descending | Select-Object -Skip 2 | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
  exit 0
}} catch {{
  try {{Stop-Service -Name $service -Force -ErrorAction SilentlyContinue}} catch {{}}
  try {{Get-ChildItem -LiteralPath $install -Force | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue; Copy-Item -Path (Join-Path $backup '*') -Destination $install -Recurse -Force; Start-Service -Name $service}} catch {{}}
  try {{Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue}} catch {{}}
  try {{Set-Content -LiteralPath $status -Value ('failed: ' + $_.Exception.Message) -Encoding ASCII}} catch {{}}
  exit 1
}}";
    }

    static string BuildLinuxUpdateScript(string stage,string version,string statusPath)
    {
        static string Q(string v)=>"'"+v.Replace("'","'\\''")+"'";
        var install=AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);var backup=Path.Combine(UpdateRoot(),"backup-relay-"+DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
        return string.Join("\n",new[]{
            "#!/usr/bin/env bash",
            "set -euo pipefail",
            "sleep 4",
            "service=company-monitor-relay",
            $"install={Q(install)}",
            $"stage={Q(stage)}",
            $"backup={Q(backup)}",
            $"status={Q(statusPath)}",
            "rollback() { systemctl stop \"$service\" >/dev/null 2>&1 || true; find \"$install\" -mindepth 1 -maxdepth 1 -exec rm -rf -- {} + >/dev/null 2>&1 || true; cp -a \"$backup/.\" \"$install/\" || true; systemctl start \"$service\" || true; rm -rf \"$stage\" || true; printf '%s\\n' 'failed: updater rollback executed' > \"$status\" || true; }",
            "trap rollback ERR",
            "systemctl stop \"$service\"",
            "mkdir -p \"$backup\"",
            "cp -a \"$install/.\" \"$backup/\"",
            "find \"$install\" -mindepth 1 -maxdepth 1 -exec rm -rf -- {} +",
            "cp -a \"$stage/.\" \"$install/\"",
            "if [ -f \"$backup/appsettings.json\" ]; then cp -a \"$backup/appsettings.json\" \"$install/appsettings.json\"; fi",
            "chmod +x \"$install/CompanyMonitor.InfraControl.Relay\"",
            "systemctl start \"$service\"",
            "sleep 12",
            "systemctl is-active --quiet \"$service\"",
            "rm -rf \"$stage\"",
            "printf '%s\\n' 'success' > \"$status\"",
            "find \"$(dirname \"$backup\")\" -maxdepth 1 -mindepth 1 -type d -name 'backup-relay-*' -printf '%T@ %p\\n' | sort -nr | awk 'NR>2 {sub(/^[^ ]+ /,\"\"); print}' | xargs -r rm -rf --",
            "trap - ERR",
            "exit 0",
            ""
        });
    }

    static void StartDetachedUpdater(string scriptPath)
    {
        ProcessStartInfo psi;if(OperatingSystem.IsWindows()){psi=new ProcessStartInfo{FileName="powershell.exe",UseShellExecute=false,CreateNoWindow=true};psi.ArgumentList.Add("-NoProfile");psi.ArgumentList.Add("-NonInteractive");psi.ArgumentList.Add("-ExecutionPolicy");psi.ArgumentList.Add("Bypass");psi.ArgumentList.Add("-File");psi.ArgumentList.Add(scriptPath);}else{psi=new ProcessStartInfo{FileName="/bin/bash",UseShellExecute=false,CreateNoWindow=true};psi.ArgumentList.Add(scriptPath);}Process.Start(psi);
    }

    static string UpdateRoot()=>OperatingSystem.IsWindows()?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"CompanyMonitor","InfraControl Relay","updates"):"/var/lib/company-monitor-relay/updates";
    static string CurrentPlatform()=>OperatingSystem.IsWindows()&&RuntimeInformation.OSArchitecture==Architecture.X64?"win-x64":OperatingSystem.IsLinux()&&RuntimeInformation.OSArchitecture==Architecture.X64?"linux-x64":"unsupported";
    static string[] Capabilities()=>["wol","icmp","tcp","presence","snmp-v2c","snmp-walk","printer-mib","if-mib","lldp","ssh","self-update","platform:"+CurrentPlatform()];

    static string CurrentVersion()=>Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]??Assembly.GetExecutingAssembly().GetName().Version?.ToString()??"unknown";

    async Task Post(string path,object? body,CancellationToken ct){using var c=Client();using var r=body is null?await c.PostAsync(path,null,ct):await c.PostAsJsonAsync(path,body,ct);r.EnsureSuccessStatusCode();}
    static string Trim(string value)=>value.Length<=65535?value:value[..65535];
}

