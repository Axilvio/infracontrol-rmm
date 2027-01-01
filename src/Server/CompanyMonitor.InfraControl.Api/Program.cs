using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CompanyMonitor.InfraControl.Api.Data;
using CompanyMonitor.InfraControl.Api.Models;
using CompanyMonitor.InfraControl.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.Threading.RateLimiting;
using System.Reflection;
using System.IO.Compression;
using Microsoft.AspNetCore.Http.Features;
using Npgsql;

var builder=WebApplication.CreateBuilder(args);
var appVersion=Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]??Assembly.GetExecutingAssembly().GetName().Version?.ToString()??"unknown";
const long MaxPackageBytes=2L*1024*1024*1024;
const long MaxUpdatePackageBytes=512L*1024*1024;
const long MaxUpdateRequestBytes=MaxUpdatePackageBytes+64L*1024*1024;
const long MaxMultipartRequestBytes=MaxPackageBytes+64L*1024*1024;
const long MaxControlRequestBytes=16L*1024*1024;
builder.WebHost.ConfigureKestrel(o=>o.Limits.MaxRequestBodySize=MaxMultipartRequestBytes);
builder.Services.Configure<FormOptions>(o=>o.MultipartBodyLengthLimit=MaxMultipartRequestBytes);
var connection=builder.Configuration.GetConnectionString("Postgres");
if(string.IsNullOrWhiteSpace(connection))throw new InvalidOperationException("ConnectionStrings:Postgres must be configured.");
NpgsqlConnectionStringBuilder pg;
try{pg=new NpgsqlConnectionStringBuilder(connection);}
catch(Exception ex){throw new InvalidOperationException("ConnectionStrings:Postgres is invalid.",ex);}
if(string.IsNullOrWhiteSpace(pg.Password)||pg.Password.Length<16||pg.Password.Contains("change_me",StringComparison.OrdinalIgnoreCase)||pg.Password.Contains("replace-with",StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("PostgreSQL password must be a non-placeholder secret of at least 16 characters.");
var jwtKey=Environment.GetEnvironmentVariable("JWT_KEY")??builder.Configuration["Jwt:Key"]??"";
var agentEnrollment=Environment.GetEnvironmentVariable("AGENT_ENROLLMENT_TOKEN")??builder.Configuration["Enrollment:AgentToken"]??"";
var relayEnrollment=Environment.GetEnvironmentVariable("RELAY_ENROLLMENT_TOKEN")??builder.Configuration["Enrollment:RelayToken"]??"";
var jwtIssuer=builder.Configuration["Jwt:Issuer"]??"CompanyMonitor.InfraControl";
var jwtAudience=builder.Configuration["Jwt:Audience"]??"CompanyMonitor.InfraControl.Web";
var allowedOrigins=builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()??[];
var trustClientIpHeaders=builder.Configuration.GetValue<bool>("Proxy:TrustClientIpHeaders");
var trustedProxyCidrs=builder.Configuration.GetSection("Proxy:TrustedProxyCidrs").Get<string[]>()??[];
ClientAddressResolver.Validate(trustClientIpHeaders,trustedProxyCidrs);
var autoMigrate=builder.Configuration.GetValue<bool>("Database:AutoMigrate",true);
if(jwtKey.Length<32||Encoding.UTF8.GetByteCount(jwtKey)<32||jwtKey.Contains("CHANGE_ME",StringComparison.OrdinalIgnoreCase)||jwtKey.Contains("replace-with",StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("Jwt:Key must be a non-placeholder secret of at least 32 characters.");
static bool ValidEnrollmentToken(string token)=>token.Length>=24&&!token.Contains("CHANGE-ME",StringComparison.OrdinalIgnoreCase)&&!token.Contains("replace-with",StringComparison.OrdinalIgnoreCase);
if(!ValidEnrollmentToken(agentEnrollment))throw new InvalidOperationException("Enrollment:AgentToken / AGENT_ENROLLMENT_TOKEN must be a non-placeholder secret of at least 24 characters.");
if(!ValidEnrollmentToken(relayEnrollment))throw new InvalidOperationException("Enrollment:RelayToken / RELAY_ENROLLMENT_TOKEN must be a non-placeholder secret of at least 24 characters.");
if(Security.FixedEquals(agentEnrollment,Security.Hash(relayEnrollment)))throw new InvalidOperationException("Agent and Relay enrollment tokens must be different secrets.");

builder.Services.AddDbContext<AppDbContext>(o=>o.UseNpgsql(connection));
builder.Services.AddScoped<SnapshotDiffService>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddSingleton<NotificationSecretProtector>();
builder.Services.AddScoped<NotificationSender>();
var allowPrivateNotificationTargets=builder.Configuration.GetValue<bool>("Notifications:AllowPrivateWebhookTargets",false);
builder.Services.AddHttpClient("notifications",c=>c.Timeout=TimeSpan.FromSeconds(15)).ConfigurePrimaryHttpMessageHandler(()=>NotificationNetworkPolicy.CreateHandler(allowPrivateNotificationTargets));
builder.Services.AddHostedService<PresenceWorker>();
builder.Services.AddHostedService<AlertWorker>();
builder.Services.AddHostedService<AutomationWorker>();
builder.Services.AddHostedService<RetentionWorker>();
builder.Services.AddHostedService<CommandRecoveryWorker>();
builder.Services.AddHostedService<NotificationWorker>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o=>
{
    o.TokenValidationParameters=new TokenValidationParameters{ValidateIssuer=true,ValidIssuer=jwtIssuer,ValidateAudience=true,ValidAudience=jwtAudience,ValidateIssuerSigningKey=true,IssuerSigningKey=new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),ValidateLifetime=true,ClockSkew=TimeSpan.FromSeconds(30)};
    o.Events=new JwtBearerEvents
    {
        OnTokenValidated=async ctx=>
        {
            var id=ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            if(!Guid.TryParse(id,out var userId)){ctx.Fail("Invalid user identity");return;}
            var db=ctx.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
            var user=await db.Users.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==userId&&x.Enabled,ctx.HttpContext.RequestAborted);
            var tokenRole=ctx.Principal?.FindFirstValue(ClaimTypes.Role);
            var tokenVersionRaw=ctx.Principal?.FindFirstValue("authVersion");
            if(user is null||!int.TryParse(tokenVersionRaw,out var tokenVersion)||user.AuthVersion!=tokenVersion||!string.Equals(user.Role,tokenRole,StringComparison.Ordinal)){ctx.Fail("User session is no longer valid");}
        }
    };
});
builder.Services.AddAuthorization(o=>
{
    o.AddPolicy("Operator",p=>p.RequireRole("Administrator","IT Engineer"));
    o.AddPolicy("Administrator",p=>p.RequireRole("Administrator"));
});
builder.Services.AddCors(o=>o.AddDefaultPolicy(p=>
{
    if(allowedOrigins.Length>0)p.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod();
}));
builder.Services.AddRateLimiter(o=>
{
    o.AddPolicy("login",ctx=>RateLimitPartition.GetFixedWindowLimiter(ClientAddressResolver.Resolve(ctx,trustClientIpHeaders,trustedProxyCidrs),_=>new FixedWindowRateLimiterOptions{PermitLimit=10,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));
    o.AddPolicy("enrollment",ctx=>RateLimitPartition.GetFixedWindowLimiter(ClientAddressResolver.Resolve(ctx,trustClientIpHeaders,trustedProxyCidrs),_=>new FixedWindowRateLimiterOptions{PermitLimit=30,Window=TimeSpan.FromMinutes(1),QueueLimit=0}));
});
builder.Services.ConfigureHttpJsonOptions(o=>{o.SerializerOptions.PropertyNamingPolicy=JsonNamingPolicy.CamelCase;o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());});

var app=builder.Build();
// Package upload is the only endpoint allowed to receive multi-gigabyte bodies.
// All control-plane JSON requests are capped independently to avoid turning the
// global Kestrel package limit into a memory/disk DoS surface.
app.Use(async(context,next)=>
{
    var post=context.Request.Method.Equals("POST",StringComparison.OrdinalIgnoreCase);
    var softwareUpload=post&&context.Request.Path.Equals("/api/software/packages",StringComparison.OrdinalIgnoreCase);
    var updateUpload=post&&context.Request.Path.Equals("/api/updates/packages",StringComparison.OrdinalIgnoreCase);
    var limit=softwareUpload?MaxMultipartRequestBytes:updateUpload?MaxUpdateRequestBytes:MaxControlRequestBytes;
    var feature=context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
    if(feature is {IsReadOnly:false})feature.MaxRequestBodySize=limit;
    if(context.Request.ContentLength is long contentLength&&contentLength>limit){context.Response.StatusCode=StatusCodes.Status413PayloadTooLarge;return;}
    await next();
});
app.Use(async(context,next)=>
{
    if(context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.Headers.CacheControl="no-store";
        context.Response.Headers.Pragma="no-cache";
    }
    await next();
});
app.UseRateLimiter();app.UseCors();app.UseAuthentication();app.UseAuthorization();

await using(var scope=app.Services.CreateAsyncScope())
{
    var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await SchemaMigrator.ApplyAsync(db,autoMigrate,app.Logger);
    if(!await db.Sites.AnyAsync())db.Sites.Add(new Site{Name="Главный офис",Code="main"});
    if(!await db.Users.AnyAsync())
    {
        var u=Environment.GetEnvironmentVariable("ADMIN_USERNAME")??"admin";
        var p=Environment.GetEnvironmentVariable("ADMIN_PASSWORD");
        if(!StrongPassword(p))
            throw new InvalidOperationException("ADMIN_PASSWORD must be set to a strong non-placeholder password before first start.");
        db.Users.Add(new UserAccount{Username=u,DisplayName="Administrator",Role="Administrator",PasswordHash=PasswordHasher.Hash(p!)});
    }
    if(!await db.AlertRules.AnyAsync())
    {
        db.AlertRules.AddRange(
            new AlertRule{Name="Устройство offline",MetricKey="OfflineSeconds",Operator=CompareOperator.GreaterThan,Threshold=600,Severity=AlertSeverity.Critical},
            new AlertRule{Name="CPU > 95%",MetricKey="cpu.load",Operator=CompareOperator.GreaterThan,Threshold=95,Severity=AlertSeverity.Warning},
            new AlertRule{Name="RAM > 90%",MetricKey="memory.used_percent",Operator=CompareOperator.GreaterThan,Threshold=90,Severity=AlertSeverity.Warning},
            new AlertRule{Name="Диск < 10%",MetricKey="disk.free_percent_min",Operator=CompareOperator.LessThan,Threshold=10,Severity=AlertSeverity.Critical},
            new AlertRule{Name="Тонер < 10%",DeviceKind=DeviceKind.Printer,MetricKey="printer.toner.black_percent",Operator=CompareOperator.LessThan,Threshold=10,Severity=AlertSeverity.Warning});
    }
    await db.SaveChangesAsync();
}

app.MapGet("/health/live",()=>Results.Ok(new{status="ok",version=appVersion,time=DateTimeOffset.UtcNow}));
app.MapGet("/health/ready",async(AppDbContext db,IConfiguration configuration,CancellationToken ct)=>
{
    try
    {
        await SchemaMigrator.ValidateAsync(db,ct);
        var storage=PackageStorageHealth.Check(configuration);
        if(!storage.Writable)throw new InvalidOperationException("Package storage is not writable");
        if(!storage.HasRequiredFreeSpace)throw new InvalidOperationException("Package storage free space is below readiness threshold");
        return Results.Ok(new{status="ready",version=appVersion,time=DateTimeOffset.UtcNow});
    }
    catch(Exception ex){app.Logger.LogWarning(ex,"Readiness check failed");return Results.Problem(statusCode:503,title:"InfraControl is not ready");}
});
app.MapGet("/health",async(AppDbContext db,IConfiguration configuration,CancellationToken ct)=>
{
    try
    {
        await SchemaMigrator.ValidateAsync(db,ct);
        var storage=PackageStorageHealth.Check(configuration);
        if(!storage.Writable)throw new InvalidOperationException("Package storage is not writable");
        if(!storage.HasRequiredFreeSpace)throw new InvalidOperationException("Package storage free space is below readiness threshold");
        return Results.Ok(new{status="ready",version=appVersion,time=DateTimeOffset.UtcNow});
    }
    catch(Exception ex){app.Logger.LogWarning(ex,"Health check failed");return Results.Problem(statusCode:503,title:"InfraControl is not ready");}
});

app.MapPost("/api/auth/login",async(LoginRequest req,AppDbContext db)=>
{
    var username=req.Username?.Trim();
    if(string.IsNullOrWhiteSpace(username)||username.Length>128||string.IsNullOrEmpty(req.Password)||req.Password.Length>256)return Results.Unauthorized();
    var u=await db.Users.SingleOrDefaultAsync(x=>x.Username==username&&x.Enabled);
    var valid=PasswordHasher.Verify(req.Password,u?.PasswordHash??PasswordHasher.DummyHash);
    if(u is null||!valid)return Results.Unauthorized();
    var claims=new[]{new Claim(ClaimTypes.NameIdentifier,u.Id.ToString()),new Claim(ClaimTypes.Name,u.Username),new Claim(ClaimTypes.Role,u.Role),new Claim("displayName",u.DisplayName),new Claim("authVersion",u.AuthVersion.ToString(System.Globalization.CultureInfo.InvariantCulture))};
    var token=new JwtSecurityToken(issuer:jwtIssuer,audience:jwtAudience,claims:claims,notBefore:DateTime.UtcNow.AddSeconds(-5),expires:DateTime.UtcNow.AddHours(12),signingCredentials:new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),SecurityAlgorithms.HmacSha256));
    return Results.Ok(new{token=new JwtSecurityTokenHandler().WriteToken(token),user=new{id=u.Id,u.Username,u.DisplayName,u.Role}});
}).RequireRateLimiting("login");

var api=app.MapGroup("/api").RequireAuthorization();
api.MapGet("/dashboard",async(AppDbContext db)=>
{
    var now=DateTimeOffset.UtcNow;
    var devices=await db.Devices.AsNoTracking().Where(x=>x.ArchivedAt==null).ToListAsync();
    var archivedDevices=await db.Devices.AsNoTracking().CountAsync(x=>x.ArchivedAt!=null);
    var activeAlerts=await db.AlertIncidents.AsNoTracking().CountAsync(x=>x.ResolvedAt==null);
    var critical=await db.AlertIncidents.AsNoTracking().CountAsync(x=>x.ResolvedAt==null&&x.Severity==AlertSeverity.Critical);
    var relays=await db.Relays.AsNoTracking().ToListAsync();var relayOnline=relays.Count(x=>x.Enabled&&now-x.LastSeenAt<TimeSpan.FromSeconds(90));var siteCount=await db.Sites.AsNoTracking().CountAsync();
    return Results.Ok(new{
        total=devices.Count,online=devices.Count(x=>x.State==DeviceState.Online),offline=devices.Count(x=>x.State==DeviceState.Offline),warning=devices.Count(x=>x.State==DeviceState.Warning),criticalDevices=devices.Count(x=>x.State==DeviceState.Critical),maintenance=devices.Count(x=>x.State==DeviceState.Maintenance),
        activeAlerts,criticalAlerts=critical,sites=siteCount,relaysTotal=relays.Count,relaysOnline=relayOnline,archivedDevices,
        byKind=devices.GroupBy(x=>x.Kind).ToDictionary(x=>x.Key.ToString(),x=>x.Count()),
        lastChanges=await db.InventoryChanges.AsNoTracking().OrderByDescending(x=>x.DetectedAt).Take(10).ToListAsync(),
        generatedAt=now
    });
});
api.MapGet("/users",async(AppDbContext db)=>await db.Users.AsNoTracking().OrderBy(x=>x.Username).ToListAsync()).RequireAuthorization("Administrator");
api.MapPost("/users",async(UserCreateRequest req,ClaimsPrincipal actor,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var username=req.Username?.Trim()??"";var role=NormalizeRole(req.Role);if(username.Length is <3 or >128)return Results.BadRequest(new{error="Username must contain 3 to 128 characters"});if(role is null)return Results.BadRequest(new{error="Role must be Administrator or IT Engineer"});if(!StrongPassword(req.Password))return Results.BadRequest(new{error="Password must contain at least 12 characters and must not be a placeholder"});if(await db.Users.AnyAsync(x=>x.Username==username,ct))return Results.Conflict(new{error="Username already exists"});
    var u=new UserAccount{Username=username,DisplayName=string.IsNullOrWhiteSpace(req.DisplayName)?username:req.DisplayName.Trim(),Role=role,PasswordHash=PasswordHasher.Hash(req.Password!),Enabled=true};db.Users.Add(u);await db.SaveChangesAsync(ct);await audit.Write(actor.Identity?.Name??"unknown","user.create","UserAccount",u.Id.ToString(),new{u.Username,u.Role},http,ct);return Results.Created($"/api/users/{u.Id}",u);
}).RequireAuthorization("Administrator");
api.MapPut("/users/{id:guid}",async(Guid id,UserUpdateRequest req,ClaimsPrincipal actor,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    await using var tx=await db.Database.BeginTransactionAsync(ct);
    await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(4848135810)",ct);
    var u=await db.Users.FindAsync([id],ct);if(u is null)return Results.NotFound();
    var role=NormalizeRole(req.Role??u.Role);if(role is null)return Results.BadRequest(new{error="Role must be Administrator or IT Engineer"});var enabled=req.Enabled??u.Enabled;
    if(u.Enabled&&u.Role=="Administrator"&&(!enabled||role!="Administrator")&&await db.Users.CountAsync(x=>x.Enabled&&x.Role=="Administrator",ct)<=1)return Results.BadRequest(new{error="Нельзя отключить или понизить последнего Administrator"});
    var passwordChanged=!string.IsNullOrWhiteSpace(req.Password);var securityChanged=passwordChanged||!string.Equals(role,u.Role,StringComparison.Ordinal)||enabled!=u.Enabled;
    if(passwordChanged){if(!StrongPassword(req.Password))return Results.BadRequest(new{error="Password must contain at least 12 characters and must not be a placeholder"});u.PasswordHash=PasswordHasher.Hash(req.Password!);}
    if(!string.IsNullOrWhiteSpace(req.DisplayName))u.DisplayName=req.DisplayName.Trim();u.Role=role;u.Enabled=enabled;if(securityChanged)u.AuthVersion++;
    await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);await audit.Write(actor.Identity?.Name??"unknown","user.update","UserAccount",id.ToString(),new{u.Username,u.Role,u.Enabled,passwordChanged,sessionVersionChanged=securityChanged},http,ct);return Results.Ok(u);
}).RequireAuthorization("Administrator");
api.MapGet("/system/status",async(AppDbContext db,IConfiguration configuration,NotificationSecretProtector notificationProtector,CancellationToken ct)=>
{
    var now=DateTimeOffset.UtcNow;
    var storage=PackageStorageHealth.Check(configuration);
    var commandStates=await db.RemoteCommands.AsNoTracking().GroupBy(x=>x.State).Select(g=>new{state=g.Key,count=g.Count()}).ToListAsync(ct);
    var failed24h=await db.RemoteCommands.AsNoTracking().CountAsync(x=>x.State==CommandState.Failed&&x.CompletedAt>=now.AddHours(-24),ct);
    var automationFailed24h=await db.AutomationRuns.AsNoTracking().CountAsync(x=>x.Status=="Failed"&&x.FinishedAt>=now.AddHours(-24),ct);
    var staleAgents=await db.Devices.AsNoTracking().CountAsync(x=>x.ArchivedAt==null&&x.Managed&&x.AgentId!=null&&x.LastSeenAt<now.AddMinutes(-3),ct);
    var staleRelays=await db.Relays.AsNoTracking().CountAsync(x=>x.Enabled&&x.LastSeenAt<now.AddSeconds(-90),ct);
    var maintenanceActive=await db.Devices.AsNoTracking().CountAsync(x=>x.ArchivedAt==null&&x.State==DeviceState.Maintenance,ct);
    var maintenanceExpiringHour=await db.Devices.AsNoTracking().CountAsync(x=>x.ArchivedAt==null&&x.State==DeviceState.Maintenance&&x.MaintenanceUntil!=null&&x.MaintenanceUntil<=now.AddHours(1),ct);
    var oldestQueued=await db.RemoteCommands.AsNoTracking().Where(x=>x.State==CommandState.Queued).OrderBy(x=>x.CreatedAt).Select(x=>(DateTimeOffset?)x.CreatedAt).FirstOrDefaultAsync(ct);
    var notificationPending=await db.NotificationOutbox.AsNoTracking().CountAsync(x=>x.State==NotificationDeliveryState.Pending,ct);
    var notificationDeadLetter24h=await db.NotificationOutbox.AsNoTracking().CountAsync(x=>x.State==NotificationDeliveryState.DeadLetter&&x.CreatedAt>=now.AddHours(-24),ct);
    var notificationKeyConfigured=notificationProtector.IsConfigured;var notificationPreviousKeyConfigured=notificationProtector.HasPreviousKey;
    return Results.Ok(new{version=appVersion,time=now,storage,commandStates,failed24h,automationFailed24h,staleAgents,staleRelays,maintenanceActive,maintenanceExpiringHour,oldestQueued,notificationPending,notificationDeadLetter24h,notificationKeyConfigured,notificationPreviousKeyConfigured});
}).RequireAuthorization("Administrator");
api.MapGet("/system/config-export",async(ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var exportedAt=DateTimeOffset.UtcNow;
    var automationRows=await db.AutomationRules.AsNoTracking().OrderBy(x=>x.Name).ToListAsync(ct);
    var automations=automationRows.Select(x=>
    {
        var safeActionsJson=RedactAutomationActionsForExport(x.ActionsJson,out var privilegedArgumentsRedacted);
        return new{x.Id,x.Name,x.TriggerKind,x.TriggerJson,ActionsJson=safeActionsJson,x.Enabled,x.CreatedAt,privilegedArgumentsRedacted};
    }).ToList();
    var payload=new
    {
        format="InfraControlConfigExport",formatVersion=1,apiVersion=appVersion,exportedAt,
        sites=await db.Sites.AsNoTracking().OrderBy(x=>x.Code).Select(x=>new{x.Id,x.Name,x.Code,x.Description,x.CreatedAt}).ToListAsync(ct),
        relays=await db.Relays.AsNoTracking().OrderBy(x=>x.Name).Select(x=>new{x.Id,x.SiteId,x.Name,x.Version,x.Platform,x.Enabled,x.CapabilitiesJson}).ToListAsync(ct),
        alertRules=await db.AlertRules.AsNoTracking().OrderBy(x=>x.Name).ToListAsync(ct),
        notificationChannels=await db.NotificationChannels.AsNoTracking().OrderBy(x=>x.Name).Select(x=>new{x.Id,x.Name,x.Kind,x.Enabled,x.TargetHint,x.CreatedAt,x.UpdatedAt,credentialsExported=false}).ToListAsync(ct),
        alertNotificationBindings=await db.AlertNotificationBindings.AsNoTracking().OrderBy(x=>x.AlertRuleId).ThenBy(x=>x.NotificationChannelId).Select(x=>new{x.AlertRuleId,x.NotificationChannelId,x.NotifyOnOpen,x.NotifyOnResolve}).ToListAsync(ct),
        automations,
        assets=await db.Assets.AsNoTracking().OrderBy(x=>x.InventoryNumber).Select(x=>new{x.Id,x.DeviceId,x.InventoryNumber,x.ResponsiblePerson,x.Department,x.Room,x.LifecycleStatus,x.PurchaseDate,x.WarrantyUntil,x.ArchivedAt,x.ArchivedBy}).ToListAsync(ct)
    };
    var actor=user.Identity?.Name??"unknown";await audit.Write(actor,"system.config-export",null,null,new{exportedAt,siteCount=payload.sites.Count,relayCount=payload.relays.Count,alertRuleCount=payload.alertRules.Count,notificationChannelCount=payload.notificationChannels.Count,notificationBindingCount=payload.alertNotificationBindings.Count,automationCount=payload.automations.Count,assetCount=payload.assets.Count,redactedAutomationCount=payload.automations.Count(x=>x.privilegedArgumentsRedacted)},http,ct);
    var bytes=JsonSerializer.SerializeToUtf8Bytes(payload,new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true,Converters={new JsonStringEnumConverter()}});
    return Results.File(bytes,"application/json",$"infracontrol-config-{exportedAt:yyyyMMdd-HHmmss}.json");
}).RequireAuthorization("Administrator");

api.MapGet("/sites",async(AppDbContext db)=>await db.Sites.AsNoTracking().OrderBy(x=>x.Name).ToListAsync());
api.MapPost("/sites",async(SiteCreateRequest req,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var name=req.Name?.Trim()??"";var code=(req.Code??"").Trim().ToLowerInvariant();
    if(name.Length is <1 or >160)return Results.BadRequest(new{error="Site name is required and must be <= 160 characters"});
    if(!System.Text.RegularExpressions.Regex.IsMatch(code,"^[a-z0-9][a-z0-9_-]{1,63}$"))return Results.BadRequest(new{error="Site code must be 2-64 characters: a-z, 0-9, _ or -"});
    if(await db.Sites.AnyAsync(x=>x.Code==code,ct))return Results.Conflict(new{error="Site code already exists"});
    var site=new Site{Name=name,Code=code,Description=string.IsNullOrWhiteSpace(req.Description)?null:req.Description.Trim()};db.Sites.Add(site);await db.SaveChangesAsync(ct);
    await audit.Write(user.Identity?.Name??"unknown","site.create","Site",site.Id.ToString(),new{site.Name,site.Code},http,ct);return Results.Created($"/api/sites/{site.Id}",site);
}).RequireAuthorization("Administrator");
api.MapPut("/sites/{id:guid}",async(Guid id,SiteUpdateRequest req,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var site=await db.Sites.FindAsync([id],ct);if(site is null)return Results.NotFound();var name=req.Name?.Trim()??"";
    if(name.Length is <1 or >160)return Results.BadRequest(new{error="Site name is required and must be <= 160 characters"});
    site.Name=name;site.Description=string.IsNullOrWhiteSpace(req.Description)?null:req.Description.Trim();await db.SaveChangesAsync(ct);
    await audit.Write(user.Identity?.Name??"unknown","site.update","Site",site.Id.ToString(),new{site.Name,site.Code},http,ct);return Results.Ok(site);
}).RequireAuthorization("Administrator");
api.MapDelete("/sites/{id:guid}",async(Guid id,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var site=await db.Sites.FindAsync([id],ct);if(site is null)return Results.NotFound();
    var siteKey=id.ToString().ToLowerInvariant();if(await db.Relays.AnyAsync(x=>x.SiteId==id,ct)||await db.Devices.AnyAsync(x=>x.SiteId==id,ct)||await db.AlertRules.AnyAsync(x=>x.SiteId==id,ct)||await db.AutomationRules.AnyAsync(x=>x.TriggerJson.ToLower().Contains(siteKey),ct))return Results.Conflict(new{error="Site is still referenced by relays, devices, alert rules or automations"});
    db.Sites.Remove(site);await db.SaveChangesAsync(ct);await audit.Write(user.Identity?.Name??"unknown","site.delete","Site",id.ToString(),new{site.Name,site.Code},http,ct);return Results.NoContent();
}).RequireAuthorization("Administrator");
api.MapGet("/relays",async(AppDbContext db)=>await db.Relays.AsNoTracking().OrderByDescending(x=>x.LastSeenAt).ToListAsync());
api.MapPut("/relays/{id:guid}",async(Guid id,RelayUpdateRequest req,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var relay=await db.Relays.FindAsync([id],ct);if(relay is null)return Results.NotFound();
    if(req.Name is not null){var name=req.Name.Trim();if(name.Length is <1 or >200)return Results.BadRequest(new{error="Relay name must be 1-200 characters"});if(await db.Relays.AnyAsync(x=>x.Id!=id&&x.SiteId==relay.SiteId&&x.Name==name,ct))return Results.Conflict(new{error="Relay name already exists on this site"});relay.Name=name;}
    var disabling=req.Enabled==false&&relay.Enabled;var cancelledOutstandingCommands=0;
    if(req.Enabled.HasValue)relay.Enabled=req.Enabled.Value;
    if(disabling)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var now=DateTimeOffset.UtcNow;
        cancelledOutstandingCommands=await db.RemoteCommands.Where(x=>x.RelayId==id&&x.Target==CommandTarget.Relay&&x.CompletedAt==null&&(x.State==CommandState.Queued||x.State==CommandState.Dispatched||x.State==CommandState.Running)).ExecuteUpdateAsync(setters=>setters
            .SetProperty(x=>x.State,CommandState.Cancelled).SetProperty(x=>x.CompletedAt,now).SetProperty(x=>x.DispatchToken,(string?)null).SetProperty(x=>x.ResultText,"Cancelled because Relay was disabled"),ct);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }
    else await db.SaveChangesAsync(ct);
    await audit.Write(user.Identity?.Name??"unknown","relay.update","RelayNode",id.ToString(),new{relay.Name,relay.Enabled,cancelledOutstandingCommands},http,ct);return Results.Ok(relay);
}).RequireAuthorization("Administrator");
api.MapDelete("/relays/{id:guid}",async(Guid id,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var relay=await db.Relays.FindAsync([id],ct);if(relay is null)return Results.NotFound();if(await db.Devices.AnyAsync(x=>x.RelayId==id,ct))return Results.Conflict(new{error="Relay still has assigned devices"});
    db.Relays.Remove(relay);await db.SaveChangesAsync(ct);await audit.Write(user.Identity?.Name??"unknown","relay.delete","RelayNode",id.ToString(),new{relay.Name},http,ct);return Results.NoContent();
}).RequireAuthorization("Administrator");
api.MapGet("/devices",async(string? kind,string? state,string? search,Guid? siteId,bool? archived,AppDbContext db)=>
{
    var showArchived=archived==true;
    var q=db.Devices.AsNoTracking().Where(x=>showArchived?x.ArchivedAt!=null:x.ArchivedAt==null);
    if(siteId.HasValue)q=q.Where(x=>x.SiteId==siteId.Value);
    if(Enum.TryParse<DeviceKind>(kind,true,out var k))q=q.Where(x=>x.Kind==k);
    if(Enum.TryParse<DeviceState>(state,true,out var s))q=q.Where(x=>x.State==s);
    if(!string.IsNullOrWhiteSpace(search)){var z=search.Trim().ToLower();q=q.Where(x=>x.Name.ToLower().Contains(z)||(x.Hostname??"").ToLower().Contains(z)||(x.IpAddress??"").Contains(z)||(x.MacAddress??"").ToLower().Contains(z));}
    return Results.Ok(await q.OrderBy(x=>x.Name).Take(2000).ToListAsync());
});
api.MapGet("/devices/{id:guid}",async(Guid id,ClaimsPrincipal user,AppDbContext db)=>
{
    var d=await db.Devices.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id);if(d is null)return Results.NotFound();
    var metrics=await db.MetricSamples.AsNoTracking().Where(x=>x.DeviceId==id).OrderByDescending(x=>x.CapturedAt).Take(200).ToListAsync();
    var changes=await db.InventoryChanges.AsNoTracking().Where(x=>x.DeviceId==id).OrderByDescending(x=>x.DetectedAt).Take(100).ToListAsync();
    var alerts=await db.AlertIncidents.AsNoTracking().Where(x=>x.DeviceId==id).OrderByDescending(x=>x.OpenedAt).Take(50).ToListAsync();
    var commandRows=await db.RemoteCommands.AsNoTracking().Where(x=>x.DeviceId==id).OrderByDescending(x=>x.CreatedAt).Take(50).ToListAsync();
    var commands=commandRows.Select(x=>CommandForUser(x,user.IsInRole("Administrator"))).ToList();
    var printer=await db.PrinterStatuses.AsNoTracking().FirstOrDefaultAsync(x=>x.DeviceId==id);
    var interfaces=await db.NetworkInterfaces.AsNoTracking().Where(x=>x.DeviceId==id).OrderBy(x=>x.IfIndex).ToListAsync();
    var snapshot=await db.DeviceSnapshots.AsNoTracking().Where(x=>x.DeviceId==id).OrderByDescending(x=>x.CapturedAt).FirstOrDefaultAsync();
    object? latestSnapshot=null;
    if(snapshot is not null)
    {
        try{using var doc=JsonDocument.Parse(snapshot.PayloadJson);latestSnapshot=new{snapshot.CapturedAt,payload=doc.RootElement.Clone()};}
        catch(JsonException){latestSnapshot=new{snapshot.CapturedAt,payload=(object?)null};}
    }
    return Results.Ok(new{device=d,metrics,changes,alerts,commands,printer,interfaces,latestSnapshot});
});
api.MapPut("/devices/{id:guid}",async(Guid id,DeviceUpdateRequest req,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var d=await db.Devices.FirstOrDefaultAsync(x=>x.Id==id,ct);if(d is null)return Results.NotFound();
    if(req.Name is not null){var name=req.Name.Trim();if(name.Length is <1 or >200)return Results.BadRequest(new{error="Device name must be 1-200 characters"});d.Name=name;}
    if(req.WakeOnLanEnabled.HasValue)d.WakeOnLanEnabled=req.WakeOnLanEnabled.Value;
    if(req.BroadcastAddress is not null)
    {
        var broadcast=req.BroadcastAddress.Trim();if(broadcast.Length==0)d.BroadcastAddress=null;
        else if(!System.Net.IPAddress.TryParse(broadcast,out var parsedBroadcast)||parsedBroadcast.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork)return Results.BadRequest(new{error="BroadcastAddress must be a valid IPv4 address"});
        else d.BroadcastAddress=broadcast;
    }
    if(req.MetadataJson is not null)
    {
        if(req.MetadataJson.Length>65535)return Results.BadRequest(new{error="MetadataJson is too large"});
        try{using var metadata=JsonDocument.Parse(req.MetadataJson);if(metadata.RootElement.ValueKind!=JsonValueKind.Object)return Results.BadRequest(new{error="MetadataJson must contain a JSON object"});}catch(JsonException){return Results.BadRequest(new{error="MetadataJson must contain valid JSON"});}
        d.MetadataJson=req.MetadataJson;
    }
    var resolvedMaintenanceAlerts=0;var now=DateTimeOffset.UtcNow;
    if(!req.Maintenance.HasValue&&(req.MaintenanceUntil.HasValue||req.MaintenanceReason is not null))return Results.BadRequest(new{error="maintenanceUntil/maintenanceReason require maintenance=true"});
    if(req.Maintenance.HasValue)
    {
        var maintenanceError=ValidateMaintenanceRequest(req.Maintenance.Value,req.MaintenanceUntil,req.MaintenanceReason,now);if(maintenanceError is not null)return Results.BadRequest(new{error=maintenanceError});
        ApplyMaintenance(d,req.Maintenance.Value,req.MaintenanceUntil,req.MaintenanceReason,user.Identity?.Name??"unknown",now);
    }
    if(req.Maintenance==true)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var openAlerts=await db.AlertIncidents.Where(x=>x.DeviceId==id&&x.ResolvedAt==null).ToListAsync(ct);foreach(var incident in openAlerts)incident.ResolvedAt=now;resolvedMaintenanceAlerts=openAlerts.Count;await AlertNotificationOutbox.EnqueueTrackedAsync(db,ct);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }
    else await db.SaveChangesAsync(ct);
    var auditAction=req.Maintenance==true?"device.maintenance-start":req.Maintenance==false?"device.maintenance-end":"device.update";await audit.Write(user.Identity?.Name??"unknown",auditAction,"Device",id.ToString(),new{request=req,resolvedMaintenanceAlerts},http,ct);return Results.Ok(d);
}).RequireAuthorization("Operator");
api.MapPost("/devices/maintenance/bulk",async(BulkMaintenanceRequest req,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var requested=(req.DeviceIds??[]).Distinct().ToList();if(requested.Count==0)return Results.BadRequest(new{error="deviceIds required"});if(requested.Count>500)return Results.BadRequest(new{error="Maintenance limit is 500 devices"});
    var now=DateTimeOffset.UtcNow;var maintenanceError=ValidateMaintenanceRequest(req.Maintenance,req.MaintenanceUntil,req.MaintenanceReason,now);if(maintenanceError is not null)return Results.BadRequest(new{error=maintenanceError});
    var devices=await db.Devices.Where(x=>requested.Contains(x.Id)).ToListAsync(ct);var changed=new List<Guid>();var skipped=new List<object>();var actor=user.Identity?.Name??"unknown";
    foreach(var d in devices)
    {
        if(d.ArchivedAt is not null){skipped.Add(new{d.Id,d.Name,reason="Device archived"});continue;}
        ApplyMaintenance(d,req.Maintenance,req.MaintenanceUntil,req.MaintenanceReason,actor,now);changed.Add(d.Id);
    }
    foreach(var missing in requested.Except(devices.Select(x=>x.Id)))skipped.Add(new{Id=missing,Name="",reason="Device not found"});
    var resolvedAlerts=0;
    if(req.Maintenance&&changed.Count>0)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var openAlerts=await db.AlertIncidents.Where(x=>changed.Contains(x.DeviceId)&&x.ResolvedAt==null).ToListAsync(ct);foreach(var incident in openAlerts)incident.ResolvedAt=now;resolvedAlerts=openAlerts.Count;await AlertNotificationOutbox.EnqueueTrackedAsync(db,ct);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
    }
    else await db.SaveChangesAsync(ct);
    await audit.Write(actor,req.Maintenance?"device.maintenance-bulk-start":"device.maintenance-bulk-end","Device",null,new{requested=requested.Count,changed=changed.Count,devices=changed,skipped=skipped.Count,resolvedAlerts,req.MaintenanceUntil,req.MaintenanceReason},http,ct);
    return Results.Ok(new{requested=requested.Count,changed,skipped});
}).RequireAuthorization("Operator");

api.MapPost("/devices/{id:guid}/archive",async(Guid id,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var d=await db.Devices.FirstOrDefaultAsync(x=>x.Id==id,ct);if(d is null)return Results.NotFound();if(d.ArchivedAt is not null)return Results.NoContent();
    var now=DateTimeOffset.UtcNow;var actor=user.Identity?.Name??"unknown";d.ArchivedAt=now;d.ArchivedBy=actor;d.State=DeviceState.Maintenance;d.MaintenanceStartedAt=null;d.MaintenanceUntil=null;d.MaintenanceReason=null;d.MaintenanceBy=null;
    await using var tx=await db.Database.BeginTransactionAsync(ct);
    var cancelledCommands=await db.RemoteCommands.Where(x=>x.DeviceId==id&&x.CompletedAt==null&&(x.State==CommandState.Queued||x.State==CommandState.Dispatched||x.State==CommandState.Running)).ExecuteUpdateAsync(setters=>setters
        .SetProperty(x=>x.State,CommandState.Cancelled).SetProperty(x=>x.CompletedAt,now).SetProperty(x=>x.DispatchToken,(string?)null).SetProperty(x=>x.ResultText,"Cancelled because device was archived"),ct);
    var openAlerts=await db.AlertIncidents.Where(x=>x.DeviceId==id&&x.ResolvedAt==null).ToListAsync(ct);foreach(var incident in openAlerts)incident.ResolvedAt=now;var resolvedAlerts=openAlerts.Count;await AlertNotificationOutbox.EnqueueTrackedAsync(db,ct);
    await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);await audit.Write(actor,"device.archive","Device",id.ToString(),new{d.Name,d.AgentId,d.IpAddress,cancelledCommands,resolvedAlerts},http,ct);return Results.NoContent();
}).RequireAuthorization("Administrator");
api.MapPost("/devices/{id:guid}/restore",async(Guid id,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var d=await db.Devices.FirstOrDefaultAsync(x=>x.Id==id,ct);if(d is null)return Results.NotFound();if(d.ArchivedAt is null)return Results.NoContent();
    var actor=user.Identity?.Name??"unknown";d.ArchivedAt=null;d.ArchivedBy=null;d.State=DeviceState.Unknown;d.MaintenanceStartedAt=null;d.MaintenanceUntil=null;d.MaintenanceReason=null;d.MaintenanceBy=null;await db.SaveChangesAsync(ct);await audit.Write(actor,"device.restore","Device",id.ToString(),new{d.Name,d.AgentId,d.IpAddress},http,ct);return Results.NoContent();
}).RequireAuthorization("Administrator");
api.MapGet("/devices/{id:guid}/metrics/history",async(Guid id,string? keys,int? hours,int? points,AppDbContext db,CancellationToken ct)=>
{
    var exists=await db.Devices.AsNoTracking().AnyAsync(x=>x.Id==id,ct);if(!exists)return Results.NotFound();
    var wanted=(keys??"cpu.load,memory.used_percent,disk.free_percent_min,network.ping_ms").Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).Where(x=>x.Length<=128).ToArray();
    if(wanted.Length==0)return Results.BadRequest(new{error="At least one metric key is required"});var historyHours=Math.Clamp(hours??24,1,168);var historyPoints=Math.Clamp(points??240,30,1000);var since=DateTimeOffset.UtcNow.AddHours(-historyHours);var series=new Dictionary<string,List<object>>(StringComparer.OrdinalIgnoreCase);
    foreach(var key in wanted)
    {
        var rows=await db.MetricSamples.AsNoTracking().Where(x=>x.DeviceId==id&&x.Key==key&&x.CapturedAt>=since).OrderByDescending(x=>x.CapturedAt).Take(25000).Select(x=>new{x.CapturedAt,x.Value,x.Unit}).ToListAsync(ct);
        rows.Reverse();
        var sampled=rows.Count<=historyPoints?rows:Enumerable.Range(0,historyPoints).Select(i=>rows[(int)Math.Round(i*(rows.Count-1d)/(historyPoints-1d))]).ToList();
        series[key]=sampled.Select(x=>(object)new{at=x.CapturedAt,value=x.Value,unit=x.Unit}).ToList();
    }
    return Results.Ok(new{deviceId=id,hours=historyHours,points=historyPoints,generatedAt=DateTimeOffset.UtcNow,series});
});
api.MapPost("/devices/{id:guid}/commands",async(Guid id,CommandRequest req,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var d=await db.Devices.FirstOrDefaultAsync(x=>x.Id==id,ct);if(d is null)return Results.NotFound();if(d.ArchivedAt is not null)return Results.Conflict(new{error="Archived devices cannot receive commands"});
    if(!CommandCatalog.TryGetTarget(req.Type,out var target))return Results.BadRequest(new{error=$"Неподдерживаемая команда: {req.Type}"});
    if(req.Arguments.ValueKind==JsonValueKind.Object&&req.Arguments.GetRawText().Length>65535)return Results.BadRequest(new{error="Command arguments are too large"});
    var commandError=CommandCatalog.ValidateArguments(req.Type,req.Arguments);if(commandError is not null)return Results.BadRequest(new{error=commandError});
    if(CommandCatalog.RequiresAdministrator(req.Type)&&!user.IsInRole("Administrator"))return Results.Forbid();
    if(target==CommandTarget.Agent&&(string.IsNullOrWhiteSpace(d.AgentId)||!d.Managed))return Results.BadRequest(new{error="На устройстве нет активного CompanyMonitor Agent"});
    if(target==CommandTarget.Relay&&d.RelayId is null)return Results.BadRequest(new{error="У устройства не назначен Relay"});
    if(req.Type.Equals("WakeOnLan",StringComparison.OrdinalIgnoreCase)&&(!d.WakeOnLanEnabled||string.IsNullOrWhiteSpace(d.MacAddress)))
        return Results.BadRequest(new{error="Wake-on-LAN не настроен: требуется MAC и включённый WOL в карточке устройства"});
    var args=CommandCatalog.ParseArguments(req.Arguments);
    if(target==CommandTarget.Relay)CommandCatalog.EnrichRelayArguments(d,args);
    var cmd=new RemoteCommand{DeviceId=id,RelayId=d.RelayId,Target=target,Type=req.Type,ArgumentsJson=JsonSerializer.Serialize(args),RequestedBy=user.Identity?.Name??"unknown"};
    db.RemoteCommands.Add(cmd);await db.SaveChangesAsync(ct);await audit.Write(cmd.RequestedBy,"command.create","Device",id.ToString(),new{cmd.Id,cmd.Type,cmd.Target},http,ct);return Results.Accepted($"/api/commands/{cmd.Id}",cmd);
}).RequireAuthorization("Operator");
api.MapPost("/commands/bulk",async(BulkCommandRequest req,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var allIds=(req.DeviceIds??[]).Distinct().ToList();if(allIds.Count==0)return Results.BadRequest(new{error="deviceIds required"});if(allIds.Count>500)return Results.BadRequest(new{error="Bulk command limit is 500 devices"});var ids=allIds;
    if(!CommandCatalog.TryGetTarget(req.Type,out var target))return Results.BadRequest(new{error=$"Неподдерживаемая команда: {req.Type}"});
    if(req.Arguments.ValueKind==JsonValueKind.Object&&req.Arguments.GetRawText().Length>65535)return Results.BadRequest(new{error="Command arguments are too large"});
    var commandError=CommandCatalog.ValidateArguments(req.Type,req.Arguments);if(commandError is not null)return Results.BadRequest(new{error=commandError});
    if(CommandCatalog.RequiresAdministrator(req.Type)&&!user.IsInRole("Administrator"))return Results.Forbid();
    var devices=await db.Devices.Where(x=>ids.Contains(x.Id)).ToListAsync(ct);var queued=new List<Guid>();var skipped=new List<object>();
    foreach(var d in devices)
    {
        string? reason=d.ArchivedAt is not null?"Device archived":null;
        if(reason is null&&target==CommandTarget.Agent&&(string.IsNullOrWhiteSpace(d.AgentId)||!d.Managed))reason="Agent unavailable";
        else if(reason is null&&target==CommandTarget.Relay&&d.RelayId is null)reason="Relay unavailable";
        else if(reason is null&&req.Type.Equals("WakeOnLan",StringComparison.OrdinalIgnoreCase)&&(!d.WakeOnLanEnabled||string.IsNullOrWhiteSpace(d.MacAddress)))reason="WOL not configured";
        if(reason is not null){skipped.Add(new{deviceId=d.Id,d.Name,reason});continue;}
        var args=CommandCatalog.ParseArguments(req.Arguments);if(target==CommandTarget.Relay)CommandCatalog.EnrichRelayArguments(d,args);
        var cmd=new RemoteCommand{DeviceId=d.Id,RelayId=d.RelayId,Target=target,Type=req.Type,ArgumentsJson=JsonSerializer.Serialize(args),RequestedBy=user.Identity?.Name??"unknown"};db.RemoteCommands.Add(cmd);queued.Add(cmd.Id);
    }
    foreach(var missing in ids.Except(devices.Select(x=>x.Id)))skipped.Add(new{deviceId=missing,name="",reason="Device not found"});
    await db.SaveChangesAsync(ct);await audit.Write(user.Identity?.Name??"unknown","command.bulk","Device",null,new{req.Type,requested=ids.Count,queued=queued.Count,skipped=skipped.Count},http,ct);
    return Results.Accepted(value:new{requested=ids.Count,queued,skipped});
}).RequireAuthorization("Operator");
api.MapGet("/commands/{id:guid}",async(Guid id,ClaimsPrincipal user,AppDbContext db)=>await db.RemoteCommands.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id) is { } c?Results.Ok(CommandForUser(c,user.IsInRole("Administrator"))):Results.NotFound());
api.MapPost("/commands/{id:guid}/cancel",async(Guid id,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var c=await db.RemoteCommands.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id,ct);if(c is null)return Results.NotFound();if(CommandCatalog.RequiresAdministrator(c.Type)&&!user.IsInRole("Administrator"))return Results.Forbid();
    var completedAt=DateTimeOffset.UtcNow;
    var updated=await db.RemoteCommands.Where(x=>x.Id==id&&x.State==CommandState.Queued&&x.CompletedAt==null).ExecuteUpdateAsync(setters=>setters
        .SetProperty(x=>x.State,CommandState.Cancelled)
        .SetProperty(x=>x.CompletedAt,completedAt)
        .SetProperty(x=>x.ResultText,"Cancelled before dispatch"),ct);
    if(updated!=1)return Results.Conflict(new{error="Command is no longer queued and cannot be cancelled safely"});
    await audit.Write(user.Identity?.Name??"unknown","command.cancel","RemoteCommand",id.ToString(),new{c.DeviceId,c.Type},http,ct);return Results.NoContent();
}).RequireAuthorization("Operator");
api.MapGet("/devices/{id:guid}/rdp",async(Guid id,AppDbContext db)=>
{
    var d=await db.Devices.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id&&x.ArchivedAt==null);if(d is null||!System.Net.IPAddress.TryParse(d.IpAddress,out var address)||address.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork)return Results.NotFound();var body=$"full address:s:{address}\nprompt for credentials:i:1\nauthentication level:i:2\nredirectclipboard:i:1\nredirectprinters:i:0\nspan monitors:i:1\n";return Results.File(Encoding.UTF8.GetBytes(body),"application/x-rdp",$"{d.Name}.rdp");
});

api.MapGet("/alerts",async(bool? activeOnly,Guid? siteId,AppDbContext db)=>
{
    var onlyActive=activeOnly??false;var q=db.AlertIncidents.AsNoTracking().Where(x=>!onlyActive||x.ResolvedAt==null);
    if(siteId.HasValue)q=q.Where(x=>db.Devices.Any(d=>d.Id==x.DeviceId&&d.SiteId==siteId.Value));
    return Results.Ok(await q.OrderByDescending(x=>x.OpenedAt).Take(1000).ToListAsync());
});
api.MapGet("/alert-rules",async(AppDbContext db)=>await db.AlertRules.AsNoTracking().OrderBy(x=>x.Name).ToListAsync());
api.MapPost("/alert-rules",async(AlertRule rule,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>{var error=ValidateAlertRule(rule);if(error is not null)return Results.BadRequest(new{error});if(rule.SiteId.HasValue&&!await db.Sites.AnyAsync(x=>x.Id==rule.SiteId.Value,ct))return Results.BadRequest(new{error="Site not found"});rule.Id=Guid.NewGuid();rule.Name=rule.Name.Trim();rule.MetricKey=rule.MetricKey.Trim();db.AlertRules.Add(rule);await db.SaveChangesAsync(ct);await audit.Write(user.Identity?.Name??"unknown","alert-rule.create","AlertRule",rule.Id.ToString(),new{rule.Name,rule.SiteId,rule.MetricKey,rule.Threshold,rule.Severity},http,ct);return Results.Created($"/api/alert-rules/{rule.Id}",rule);}).RequireAuthorization("Operator");
api.MapPut("/alert-rules/{id:guid}",async(Guid id,AlertRule req,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>{var error=ValidateAlertRule(req);if(error is not null)return Results.BadRequest(new{error});if(req.SiteId.HasValue&&!await db.Sites.AnyAsync(x=>x.Id==req.SiteId.Value,ct))return Results.BadRequest(new{error="Site not found"});var x=await db.AlertRules.FindAsync([id],ct);if(x is null)return Results.NotFound();x.Name=req.Name.Trim();x.SiteId=req.SiteId;x.DeviceKind=req.DeviceKind;x.MetricKey=req.MetricKey.Trim();x.Operator=req.Operator;x.Threshold=req.Threshold;x.DurationSeconds=req.DurationSeconds;x.Severity=req.Severity;x.Enabled=req.Enabled;await db.SaveChangesAsync(ct);await audit.Write(user.Identity?.Name??"unknown","alert-rule.update","AlertRule",id.ToString(),new{x.Name,x.SiteId,x.Enabled,x.Threshold,x.Severity},http,ct);return Results.Ok(x);}).RequireAuthorization("Operator");
api.MapPost("/alerts/{id:guid}/ack",async(Guid id,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>{var x=await db.AlertIncidents.FindAsync([id],ct);if(x is null)return Results.NotFound();if(x.Acknowledged)return Results.NoContent();var actor=user.Identity?.Name??"unknown";x.Acknowledged=true;x.AcknowledgedAt=DateTimeOffset.UtcNow;x.AcknowledgedBy=actor;await db.SaveChangesAsync(ct);await audit.Write(actor,"alert.ack","AlertIncident",id.ToString(),new{x.DeviceId,x.AlertRuleId,x.AcknowledgedAt},http,ct);return Results.NoContent();}).RequireAuthorization("Operator");
api.MapDelete("/alert-rules/{id:guid}",async(Guid id,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>{var x=await db.AlertRules.FindAsync([id],ct);if(x is null)return Results.NotFound();await using var tx=await db.Database.BeginTransactionAsync(ct);var now=DateTimeOffset.UtcNow;var open=await db.AlertIncidents.Where(i=>i.AlertRuleId==id&&i.ResolvedAt==null).ToListAsync(ct);foreach(var incident in open)incident.ResolvedAt=now;await AlertNotificationOutbox.EnqueueTrackedAsync(db,ct);await db.SaveChangesAsync(ct);await db.AlertNotificationBindings.Where(b=>b.AlertRuleId==id).ExecuteDeleteAsync(ct);db.AlertRules.Remove(x);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);await audit.Write(user.Identity?.Name??"unknown","alert-rule.delete","AlertRule",id.ToString(),new{x.Name,resolvedIncidents=open.Count},http,ct);return Results.NoContent();}).RequireAuthorization("Administrator");
api.MapGet("/notification-channels",async(NotificationSecretProtector protector,AppDbContext db,CancellationToken ct)=>
{
    var rows=await db.NotificationChannels.AsNoTracking().OrderBy(x=>x.Name).ToListAsync(ct);
    return Results.Ok(new{masterKeyConfigured=protector.IsConfigured,previousKeyConfigured=protector.HasPreviousKey,channels=rows.Select(x=>new{x.Id,x.Name,x.Kind,x.Enabled,x.TargetHint,x.CreatedAt,x.UpdatedAt,configured=!string.IsNullOrWhiteSpace(x.SecretConfigEncrypted)})});
}).RequireAuthorization("Administrator");
api.MapPost("/notification-channels",async(NotificationChannelRequest req,NotificationSecretProtector protector,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    if(!protector.IsConfigured)return Results.Problem(statusCode:503,title:"Notification encryption key is not configured",detail:"Set NOTIFICATION_MASTER_KEY to Base64 for 32 random bytes and restart the API.");
    var name=req.Name?.Trim()??"";if(name.Length is <1 or >200)return Results.BadRequest(new{error="Channel name is required and must be <= 200 characters"});
    if(!Enum.TryParse<NotificationChannelKind>(req.Kind,true,out var kind))return Results.BadRequest(new{error="kind must be Webhook or Telegram"});
    if(req.Config is null)return Results.BadRequest(new{error="config is required"});var validated=NotificationChannelValidator.Validate(kind,req.Config.Value);if(validated.Error is not null)return Results.BadRequest(new{error=validated.Error});
    var channel=new NotificationChannel{Name=name,Kind=kind,Enabled=req.Enabled??true,SecretConfigEncrypted=protector.Protect(validated.NormalizedJson!),TargetHint=validated.TargetHint??""};db.NotificationChannels.Add(channel);await db.SaveChangesAsync(ct);
    await audit.Write(user.Identity?.Name??"unknown","notification-channel.create","NotificationChannel",channel.Id.ToString(),new{channel.Name,channel.Kind,channel.Enabled,channel.TargetHint},http,ct);return Results.Created($"/api/notification-channels/{channel.Id}",new{channel.Id,channel.Name,channel.Kind,channel.Enabled,channel.TargetHint,channel.CreatedAt,channel.UpdatedAt,configured=true});
}).RequireAuthorization("Administrator");
api.MapPut("/notification-channels/{id:guid}",async(Guid id,NotificationChannelRequest req,NotificationSecretProtector protector,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var channel=await db.NotificationChannels.FindAsync([id],ct);if(channel is null)return Results.NotFound();var name=req.Name?.Trim()??channel.Name;if(name.Length is <1 or >200)return Results.BadRequest(new{error="Channel name must be 1-200 characters"});
    var kind=channel.Kind;if(!string.IsNullOrWhiteSpace(req.Kind)&&!Enum.TryParse<NotificationChannelKind>(req.Kind,true,out kind))return Results.BadRequest(new{error="kind must be Webhook or Telegram"});
    if(kind!=channel.Kind&&req.Config is null)return Results.BadRequest(new{error="config is required when changing channel kind"});
    if(req.Config is not null){if(!protector.IsConfigured)return Results.Problem(statusCode:503,title:"Notification encryption key is not configured");var validated=NotificationChannelValidator.Validate(kind,req.Config.Value);if(validated.Error is not null)return Results.BadRequest(new{error=validated.Error});channel.SecretConfigEncrypted=protector.Protect(validated.NormalizedJson!);channel.TargetHint=validated.TargetHint??"";}
    channel.Name=name;channel.Kind=kind;if(req.Enabled.HasValue)channel.Enabled=req.Enabled.Value;channel.UpdatedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync(ct);await audit.Write(user.Identity?.Name??"unknown","notification-channel.update","NotificationChannel",id.ToString(),new{channel.Name,channel.Kind,channel.Enabled,channel.TargetHint,configChanged=req.Config is not null},http,ct);return Results.Ok(new{channel.Id,channel.Name,channel.Kind,channel.Enabled,channel.TargetHint,channel.CreatedAt,channel.UpdatedAt,configured=!string.IsNullOrWhiteSpace(channel.SecretConfigEncrypted)});
}).RequireAuthorization("Administrator");
api.MapPost("/notification-channels/rekey",async(NotificationSecretProtector protector,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    if(!protector.IsConfigured)return Results.Problem(statusCode:503,title:"Notification encryption key is not configured");var rows=await db.NotificationChannels.ToListAsync(ct);await using var tx=await db.Database.BeginTransactionAsync(ct);try{foreach(var channel in rows){var plain=protector.Unprotect(channel.SecretConfigEncrypted);channel.SecretConfigEncrypted=protector.Protect(plain);channel.UpdatedAt=DateTimeOffset.UtcNow;}await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);}catch(Exception ex) when(ex is System.Security.Cryptography.CryptographicException or InvalidOperationException){await tx.RollbackAsync(ct);return Results.Problem(statusCode:409,title:"Notification rekey failed",detail:"One or more channel credentials cannot be decrypted with the configured current/previous master keys.");}
    await audit.Write(user.Identity?.Name??"unknown","notification-channel.rekey","NotificationChannel",null,new{channels=rows.Count,previousKeyConfigured=protector.HasPreviousKey},http,ct);return Results.Ok(new{rekeyed=rows.Count});
}).RequireAuthorization("Administrator");
api.MapDelete("/notification-channels/{id:guid}",async(Guid id,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var channel=await db.NotificationChannels.FindAsync([id],ct);if(channel is null)return Results.NotFound();if(await db.AlertNotificationBindings.AnyAsync(x=>x.NotificationChannelId==id,ct))return Results.Conflict(new{error="Channel is still bound to alert rules"});await using var tx=await db.Database.BeginTransactionAsync(ct);var cancelled=await db.NotificationOutbox.Where(x=>x.NotificationChannelId==id&&x.State==NotificationDeliveryState.Pending).ExecuteUpdateAsync(setters=>setters.SetProperty(x=>x.State,NotificationDeliveryState.DeadLetter).SetProperty(x=>x.LastError,"Channel deleted by Administrator"),ct);db.NotificationChannels.Remove(channel);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);await audit.Write(user.Identity?.Name??"unknown","notification-channel.delete","NotificationChannel",id.ToString(),new{channel.Name,channel.Kind,channel.TargetHint,cancelledPendingDeliveries=cancelled},http,ct);return Results.NoContent();
}).RequireAuthorization("Administrator");
api.MapPost("/notification-channels/{id:guid}/test",async(Guid id,NotificationSender sender,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var channel=await db.NotificationChannels.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==id,ct);if(channel is null)return Results.NotFound();var eventId=Guid.NewGuid();var now=DateTimeOffset.UtcNow;var payload=JsonSerializer.Serialize(new{schema="InfraControl.AlertNotification.v1",eventId,eventKind="Test",eventAt=now,incidentId=(Guid?)null,alertRuleId=(Guid?)null,deviceId=(Guid?)null,severity="Info",title="InfraControl notification test",description="Тестовое уведомление из InfraControl",openedAt=now,resolvedAt=(DateTimeOffset?)null});var result=await sender.SendAsync(channel,eventId,payload,ct);await audit.Write(user.Identity?.Name??"unknown","notification-channel.test","NotificationChannel",id.ToString(),new{channel.Name,channel.Kind,success=result.Success,error=result.Success?null:result.Error},http,ct);if(result.Success)return Results.Ok(new{success=true});return Results.Problem(statusCode:502,title:"Notification test failed",detail:result.Error);
}).RequireAuthorization("Administrator");
api.MapGet("/alert-rules/{id:guid}/notifications",async(Guid id,AppDbContext db,CancellationToken ct)=>
{
    if(!await db.AlertRules.AnyAsync(x=>x.Id==id,ct))return Results.NotFound();var rows=await(from b in db.AlertNotificationBindings.AsNoTracking() join c in db.NotificationChannels.AsNoTracking() on b.NotificationChannelId equals c.Id where b.AlertRuleId==id orderby c.Name select new{b.NotificationChannelId,channelName=c.Name,c.Kind,c.Enabled,b.NotifyOnOpen,b.NotifyOnResolve}).ToListAsync(ct);return Results.Ok(rows);
}).RequireAuthorization("Administrator");
api.MapPut("/alert-rules/{id:guid}/notifications",async(Guid id,AlertNotificationBindingRequest req,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    if(!await db.AlertRules.AnyAsync(x=>x.Id==id,ct))return Results.NotFound();var items=(req.Items??[]).GroupBy(x=>x.NotificationChannelId).Select(g=>g.Last()).ToList();if(items.Count>50)return Results.BadRequest(new{error="At most 50 notification channels may be bound to one alert rule"});var channelIds=items.Select(x=>x.NotificationChannelId).ToArray();var existing=await db.NotificationChannels.AsNoTracking().Where(x=>channelIds.Contains(x.Id)).Select(x=>x.Id).ToListAsync(ct);if(existing.Count!=channelIds.Distinct().Count())return Results.BadRequest(new{error="One or more notification channels do not exist"});await using var tx=await db.Database.BeginTransactionAsync(ct);await db.AlertNotificationBindings.Where(x=>x.AlertRuleId==id).ExecuteDeleteAsync(ct);foreach(var item in items)db.AlertNotificationBindings.Add(new AlertNotificationBinding{AlertRuleId=id,NotificationChannelId=item.NotificationChannelId,NotifyOnOpen=item.NotifyOnOpen,NotifyOnResolve=item.NotifyOnResolve});await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);await audit.Write(user.Identity?.Name??"unknown","alert-rule.notifications","AlertRule",id.ToString(),new{channels=items.Select(x=>new{x.NotificationChannelId,x.NotifyOnOpen,x.NotifyOnResolve}).ToArray()},http,ct);return Results.NoContent();
}).RequireAuthorization("Administrator");
api.MapGet("/notifications/deliveries",async(NotificationDeliveryState? state,AppDbContext db,CancellationToken ct)=>
{
    var q=db.NotificationOutbox.AsNoTracking().AsQueryable();if(state.HasValue)q=q.Where(x=>x.State==state.Value);var rows=await q.OrderByDescending(x=>x.CreatedAt).Take(250).ToListAsync(ct);var channelIds=rows.Select(x=>x.NotificationChannelId).Distinct().ToArray();var names=await db.NotificationChannels.AsNoTracking().Where(x=>channelIds.Contains(x.Id)).ToDictionaryAsync(x=>x.Id,x=>x.Name,ct);return Results.Ok(rows.Select(x=>new{x.Id,x.AlertIncidentId,x.NotificationChannelId,channelName=names.GetValueOrDefault(x.NotificationChannelId,"Deleted channel"),x.EventKind,x.State,x.Attempts,x.NextAttemptAt,x.CreatedAt,x.SentAt,x.LastError}));
}).RequireAuthorization("Administrator");
api.MapPost("/notifications/deliveries/{id:guid}/retry",async(Guid id,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var row=await db.NotificationOutbox.FindAsync([id],ct);if(row is null)return Results.NotFound();if(row.State==NotificationDeliveryState.Sent)return Results.Conflict(new{error="Sent notification cannot be retried"});row.State=NotificationDeliveryState.Pending;row.Attempts=0;row.NextAttemptAt=DateTimeOffset.UtcNow;row.LastError=null;await db.SaveChangesAsync(ct);await audit.Write(user.Identity?.Name??"unknown","notification.retry","NotificationOutboxItem",id.ToString(),new{row.NotificationChannelId,row.AlertIncidentId,row.EventKind},http,ct);return Results.NoContent();
}).RequireAuthorization("Administrator");

api.MapGet("/automations",async(ClaimsPrincipal user,AppDbContext db,CancellationToken ct)=>
{
    var rules=await db.AutomationRules.AsNoTracking().OrderBy(x=>x.Name).ToListAsync(ct);
    var admin=user.IsInRole("Administrator");
    return rules.Select(x=>new {
        x.Id,x.Name,x.TriggerKind,x.TriggerJson,
        actionsJson=admin||!AutomationValidator.RequiresAdministrator(x)?x.ActionsJson:"[]",
        requiresAdministrator=AutomationValidator.RequiresAdministrator(x),x.Enabled,x.CreatedAt
    });
});
api.MapPost("/automations",async(AutomationRule r,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>{var error=AutomationValidator.Validate(r);if(error is not null)return Results.BadRequest(new{error});if(AutomationValidator.RequiresAdministrator(r)&&!user.IsInRole("Administrator"))return Results.Forbid();r.Id=Guid.NewGuid();r.Name=r.Name.Trim();db.AutomationRules.Add(r);await db.SaveChangesAsync(ct);await audit.Write(user.Identity?.Name??"unknown","automation.create","AutomationRule",r.Id.ToString(),new{r.Name,r.TriggerKind},http,ct);return Results.Created($"/api/automations/{r.Id}",r);}).RequireAuthorization("Operator");
api.MapPut("/automations/{id:guid}",async(Guid id,AutomationRule req,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>{var error=AutomationValidator.Validate(req);if(error is not null)return Results.BadRequest(new{error});if(AutomationValidator.RequiresAdministrator(req)&&!user.IsInRole("Administrator"))return Results.Forbid();var x=await db.AutomationRules.FindAsync([id],ct);if(x is null)return Results.NotFound();if(AutomationValidator.RequiresAdministrator(x)&&!user.IsInRole("Administrator"))return Results.Forbid();x.Name=req.Name.Trim();x.TriggerKind=req.TriggerKind;x.TriggerJson=req.TriggerJson;x.ActionsJson=req.ActionsJson;x.Enabled=req.Enabled;await db.SaveChangesAsync(ct);await audit.Write(user.Identity?.Name??"unknown","automation.update","AutomationRule",id.ToString(),new{x.Name,x.Enabled,x.TriggerKind},http,ct);return Results.Ok(x);}).RequireAuthorization("Operator");
api.MapDelete("/automations/{id:guid}",async(Guid id,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>{var x=await db.AutomationRules.FindAsync([id],ct);if(x is null)return Results.NotFound();db.AutomationRules.Remove(x);await db.SaveChangesAsync(ct);await audit.Write(user.Identity?.Name??"unknown","automation.delete","AutomationRule",id.ToString(),new{x.Name},http,ct);return Results.NoContent();}).RequireAuthorization("Administrator");
api.MapGet("/automation-runs",async(AppDbContext db)=>await db.AutomationRuns.AsNoTracking().OrderByDescending(x=>x.StartedAt).Take(500).ToListAsync());
api.MapGet("/updates/packages",async(AppDbContext db)=>await db.NodeUpdatePackages.AsNoTracking().OrderBy(x=>x.Target).ThenBy(x=>x.Platform).ThenByDescending(x=>x.CreatedAt).ToListAsync()).RequireAuthorization("Administrator");
api.MapGet("/updates/status",async(AppDbContext db,CancellationToken ct)=>
{
    var packages=await db.NodeUpdatePackages.AsNoTracking().ToListAsync(ct);
    var versionComparer=Comparer<string>.Create((a,b)=>CompareSafeVersions(a,b));
    var latest=packages.GroupBy(x=>new{x.Target,x.Platform}).Select(g=>g.OrderByDescending(x=>x.Version,versionComparer).ThenByDescending(x=>x.CreatedAt).First()).ToList();
    var agentLatest=latest.Where(x=>x.Target==UpdateTarget.Agent).ToDictionary(x=>x.Platform,StringComparer.OrdinalIgnoreCase);
    var relayLatest=latest.Where(x=>x.Target==UpdateTarget.Relay).ToDictionary(x=>x.Platform,StringComparer.OrdinalIgnoreCase);
    var devices=await db.Devices.AsNoTracking().Where(x=>x.ArchivedAt==null&&x.Managed&&x.AgentId!=null).Select(x=>new{x.Id,x.Name,x.SiteId,x.AgentVersion,x.AgentPlatform,x.LastSeenAt}).ToListAsync(ct);
    var relays=await db.Relays.AsNoTracking().Select(x=>new{x.Id,x.Name,x.SiteId,x.Version,x.Platform,x.LastSeenAt,x.Enabled}).ToListAsync(ct);
    var activeUpdates=await db.RemoteCommands.AsNoTracking().Where(x=>x.CompletedAt==null&&(x.Type=="UpdateAgent"||x.Type=="UpdateRelay")).Select(x=>new{x.DeviceId,x.RelayId,x.Type}).ToListAsync(ct);
    var activeAgentIds=activeUpdates.Where(x=>x.Type=="UpdateAgent").Select(x=>x.DeviceId).ToHashSet();var activeRelayIds=activeUpdates.Where(x=>x.Type=="UpdateRelay"&&x.RelayId.HasValue).Select(x=>x.RelayId!.Value).ToHashSet();
    var agentRows=devices.Select(x=>{var platform=NormalizePlatform(x.AgentPlatform)??"win-x64";agentLatest.TryGetValue(platform,out var pkg);return new{x.Id,x.Name,x.SiteId,currentVersion=x.AgentVersion,platform,latestVersion=pkg?.Version,packageId=pkg?.Id,outdated=pkg is not null&&IsVersionOlder(x.AgentVersion,pkg.Version),updating=activeAgentIds.Contains(x.Id),x.LastSeenAt};}).ToList();
    var relayRows=relays.Select(x=>{var platform=NormalizePlatform(x.Platform)??"unknown";relayLatest.TryGetValue(platform,out var pkg);return new{x.Id,x.Name,x.SiteId,currentVersion=x.Version,platform,latestVersion=pkg?.Version,packageId=pkg?.Id,outdated=pkg is not null&&IsVersionOlder(x.Version,pkg.Version),updating=activeRelayIds.Contains(x.Id),x.LastSeenAt,x.Enabled};}).ToList();
    return Results.Ok(new{packages=latest,agents=agentRows,relays=relayRows,outdatedAgents=agentRows.Count(x=>x.outdated&&!x.updating),outdatedRelays=relayRows.Count(x=>x.outdated&&!x.updating&&x.Enabled),updatingAgents=agentRows.Count(x=>x.updating),updatingRelays=relayRows.Count(x=>x.updating)});
}).RequireAuthorization("Administrator");
api.MapPost("/updates/packages",async(HttpRequest request,ClaimsPrincipal user,HttpContext http,IConfiguration configuration,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    if(!request.HasFormContentType)return Results.BadRequest(new{error="multipart/form-data required"});var form=await request.ReadFormAsync(ct);var file=form.Files.GetFile("file");if(file is null||file.Length==0)return Results.BadRequest(new{error="file required"});
    if(file.Length>MaxUpdatePackageBytes)return Results.BadRequest(new{error="update package too large (maximum 512 MiB)"});if(!Enum.TryParse<UpdateTarget>(form["target"].ToString(),true,out var target))return Results.BadRequest(new{error="target must be Agent or Relay"});
    var platform=NormalizePlatform(form["platform"].ToString());if(platform is null)return Results.BadRequest(new{error="platform must be win-x64 or linux-x64"});if(target==UpdateTarget.Agent&&platform!="win-x64")return Results.BadRequest(new{error="Agent updates currently support win-x64 only"});
    var version=form["version"].ToString().Trim();if(!IsSafeVersion(version))return Results.BadRequest(new{error="version must be a numeric dotted version, e.g. 0.5.9"});var safe=Path.GetFileName(file.FileName);if(string.IsNullOrWhiteSpace(safe)||safe.Length>260||!safe.EndsWith(".zip",StringComparison.OrdinalIgnoreCase))return Results.BadRequest(new{error="A .zip update artifact is required"});
    if(await db.NodeUpdatePackages.AnyAsync(x=>x.Target==target&&x.Platform==platform&&x.Version==version,ct))return Results.Conflict(new{error="An update artifact for this target/platform/version already exists"});
    var storage=PackageStorageHealth.Check(configuration);if(!storage.Writable)return Results.Problem(statusCode:507,title:"Package storage is not writable");if(storage.FreeBytes<file.Length+storage.MinFreeBytes)return Results.Problem(statusCode:507,title:"Insufficient package storage");
    var root=Path.Combine(PackageStorageHealth.ResolveRoot(configuration),"updates");Directory.CreateDirectory(root);var id=Guid.NewGuid();var path=Path.Combine(root,id+"-"+safe);
    try
    {
        await using(var fs=File.Create(path))await file.CopyToAsync(fs,ct);var expectedExe=target==UpdateTarget.Agent?"CompanyMonitor.InfraControl.Agent.exe":"CompanyMonitor.InfraControl.Relay";var archiveError=ValidateUpdateArchive(path,expectedExe,platform);if(archiveError is not null){try{File.Delete(path);}catch{}return Results.BadRequest(new{error=archiveError});}
        await using var read=File.OpenRead(path);var hash=Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(read,ct));var pkg=new NodeUpdatePackage{Id=id,Target=target,Platform=platform,Version=version,FileName=safe,Sha256=hash,SizeBytes=file.Length,StoragePath=path,CreatedBy=user.Identity?.Name??"unknown"};db.NodeUpdatePackages.Add(pkg);await db.SaveChangesAsync(ct);await audit.Write(pkg.CreatedBy,"update.package-upload","NodeUpdatePackage",pkg.Id.ToString(),new{pkg.Target,pkg.Platform,pkg.Version,pkg.FileName,pkg.SizeBytes,pkg.Sha256},http,ct);return Results.Created($"/api/updates/packages/{pkg.Id}",pkg);
    }
    catch(DbUpdateException ex) when(ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
    {
        try{if(File.Exists(path))File.Delete(path);}catch{}
        return Results.Conflict(new{error="An update artifact for this target/platform/version already exists"});
    }
    catch{try{if(File.Exists(path))File.Delete(path);}catch{}throw;}
}).DisableAntiforgery().RequireAuthorization("Administrator");
api.MapPost("/updates/deploy",async(UpdateDeployRequest req,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var pkg=await db.NodeUpdatePackages.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==req.PackageId,ct);if(pkg is null)return Results.NotFound(new{error="update package not found"});var actor=user.Identity?.Name??"unknown";var queued=new List<Guid>();var skipped=new List<object>();
    await using var tx=await db.Database.BeginTransactionAsync(ct);
    await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(4848135808)",ct);
    if(pkg.Target==UpdateTarget.Agent)
    {
        var ids=(req.DeviceIds??[]).Distinct().ToList();if(ids.Count==0)return Results.BadRequest(new{error="deviceIds required for Agent update"});if(ids.Count>500)return Results.BadRequest(new{error="Update deployment limit is 500 Agents"});var rows=await db.Devices.Where(x=>ids.Contains(x.Id)).ToListAsync(ct);var active=await db.RemoteCommands.AsNoTracking().Where(x=>x.CompletedAt==null&&x.Type=="UpdateAgent"&&ids.Contains(x.DeviceId)).Select(x=>x.DeviceId).ToListAsync(ct);var activeIds=active.ToHashSet();
        foreach(var d in rows){var platform=NormalizePlatform(d.AgentPlatform)??"win-x64";if(activeIds.Contains(d.Id)){skipped.Add(new{d.Id,d.Name,reason="Update already pending"});continue;}if(d.ArchivedAt is not null||!d.Managed||d.AgentId is null||!platform.Equals(pkg.Platform,StringComparison.OrdinalIgnoreCase)){skipped.Add(new{d.Id,d.Name,reason=d.ArchivedAt is not null?"Device archived":d.AgentId is null?"Agent unavailable":"Platform mismatch"});continue;}if(!IsVersionOlder(d.AgentVersion,pkg.Version)){skipped.Add(new{d.Id,d.Name,reason="Already at same/newer version"});continue;}var cmd=new RemoteCommand{DeviceId=d.Id,RelayId=d.RelayId,Target=CommandTarget.Agent,Type="UpdateAgent",RequestedBy=actor,ArgumentsJson=JsonSerializer.Serialize(new{packageId=pkg.Id,pkg.Version,pkg.Platform,pkg.FileName,pkg.Sha256})};db.RemoteCommands.Add(cmd);queued.Add(cmd.Id);}foreach(var id in ids.Except(rows.Select(x=>x.Id)))skipped.Add(new{Id=id,Name="",reason="Device not found"});
    }
    else
    {
        var ids=(req.RelayIds??[]).Distinct().ToList();if(ids.Count==0)return Results.BadRequest(new{error="relayIds required for Relay update"});if(ids.Count>100)return Results.BadRequest(new{error="Update deployment limit is 100 Relays"});var rows=await db.Relays.Where(x=>ids.Contains(x.Id)).ToListAsync(ct);var active=await db.RemoteCommands.AsNoTracking().Where(x=>x.CompletedAt==null&&x.Type=="UpdateRelay"&&x.RelayId.HasValue&&ids.Contains(x.RelayId.Value)).Select(x=>x.RelayId!.Value).ToListAsync(ct);var activeIds=active.ToHashSet();
        foreach(var r in rows){var platform=NormalizePlatform(r.Platform);if(activeIds.Contains(r.Id)){skipped.Add(new{r.Id,r.Name,reason="Update already pending"});continue;}if(!r.Enabled||platform is null||!platform.Equals(pkg.Platform,StringComparison.OrdinalIgnoreCase)){skipped.Add(new{r.Id,r.Name,reason=!r.Enabled?"Relay disabled":"Platform mismatch/unknown"});continue;}if(!IsVersionOlder(r.Version,pkg.Version)){skipped.Add(new{r.Id,r.Name,reason="Already at same/newer version"});continue;}var cmd=new RemoteCommand{DeviceId=Guid.Empty,RelayId=r.Id,Target=CommandTarget.Relay,Type="UpdateRelay",RequestedBy=actor,ArgumentsJson=JsonSerializer.Serialize(new{packageId=pkg.Id,pkg.Version,pkg.Platform,pkg.FileName,pkg.Sha256})};db.RemoteCommands.Add(cmd);queued.Add(cmd.Id);}foreach(var id in ids.Except(rows.Select(x=>x.Id)))skipped.Add(new{Id=id,Name="",reason="Relay not found"});
    }
    await db.SaveChangesAsync(ct);await audit.Write(actor,"update.deploy","NodeUpdatePackage",pkg.Id.ToString(),new{pkg.Target,pkg.Platform,pkg.Version,queued=queued.Count,skipped=skipped.Count},http,ct);await tx.CommitAsync(ct);return Results.Accepted(value:new{queued,skipped});
}).RequireAuthorization("Administrator");
api.MapDelete("/updates/packages/{id:guid}",async(Guid id,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var pkg=await db.NodeUpdatePackages.FindAsync([id],ct);if(pkg is null)return Results.NotFound();var needle=id.ToString();var active=await db.RemoteCommands.AsNoTracking().Where(x=>x.CompletedAt==null&&(x.Type=="UpdateAgent"||x.Type=="UpdateRelay")&&x.ArgumentsJson.Contains(needle)).AnyAsync(ct);if(active)return Results.Conflict(new{error="Update artifact has active deployment commands"});db.NodeUpdatePackages.Remove(pkg);await db.SaveChangesAsync(ct);try{if(File.Exists(pkg.StoragePath))File.Delete(pkg.StoragePath);}catch{}await audit.Write(user.Identity?.Name??"unknown","update.package-delete","NodeUpdatePackage",id.ToString(),new{pkg.Target,pkg.Platform,pkg.Version,pkg.FileName},http,ct);return Results.NoContent();
}).RequireAuthorization("Administrator");
api.MapGet("/software/packages",async(AppDbContext db)=>await db.SoftwarePackages.AsNoTracking().OrderBy(x=>x.Name).ThenByDescending(x=>x.CreatedAt).ToListAsync());
api.MapPost("/software/packages",async(HttpRequest request,ClaimsPrincipal user,HttpContext http,IConfiguration configuration,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    if(!request.HasFormContentType)return Results.BadRequest(new{error="multipart/form-data required"});var form=await request.ReadFormAsync(ct);var file=form.Files.GetFile("file");if(file is null||file.Length==0)return Results.BadRequest(new{error="file required"});
    if(file.Length>MaxPackageBytes)return Results.BadRequest(new{error="package too large"});var name=form["name"].ToString().Trim();var version=form["version"].ToString().Trim();var type=form["packageType"].ToString().Trim().ToUpperInvariant();if(type is not ("MSI" or "EXE"))return Results.BadRequest(new{error="packageType must be MSI or EXE"});
    var safe=Path.GetFileName(file.FileName);if(string.IsNullOrWhiteSpace(safe)||safe.Length>260)return Results.BadRequest(new{error="Invalid file name"});if(name.Length>200||version.Length>100)return Results.BadRequest(new{error="Package name or version is too long"});var ext=Path.GetExtension(safe).TrimStart('.').ToUpperInvariant();if(ext!=type)return Results.BadRequest(new{error=$"Расширение файла .{ext.ToLowerInvariant()} не соответствует packageType={type}"});
    var storage=PackageStorageHealth.Check(configuration);if(!storage.Writable)return Results.Problem(statusCode:507,title:"Package storage is not writable");if(storage.FreeBytes<file.Length+storage.MinFreeBytes)return Results.Problem(statusCode:507,title:"Insufficient package storage",detail:$"Need at least {file.Length+storage.MinFreeBytes} bytes free including reserve; available {storage.FreeBytes} bytes.");
    var root=PackageStorageHealth.ResolveRoot(configuration);Directory.CreateDirectory(root);var id=Guid.NewGuid();var path=Path.Combine(root,id+"-"+safe);
    try
    {
        await using(var fs=File.Create(path))await file.CopyToAsync(fs,ct);
        if(!await PackageFileValidator.ValidateAsync(path,type,ct)){try{File.Delete(path);}catch{}return Results.BadRequest(new{error=$"Файл не похож на корректный {type} пакет"});}
        await using var read=File.OpenRead(path);var hash=Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(read,ct));
        var pkg=new SoftwarePackage{Id=id,Name=string.IsNullOrWhiteSpace(name)?Path.GetFileNameWithoutExtension(safe):name,Version=version,PackageType=type,FileName=safe,Sha256=hash,SizeBytes=file.Length,StoragePath=path};db.SoftwarePackages.Add(pkg);await db.SaveChangesAsync(ct);await audit.Write(user.Identity?.Name??"unknown","software.package-upload","SoftwarePackage",pkg.Id.ToString(),new{pkg.Name,pkg.Version,pkg.PackageType,pkg.FileName,pkg.SizeBytes,pkg.Sha256},http,ct);return Results.Created($"/api/software/packages/{pkg.Id}",pkg);
    }
    catch
    {
        try{if(File.Exists(path))File.Delete(path);}catch{}
        throw;
    }
}).DisableAntiforgery().RequireAuthorization("Administrator");
api.MapPost("/software/deploy",async(SoftwareDeployRequest req,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var requested=(req.DeviceIds??[]).Distinct().ToList();if(requested.Count==0)return Results.BadRequest(new{error="deviceIds required"});if(requested.Count>500)return Results.BadRequest(new{error="Deployment limit is 500 devices"});if((req.SilentArgs?.Length??0)>1000)return Results.BadRequest(new{error="silentArgs must be <= 1000 characters"});
    var pkg=await db.SoftwarePackages.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==req.PackageId,ct);if(pkg is null)return Results.NotFound(new{error="package not found"});
    var devices=await db.Devices.Where(x=>requested.Contains(x.Id)).ToListAsync(ct);var targets=devices.Where(x=>x.ArchivedAt==null&&x.Managed&&x.AgentId!=null).ToList();var skipped=devices.Where(x=>x.ArchivedAt!=null||!x.Managed||x.AgentId==null).Select(x=>(object)new{x.Id,x.Name,reason=x.ArchivedAt is not null?"Device archived":"Agent unavailable"}).ToList();foreach(var id in requested.Except(devices.Select(x=>x.Id)))skipped.Add(new{Id=id,Name="",reason="Device not found"});
    var ids=new List<Guid>();foreach(var d in targets){var cmd=new RemoteCommand{DeviceId=d.Id,RelayId=d.RelayId,Target=CommandTarget.Agent,Type="InstallPackage",RequestedBy=user.Identity?.Name??"unknown",ArgumentsJson=JsonSerializer.Serialize(new{packageId=pkg.Id,pkg.PackageType,pkg.FileName,pkg.Sha256,silentArgs=req.SilentArgs??""})};db.RemoteCommands.Add(cmd);ids.Add(cmd.Id);}await db.SaveChangesAsync(ct);await audit.Write(user.Identity?.Name??"unknown","software.deploy","SoftwarePackage",pkg.Id.ToString(),new{pkg.Name,pkg.Version,requested=requested.Count,targets=targets.Select(x=>x.Id).ToArray(),commands=ids,skipped=skipped.Count},http,ct);return Results.Accepted(value:new{requested=requested.Count,targets=targets.Count,commands=ids,skipped});
}).RequireAuthorization("Administrator");
api.MapDelete("/software/packages/{id:guid}",async(Guid id,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var pkg=await db.SoftwarePackages.FirstOrDefaultAsync(x=>x.Id==id,ct);if(pkg is null)return Results.NotFound();
    var packageNeedle=id.ToString();var active=await db.RemoteCommands.AsNoTracking().Where(x=>x.Type=="InstallPackage"&&x.CompletedAt==null&&x.ArgumentsJson.Contains(packageNeedle)).Select(x=>x.ArgumentsJson).ToListAsync(ct);
    foreach(var json in active){try{using var doc=JsonDocument.Parse(json);if(doc.RootElement.TryGetProperty("packageId",out var p)&&Guid.TryParse(p.GetString(),out var packageId)&&packageId==id)return Results.Conflict(new{error="Package still has active deployment commands"});}catch(JsonException){}}
    db.SoftwarePackages.Remove(pkg);await db.SaveChangesAsync(ct);try{if(File.Exists(pkg.StoragePath))File.Delete(pkg.StoragePath);}catch(Exception ex){app.Logger.LogWarning(ex,"Package file {Path} could not be removed after DB deletion",pkg.StoragePath);}
    await audit.Write(user.Identity?.Name??"unknown","software.package-delete","SoftwarePackage",id.ToString(),new{pkg.Name,pkg.Version,pkg.FileName,pkg.Sha256},http,ct);return Results.NoContent();
}).RequireAuthorization("Administrator");
api.MapGet("/assets",async(bool? archived,AppDbContext db)=>
{
    var showArchived=archived==true;
    return Results.Ok(await db.Assets.AsNoTracking().Where(x=>showArchived?x.ArchivedAt!=null:x.ArchivedAt==null).OrderBy(x=>x.InventoryNumber).ToListAsync());
});
api.MapPost("/assets",async(AssetRecord r,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    r.ArchivedAt=null;r.ArchivedBy=null;var error=await ValidateAsset(r,null,db,ct);if(error is not null)return Results.BadRequest(new{error});r.Id=Guid.NewGuid();NormalizeAsset(r);db.Assets.Add(r);await db.SaveChangesAsync(ct);await audit.Write(user.Identity?.Name??"unknown","asset.create","AssetRecord",r.Id.ToString(),new{r.InventoryNumber,r.DeviceId,r.Department,r.ResponsiblePerson,r.LifecycleStatus},http,ct);return Results.Created($"/api/assets/{r.Id}",r);
}).RequireAuthorization("Operator");
api.MapPut("/assets/{id:guid}",async(Guid id,AssetRecord req,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var x=await db.Assets.FindAsync([id],ct);if(x is null)return Results.NotFound();if(x.ArchivedAt is not null)return Results.Conflict(new{error="Archived assets must be restored before editing"});req.ArchivedAt=null;req.ArchivedBy=null;var error=await ValidateAsset(req,id,db,ct);if(error is not null)return Results.BadRequest(new{error});x.DeviceId=req.DeviceId;x.InventoryNumber=req.InventoryNumber;x.ResponsiblePerson=req.ResponsiblePerson;x.Department=req.Department;x.Room=req.Room;x.LifecycleStatus=req.LifecycleStatus;x.PurchaseDate=req.PurchaseDate;x.WarrantyUntil=req.WarrantyUntil;x.MetadataJson=req.MetadataJson;NormalizeAsset(x);await db.SaveChangesAsync(ct);await audit.Write(user.Identity?.Name??"unknown","asset.update","AssetRecord",id.ToString(),new{x.InventoryNumber,x.DeviceId,x.Department,x.ResponsiblePerson,x.LifecycleStatus},http,ct);return Results.Ok(x);
}).RequireAuthorization("Operator");
api.MapPost("/assets/{id:guid}/archive",async(Guid id,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var x=await db.Assets.FindAsync([id],ct);if(x is null)return Results.NotFound();if(x.ArchivedAt is not null)return Results.NoContent();var actor=user.Identity?.Name??"unknown";x.ArchivedAt=DateTimeOffset.UtcNow;x.ArchivedBy=actor;if(!string.Equals(x.LifecycleStatus,"Disposed",StringComparison.OrdinalIgnoreCase))x.LifecycleStatus="Retired";await db.SaveChangesAsync(ct);await audit.Write(actor,"asset.archive","AssetRecord",id.ToString(),new{x.InventoryNumber,x.DeviceId,x.LifecycleStatus},http,ct);return Results.NoContent();
}).RequireAuthorization("Administrator");
api.MapPost("/assets/{id:guid}/restore",async(Guid id,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var x=await db.Assets.FindAsync([id],ct);if(x is null)return Results.NotFound();if(x.ArchivedAt is null)return Results.NoContent();var actor=user.Identity?.Name??"unknown";x.ArchivedAt=null;x.ArchivedBy=null;await db.SaveChangesAsync(ct);await audit.Write(actor,"asset.restore","AssetRecord",id.ToString(),new{x.InventoryNumber,x.DeviceId,x.LifecycleStatus},http,ct);return Results.NoContent();
}).RequireAuthorization("Administrator");
api.MapDelete("/assets/{id:guid}",async(Guid id,ClaimsPrincipal user,HttpContext http,AppDbContext db,AuditService audit,CancellationToken ct)=>
{
    var x=await db.Assets.FindAsync([id],ct);if(x is null)return Results.NotFound();if(x.ArchivedAt is null)return Results.Conflict(new{error="Archive the asset before permanent deletion"});db.Assets.Remove(x);await db.SaveChangesAsync(ct);await audit.Write(user.Identity?.Name??"unknown","asset.delete-permanent","AssetRecord",id.ToString(),new{x.InventoryNumber,x.DeviceId},http,ct);return Results.NoContent();
}).RequireAuthorization("Administrator");
api.MapGet("/network/topology",async(AppDbContext db)=>{var cutoff=DateTimeOffset.UtcNow.AddMinutes(-5);return Results.Ok(new{devices=await db.Devices.AsNoTracking().Where(x=>x.ArchivedAt==null&&(x.Kind==DeviceKind.Switch||x.Kind==DeviceKind.Router||x.Kind==DeviceKind.AccessPoint||x.Kind==DeviceKind.WindowsPc||x.Kind==DeviceKind.WindowsServer||x.Kind==DeviceKind.LinuxServer||x.Kind==DeviceKind.Printer||x.Kind==DeviceKind.Nas||x.Kind==DeviceKind.Hypervisor||x.Kind==DeviceKind.Ups)).ToListAsync(),links=await db.NetworkLinks.AsNoTracking().Where(x=>x.LastSeenAt>=cutoff).ToListAsync()});});
api.MapGet("/printers",async(AppDbContext db)=>Results.Ok(await(from d in db.Devices.AsNoTracking() where d.Kind==DeviceKind.Printer&&d.ArchivedAt==null join p in db.PrinterStatuses.AsNoTracking() on d.Id equals p.DeviceId into pp from p in pp.DefaultIfEmpty() select new{device=d,status=p}).ToListAsync()));
api.MapGet("/audit",async(AppDbContext db)=>await db.AuditEntries.AsNoTracking().OrderByDescending(x=>x.At).Take(1000).ToListAsync());
api.MapGet("/reports/devices.csv",async(bool? archived,AppDbContext db)=>
{
    var showArchived=archived==true;var rows=await db.Devices.AsNoTracking().Where(x=>showArchived?x.ArchivedAt!=null:x.ArchivedAt==null).OrderBy(x=>x.Name).ToListAsync();var sb=new StringBuilder("Name;Kind;State;IP;MAC;Vendor;Model;Serial;LastSeen;ArchivedAt;ArchivedBy\n");
    static string Q(string? v)=>'"'+(v??"").Replace("\"","\"\"")+'"';
    foreach(var d in rows)sb.AppendLine(string.Join(';',Q(d.Name),Q(d.Kind.ToString()),Q(d.State.ToString()),Q(d.IpAddress),Q(d.MacAddress),Q(d.Vendor),Q(d.Model),Q(d.SerialNumber),Q(d.LastSeenAt.ToString("O")),Q(d.ArchivedAt?.ToString("O")),Q(d.ArchivedBy)));
    return Results.File(Encoding.UTF8.GetBytes(sb.ToString()),"text/csv; charset=utf-8",showArchived?"devices-archive.csv":"devices.csv");
});
api.MapGet("/reports/assets.csv",async(bool? archived,AppDbContext db)=>
{
    var showArchived=archived==true;var assets=await db.Assets.AsNoTracking().Where(x=>showArchived?x.ArchivedAt!=null:x.ArchivedAt==null).OrderBy(x=>x.InventoryNumber).ToListAsync();var deviceIds=assets.Where(x=>x.DeviceId.HasValue).Select(x=>x.DeviceId!.Value).Distinct().ToList();var devices=await db.Devices.AsNoTracking().Where(x=>deviceIds.Contains(x.Id)).ToDictionaryAsync(x=>x.Id);var sb=new StringBuilder("InventoryNumber;Device;IP;Department;Responsible;Room;Lifecycle;PurchaseDate;WarrantyUntil;ArchivedAt;ArchivedBy\n");
    static string QA(string? v)=>'"'+(v??"").Replace("\"","\"\"")+'"';
    foreach(var a in assets){devices.TryGetValue(a.DeviceId??Guid.Empty,out var d);sb.AppendLine(string.Join(';',QA(a.InventoryNumber),QA(d?.Name),QA(d?.IpAddress),QA(a.Department),QA(a.ResponsiblePerson),QA(a.Room),QA(a.LifecycleStatus),QA(a.PurchaseDate?.ToString("yyyy-MM-dd")),QA(a.WarrantyUntil?.ToString("yyyy-MM-dd")),QA(a.ArchivedAt?.ToString("O")),QA(a.ArchivedBy)));}
    return Results.File(Encoding.UTF8.GetBytes(sb.ToString()),"text/csv; charset=utf-8",showArchived?"assets-archive.csv":"assets.csv");
});

// Public enrollment, authenticated afterwards by per-node secret.
app.MapPost("/api/agent/enroll",async(AgentEnrollRequest req,AppDbContext db,CancellationToken ct)=>
{
    if(!Security.FixedEquals(req.EnrollmentToken,Security.Hash(agentEnrollment)))return Results.Unauthorized();
    var machineName=req.MachineName?.Trim();
    if(string.IsNullOrWhiteSpace(machineName)||machineName.Length>255)return Results.BadRequest(new{error="machineName is required and must be <= 255 characters"});
    var displayName=string.IsNullOrWhiteSpace(req.DisplayName)?machineName:req.DisplayName.Trim();
    if(displayName.Length>200)return Results.BadRequest(new{error="displayName must be <= 200 characters"});
    var version=req.Version?.Trim()??"";if(version.Length>64)return Results.BadRequest(new{error="version must be <= 64 characters"});
    var siteCode=string.IsNullOrWhiteSpace(req.SiteCode)?"main":req.SiteCode.Trim().ToLowerInvariant();
    if(!System.Text.RegularExpressions.Regex.IsMatch(siteCode,"^[a-z0-9][a-z0-9_-]{1,63}$"))return Results.BadRequest(new{error="Invalid siteCode"});
    var site=await db.Sites.FirstOrDefaultAsync(x=>x.Code==siteCode,ct);if(site is null)return Results.BadRequest(new{error=$"Unknown siteCode: {siteCode}"});
    var mac=NormalizeMacAddress(req.MacAddress);if(!string.IsNullOrWhiteSpace(req.MacAddress)&&mac is null)return Results.BadRequest(new{error="Invalid MAC address"});
    var ip=req.IpAddress?.Trim();if(!string.IsNullOrWhiteSpace(ip)&&(!System.Net.IPAddress.TryParse(ip,out var parsedIp)||parsedIp.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork))return Results.BadRequest(new{error="Invalid IPv4 address"});
    var existingAgentId=req.ExistingAgentId?.Trim();if(existingAgentId?.Length>128)return Results.BadRequest(new{error="existingAgentId is too long"});

    Device? d=null;
    if(!string.IsNullOrWhiteSpace(existingAgentId))
    {
        d=await db.Devices.FirstOrDefaultAsync(x=>x.AgentId==existingAgentId,ct);
        if(d is not null)
        {
            if(d.ArchivedAt is not null)return Results.Conflict(new{error="This Agent identity is archived. Restore the device in InfraControl before re-enrollment."});
            if(!Security.FixedEquals(req.ExistingAgentSecret,d.AgentSecretHash))return Results.Conflict(new{error="Existing Agent secret proof was rejected"});
            // A valid current per-node secret proves ownership; MAC still protects against accidentally
            // moving an identity onto a different machine. Hostname fallback is only for legacy no-MAC records.
            var fingerprintMatches=!string.IsNullOrWhiteSpace(d.MacAddress)
                ? !string.IsNullOrWhiteSpace(mac)&&string.Equals(d.MacAddress,mac,StringComparison.OrdinalIgnoreCase)
                : string.Equals(d.Hostname,machineName,StringComparison.OrdinalIgnoreCase);
            if(!fingerprintMatches)return Results.Conflict(new{error="Existing Agent identity does not match this machine"});
        }
    }
    if(d is null&&mac is not null)
    {
        d=await db.Devices.FirstOrDefaultAsync(x=>x.SiteId==site.Id&&x.MacAddress==mac,ct);
        if(d is not null&&d.ArchivedAt is not null)return Results.Conflict(new{error="A matching device is archived. Restore it instead of creating a duplicate."});
        if(d is not null&&d.AgentId is not null)
            return Results.Conflict(new{error="A managed Agent is already registered for this MAC address. Re-enrollment requires the persisted ExistingAgentId identity."});
    }
    if(d is null)d=await db.Devices.FirstOrDefaultAsync(x=>x.SiteId==site.Id&&x.Hostname==machineName&&x.AgentId==null,ct);
    if(d is null&&!string.IsNullOrWhiteSpace(ip))d=await db.Devices.FirstOrDefaultAsync(x=>x.SiteId==site.Id&&x.IpAddress==ip&&x.AgentId==null&&(x.MacAddress==null||mac==null||x.MacAddress==mac),ct);
    if(d is not null&&d.ArchivedAt is not null)return Results.Conflict(new{error="A matching device is archived. Restore it instead of modifying the archived identity."});
    d??=new Device{SiteId=site.Id,Managed=true,Name=displayName,Hostname=machineName};
    if(d.SiteId!=site.Id){d.SiteId=site.Id;d.RelayId=null;d.BroadcastAddress=null;d.WakeOnLanEnabled=false;}
    var agentId=d.AgentId??Guid.NewGuid().ToString("N");var secret=Security.NewSecret();
    d.Kind=d.OsName?.Contains("Server",StringComparison.OrdinalIgnoreCase)==true?DeviceKind.WindowsServer:DeviceKind.WindowsPc;
    d.AgentId=agentId;d.AgentSecretHash=Security.Hash(secret);d.AgentVersion=version;d.AgentPlatform=d.AgentPlatform??"win-x64";d.MacAddress=mac??d.MacAddress;d.IpAddress=ip??d.IpAddress;d.Hostname=machineName;d.Name=displayName;MarkReachable(d,DateTimeOffset.UtcNow);d.Managed=true;
    if(db.Entry(d).State==EntityState.Detached)db.Devices.Add(d);await db.SaveChangesAsync(ct);return Results.Ok(new AgentEnrollResponse(d.Id,agentId,secret));
}).RequireRateLimiting("enrollment");
app.MapPost("/api/relay/enroll",async(RelayEnrollRequest req,AppDbContext db,CancellationToken ct)=>
{
    if(!Security.FixedEquals(req.EnrollmentToken,Security.Hash(relayEnrollment)))return Results.Unauthorized();
    var name=req.Name?.Trim();var siteCode=req.SiteCode?.Trim().ToLowerInvariant();var version=req.Version?.Trim()??"";
    if(string.IsNullOrWhiteSpace(name)||name.Length>200)return Results.BadRequest(new{error="Relay name is required and must be <= 200 characters"});
    if(string.IsNullOrWhiteSpace(siteCode)||!System.Text.RegularExpressions.Regex.IsMatch(siteCode,"^[a-z0-9][a-z0-9_-]{1,63}$"))return Results.BadRequest(new{error="Invalid siteCode"});
    if(version.Length>64)return Results.BadRequest(new{error="version must be <= 64 characters"});
    var capabilities=(req.Capabilities??[]).Where(x=>!string.IsNullOrWhiteSpace(x)).Select(x=>x.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Take(64).ToArray();
    if(capabilities.Any(x=>x.Length>64))return Results.BadRequest(new{error="Relay capability names must be <= 64 characters"});
    var site=await db.Sites.FirstOrDefaultAsync(x=>x.Code==siteCode,ct);if(site is null)return Results.BadRequest(new{error="Unknown siteCode"});
    RelayNode? r=null;
    if(req.ExistingRelayId is Guid existingRelayId)
    {
        r=await db.Relays.FirstOrDefaultAsync(x=>x.Id==existingRelayId,ct);
        if(r is not null&&!r.Enabled)return Results.Forbid();
        if(r is not null&&!Security.FixedEquals(req.ExistingRelaySecret,r.SecretHash))return Results.Conflict(new{error="Existing Relay secret proof was rejected"});
        // Name/Site changes are allowed only after proof of the current per-node secret.
        if(r is not null){r.SiteId=site.Id;r.Name=name;}
    }
    if(r is null)
    {
        var collision=await db.Relays.AsNoTracking().AnyAsync(x=>x.SiteId==site.Id&&x.Name==name,ct);
        if(collision)return Results.Conflict(new{error="Relay name is already registered. Re-enrollment requires the persisted RelayId identity."});
        r=new RelayNode{SiteId=site.Id,Name=name};db.Relays.Add(r);
    }
    var secret=Security.NewSecret();r.SecretHash=Security.Hash(secret);r.Version=version;var platformCapability=capabilities.FirstOrDefault(x=>x.StartsWith("platform:",StringComparison.OrdinalIgnoreCase));r.Platform=NormalizePlatform(platformCapability?.Split(':',2).ElementAtOrDefault(1))??r.Platform;r.CapabilitiesJson=JsonSerializer.Serialize(capabilities);r.LastSeenAt=DateTimeOffset.UtcNow;
    await db.SaveChangesAsync(ct);return Results.Ok(new RelayEnrollResponse(r.Id,secret));
}).RequireRateLimiting("enrollment");

app.MapPost("/api/agent/{agentId}/heartbeat",async(string agentId,HeartbeatDto hb,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    var d=await AuthenticateAgent(agentId,request,db,ct);if(d is null)return Results.Unauthorized();
    if(d.ArchivedAt is not null)return Results.StatusCode(StatusCodes.Status410Gone);
    if(hb.Metrics is {Count:>256})return Results.BadRequest(new{error="Too many metrics in heartbeat"});
    var mac=NormalizeMacAddress(hb.MacAddress);if(!string.IsNullOrWhiteSpace(hb.MacAddress)&&mac is null)return Results.BadRequest(new{error="Invalid MAC address"});
    var ip=hb.IpAddress?.Trim();if(!string.IsNullOrWhiteSpace(ip)&&(!System.Net.IPAddress.TryParse(ip,out var parsedIp)||parsedIp.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork))return Results.BadRequest(new{error="Invalid IPv4 address"});
    d.IpAddress=ip??d.IpAddress;d.MacAddress=mac??d.MacAddress;d.Hostname=TrimTo(hb.Hostname,255)??d.Hostname;d.OsName=TrimTo(hb.OsName,200)??d.OsName;d.OsVersion=TrimTo(hb.OsVersion,100)??d.OsVersion;d.AgentVersion=TrimTo(hb.AgentVersion,64)??d.AgentVersion;d.AgentPlatform=NormalizePlatform(hb.AgentPlatform)??d.AgentPlatform??"win-x64";d.Kind=hb.IsServer?DeviceKind.WindowsServer:DeviceKind.WindowsPc;MarkReachable(d,DateTimeOffset.UtcNow);
    if(hb.Metrics is not null)
    {
        foreach(var m in hb.Metrics.Where(x=>IsValidMetric(x.Key,x.Value)))db.MetricSamples.Add(new MetricSample{DeviceId=d.Id,Key=m.Key.Trim(),Value=m.Value,CapturedAt=DateTimeOffset.UtcNow});
        d.LastMetricAt=DateTimeOffset.UtcNow;
    }
    await db.SaveChangesAsync(ct);return Results.NoContent();
});
app.MapPost("/api/agent/{agentId}/snapshot",async(string agentId,SnapshotDto snap,HttpRequest request,AppDbContext db,SnapshotDiffService diff,CancellationToken ct)=>
{
    var d=await AuthenticateAgent(agentId,request,db,ct);if(d is null)return Results.Unauthorized();
    if(d.ArchivedAt is not null)return Results.StatusCode(StatusCodes.Status410Gone);
    if(snap.Payload.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)return Results.BadRequest(new{error="snapshot payload is required"});
    var now=DateTimeOffset.UtcNow;var captured=NormalizeClientTime(snap.CapturedAt,now);
    await diff.CompareAndStore(d.Id,snap.Payload,captured,ct);d.LastInventoryAt=captured;d.LastSeenAt=now;await db.SaveChangesAsync(ct);return Results.NoContent();
});
app.MapGet("/api/agent/{agentId}/packages/{packageId:guid}",async(string agentId,Guid packageId,Guid commandId,string dispatchToken,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    var d=await AuthenticateAgent(agentId,request,db,ct);if(d is null)return Results.Unauthorized();
    if(d.ArchivedAt is not null)return Results.StatusCode(StatusCodes.Status410Gone);
    var command=await db.RemoteCommands.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==commandId&&x.DeviceId==d.Id&&x.Type=="InstallPackage"&&(x.State==CommandState.Dispatched||x.State==CommandState.Running),ct);
    if(command is null||!CommandLeaseService.MatchesDispatch(command,dispatchToken))return Results.Forbid();
    bool assigned;try{using var doc=JsonDocument.Parse(command.ArgumentsJson);assigned=doc.RootElement.TryGetProperty("packageId",out var p)&&Guid.TryParse(p.GetString(),out var id)&&id==packageId;}catch{assigned=false;}
    if(!assigned)return Results.Forbid();
    var pkg=await db.SoftwarePackages.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==packageId,ct);if(pkg is null||!File.Exists(pkg.StoragePath))return Results.NotFound();return Results.File(pkg.StoragePath,"application/octet-stream",pkg.FileName,enableRangeProcessing:true);
});
app.MapGet("/api/agent/{agentId}/updates/{packageId:guid}",async(string agentId,Guid packageId,Guid commandId,string dispatchToken,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    var d=await AuthenticateAgent(agentId,request,db,ct);if(d is null)return Results.Unauthorized();if(d.ArchivedAt is not null)return Results.StatusCode(StatusCodes.Status410Gone);var command=await db.RemoteCommands.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==commandId&&x.DeviceId==d.Id&&x.Type=="UpdateAgent"&&(x.State==CommandState.Dispatched||x.State==CommandState.Running),ct);if(command is null||!CommandLeaseService.MatchesDispatch(command,dispatchToken)||!CommandReferencesPackage(command,packageId))return Results.Forbid();var pkg=await db.NodeUpdatePackages.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==packageId&&x.Target==UpdateTarget.Agent,ct);if(pkg is null||!File.Exists(pkg.StoragePath))return Results.NotFound();return Results.File(pkg.StoragePath,"application/zip",pkg.FileName,enableRangeProcessing:true);
});
app.MapGet("/api/agent/{agentId}/commands",async(string agentId,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    var d=await AuthenticateAgent(agentId,request,db,ct);if(d is null)return Results.Unauthorized();
    if(d.ArchivedAt is not null)return Results.StatusCode(StatusCodes.Status410Gone);
    var cmds=await CommandLeaseService.LeaseAgentAsync(db,d.Id,20,ct);
    return Results.Ok(cmds.Select(x=>new{x.Id,x.Type,x.DispatchToken,arguments=JsonDocument.Parse(x.ArgumentsJson).RootElement.Clone()}));
});
app.MapPost("/api/agent/{agentId}/commands/{commandId:guid}/heartbeat",async(string agentId,Guid commandId,CommandLeaseHeartbeatRequest lease,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    var d=await AuthenticateAgent(agentId,request,db,ct);if(d is null)return Results.Unauthorized();
    if(d.ArchivedAt is not null)return Results.StatusCode(StatusCodes.Status410Gone);
    if(string.IsNullOrWhiteSpace(lease.DispatchToken))return Results.Conflict(new{error="Stale or invalid command dispatch token"});
    var now=DateTimeOffset.UtcNow;
    var updated=await db.RemoteCommands.Where(x=>x.Id==commandId&&x.DeviceId==d.Id&&x.CompletedAt==null&&(x.State==CommandState.Dispatched||x.State==CommandState.Running)&&x.DispatchToken==lease.DispatchToken).ExecuteUpdateAsync(setters=>setters
        .SetProperty(x=>x.State,CommandState.Running).SetProperty(x=>x.DispatchedAt,now),ct);
    return updated==1?Results.NoContent():Results.Conflict(new{error="Command lease expired or dispatch token is stale"});
});
app.MapPost("/api/agent/{agentId}/commands/{commandId:guid}/staged",async(string agentId,Guid commandId,CommandLeaseHeartbeatRequest lease,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    var d=await AuthenticateAgent(agentId,request,db,ct);if(d is null)return Results.Unauthorized();
    if(d.ArchivedAt is not null)return Results.StatusCode(StatusCodes.Status410Gone);
    if(string.IsNullOrWhiteSpace(lease.DispatchToken))return Results.Conflict(new{error="Stale or invalid command dispatch token"});
    var now=DateTimeOffset.UtcNow;
    var updated=await db.RemoteCommands.Where(x=>x.Id==commandId&&x.DeviceId==d.Id&&x.Type=="UpdateAgent"&&x.CompletedAt==null&&(x.State==CommandState.Dispatched||x.State==CommandState.Running)&&x.DispatchToken==lease.DispatchToken).ExecuteUpdateAsync(setters=>setters
        .SetProperty(x=>x.State,CommandState.Running).SetProperty(x=>x.DispatchedAt,now).SetProperty(x=>x.ResultText,"Update staged; waiting for Agent restart/version confirmation"),ct);
    return updated==1?Results.NoContent():Results.Conflict(new{error="Update command lease expired or dispatch token is stale"});
});
app.MapPost("/api/agent/{agentId}/commands/result",async(string agentId,CommandResultDto result,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    var d=await AuthenticateAgent(agentId,request,db,ct);if(d is null)return Results.Unauthorized();
    if(d.ArchivedAt is not null)return Results.StatusCode(StatusCodes.Status410Gone);
    if(string.IsNullOrWhiteSpace(result.DispatchToken))return Results.Conflict(new{error="Stale or invalid command dispatch token"});
    if(result.Success)
    {
        var active=await db.RemoteCommands.AsNoTracking().Where(x=>x.Id==result.CommandId&&x.DeviceId==d.Id&&x.CompletedAt==null&&(x.State==CommandState.Dispatched||x.State==CommandState.Running)&&x.DispatchToken==result.DispatchToken).Select(x=>new{x.Type,x.ArgumentsJson}).FirstOrDefaultAsync(ct);
        if(active?.Type=="UpdateAgent"&&!CommandTargetVersionMatches(active.ArgumentsJson,d.AgentVersion))return Results.UnprocessableEntity(new{error="Agent update success rejected until heartbeat reports the target version"});
    }
    var state=result.Success?CommandState.Succeeded:CommandState.Failed;var output=result.Output is {Length:>65535}?result.Output[..65535]:result.Output;var completedAt=DateTimeOffset.UtcNow;
    var updated=await db.RemoteCommands.Where(x=>x.Id==result.CommandId&&x.DeviceId==d.Id&&x.CompletedAt==null&&(x.State==CommandState.Dispatched||x.State==CommandState.Running)&&x.DispatchToken==result.DispatchToken).ExecuteUpdateAsync(setters=>setters
        .SetProperty(x=>x.State,state).SetProperty(x=>x.ExitCode,result.ExitCode).SetProperty(x=>x.ResultText,output).SetProperty(x=>x.CompletedAt,completedAt).SetProperty(x=>x.DispatchToken,(string?)null),ct);
    return updated==1?Results.NoContent():Results.Conflict(new{error="Command lease expired or dispatch token is stale"});
});
app.MapPost("/api/relay/{relayId:guid}/heartbeat",async(Guid relayId,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    var r=await AuthenticateRelay(relayId,request,db,ct);if(r is null)return Results.Unauthorized();
    // Backward compatible with <=0.5.7 Relays that send an empty heartbeat body.
    if(request.ContentLength!=0)
    {
        RelayHeartbeatDto? hb;try{hb=await request.ReadFromJsonAsync<RelayHeartbeatDto>(cancellationToken:ct);}catch(JsonException){return Results.BadRequest(new{error="Invalid Relay heartbeat JSON"});}
        if(hb is not null){var version=TrimTo(hb.Version,64);var platform=NormalizePlatform(hb.Platform);if(platform is null)return Results.BadRequest(new{error="Unsupported Relay platform"});var capabilities=(hb.Capabilities??[]).Where(x=>!string.IsNullOrWhiteSpace(x)).Select(x=>x.Trim()).Where(x=>x.Length<=64).Distinct(StringComparer.OrdinalIgnoreCase).Take(64).ToArray();r.Version=version??r.Version;r.Platform=platform;r.CapabilitiesJson=JsonSerializer.Serialize(capabilities);}
    }
    r.LastSeenAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync(ct);return Results.NoContent();
});
app.MapGet("/api/relay/{relayId:guid}/devices",async(Guid relayId,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    if(await AuthenticateRelay(relayId,request,db,ct) is null)return Results.Unauthorized();
    return Results.Ok(await db.Devices.AsNoTracking().Where(x=>x.RelayId==relayId&&x.ArchivedAt==null).OrderBy(x=>x.Name).ToListAsync(ct));
});
app.MapGet("/api/relay/{relayId:guid}/updates/{packageId:guid}",async(Guid relayId,Guid packageId,Guid commandId,string dispatchToken,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    if(await AuthenticateRelay(relayId,request,db,ct) is null)return Results.Unauthorized();var command=await db.RemoteCommands.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==commandId&&x.RelayId==relayId&&x.Type=="UpdateRelay"&&(x.State==CommandState.Dispatched||x.State==CommandState.Running),ct);if(command is null||!CommandLeaseService.MatchesDispatch(command,dispatchToken)||!CommandReferencesPackage(command,packageId))return Results.Forbid();var pkg=await db.NodeUpdatePackages.AsNoTracking().FirstOrDefaultAsync(x=>x.Id==packageId&&x.Target==UpdateTarget.Relay,ct);if(pkg is null||!File.Exists(pkg.StoragePath))return Results.NotFound();return Results.File(pkg.StoragePath,"application/zip",pkg.FileName,enableRangeProcessing:true);
});
app.MapGet("/api/relay/{relayId:guid}/commands",async(Guid relayId,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    var r=await AuthenticateRelay(relayId,request,db,ct);if(r is null)return Results.Unauthorized();
    var cmds=await CommandLeaseService.LeaseRelayAsync(db,relayId,50,ct);
    return Results.Ok(cmds.Select(x=>new{x.Id,x.DeviceId,x.Type,x.DispatchToken,arguments=JsonDocument.Parse(x.ArgumentsJson).RootElement.Clone()}));
});
app.MapPost("/api/relay/{relayId:guid}/commands/{commandId:guid}/heartbeat",async(Guid relayId,Guid commandId,CommandLeaseHeartbeatRequest lease,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    var r=await AuthenticateRelay(relayId,request,db,ct);if(r is null)return Results.Unauthorized();
    if(string.IsNullOrWhiteSpace(lease.DispatchToken))return Results.Conflict(new{error="Stale or invalid command dispatch token"});
    var now=DateTimeOffset.UtcNow;
    var updated=await db.RemoteCommands.Where(x=>x.Id==commandId&&x.RelayId==relayId&&x.CompletedAt==null&&(x.State==CommandState.Dispatched||x.State==CommandState.Running)&&x.DispatchToken==lease.DispatchToken).ExecuteUpdateAsync(setters=>setters
        .SetProperty(x=>x.State,CommandState.Running).SetProperty(x=>x.DispatchedAt,now),ct);
    return updated==1?Results.NoContent():Results.Conflict(new{error="Command lease expired or dispatch token is stale"});
});
app.MapPost("/api/relay/{relayId:guid}/commands/{commandId:guid}/staged",async(Guid relayId,Guid commandId,CommandLeaseHeartbeatRequest lease,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    var r=await AuthenticateRelay(relayId,request,db,ct);if(r is null)return Results.Unauthorized();
    if(string.IsNullOrWhiteSpace(lease.DispatchToken))return Results.Conflict(new{error="Stale or invalid command dispatch token"});
    var now=DateTimeOffset.UtcNow;
    var updated=await db.RemoteCommands.Where(x=>x.Id==commandId&&x.RelayId==relayId&&x.Type=="UpdateRelay"&&x.CompletedAt==null&&(x.State==CommandState.Dispatched||x.State==CommandState.Running)&&x.DispatchToken==lease.DispatchToken).ExecuteUpdateAsync(setters=>setters
        .SetProperty(x=>x.State,CommandState.Running).SetProperty(x=>x.DispatchedAt,now).SetProperty(x=>x.ResultText,"Update staged; waiting for Relay restart/version confirmation"),ct);
    return updated==1?Results.NoContent():Results.Conflict(new{error="Update command lease expired or dispatch token is stale"});
});
app.MapPost("/api/relay/{relayId:guid}/commands/result",async(Guid relayId,CommandResultDto result,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    var r=await AuthenticateRelay(relayId,request,db,ct);if(r is null)return Results.Unauthorized();
    if(string.IsNullOrWhiteSpace(result.DispatchToken))return Results.Conflict(new{error="Stale or invalid command dispatch token"});
    if(result.Success)
    {
        var active=await db.RemoteCommands.AsNoTracking().Where(x=>x.Id==result.CommandId&&x.RelayId==relayId&&x.CompletedAt==null&&(x.State==CommandState.Dispatched||x.State==CommandState.Running)&&x.DispatchToken==result.DispatchToken).Select(x=>new{x.Type,x.ArgumentsJson}).FirstOrDefaultAsync(ct);
        if(active?.Type=="UpdateRelay"&&!CommandTargetVersionMatches(active.ArgumentsJson,r.Version))return Results.UnprocessableEntity(new{error="Relay update success rejected until heartbeat reports the target version"});
    }
    var state=result.Success?CommandState.Succeeded:CommandState.Failed;var output=result.Output is {Length:>65535}?result.Output[..65535]:result.Output;var completedAt=DateTimeOffset.UtcNow;
    var updated=await db.RemoteCommands.Where(x=>x.Id==result.CommandId&&x.RelayId==relayId&&x.CompletedAt==null&&(x.State==CommandState.Dispatched||x.State==CommandState.Running)&&x.DispatchToken==result.DispatchToken).ExecuteUpdateAsync(setters=>setters
        .SetProperty(x=>x.State,state).SetProperty(x=>x.ExitCode,result.ExitCode).SetProperty(x=>x.ResultText,output).SetProperty(x=>x.CompletedAt,completedAt).SetProperty(x=>x.DispatchToken,(string?)null),ct);
    return updated==1?Results.NoContent():Results.Conflict(new{error="Command lease expired or dispatch token is stale"});
});
app.MapPost("/api/relay/{relayId:guid}/discovery",async(Guid relayId,RelayDiscoveryDto payload,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    var r=await AuthenticateRelay(relayId,request,db,ct);if(r is null)return Results.Unauthorized();
    if(payload.RelayId!=Guid.Empty&&payload.RelayId!=relayId)return Results.BadRequest(new{error="relayId mismatch"});
    if(payload.Devices is null||payload.Devices.Count>4096)return Results.BadRequest(new{error="Discovery payload exceeds 4096 devices"});
    var now=DateTimeOffset.UtcNow;var captured=NormalizeClientTime(payload.CapturedAt,now);
    var existing=await db.Devices.Where(x=>x.SiteId==r.SiteId).ToListAsync(ct);
    var byMac=existing.Where(x=>!string.IsNullOrWhiteSpace(x.MacAddress)).GroupBy(x=>x.MacAddress!,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.First(),StringComparer.OrdinalIgnoreCase);
    var byHost=existing.Where(x=>!string.IsNullOrWhiteSpace(x.Hostname)).GroupBy(x=>x.Hostname!,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.ToList(),StringComparer.OrdinalIgnoreCase);
    var byIp=existing.Where(x=>!string.IsNullOrWhiteSpace(x.IpAddress)).GroupBy(x=>x.IpAddress!,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.ToList(),StringComparer.OrdinalIgnoreCase);

    foreach(var x in payload.Devices)
    {
        var ip=x.IpAddress?.Trim();if(string.IsNullOrWhiteSpace(ip)||!System.Net.IPAddress.TryParse(ip,out var parsedIp)||parsedIp.AddressFamily!=System.Net.Sockets.AddressFamily.InterNetwork)continue;
        var mac=NormalizeMacAddress(x.MacAddress);var hostname=TrimTo(x.Hostname,255);Device? d=null;
        if(mac is not null)byMac.TryGetValue(mac,out d);
        if(d is null&&!string.IsNullOrWhiteSpace(hostname)&&byHost.TryGetValue(hostname,out var hostMatches))d=hostMatches.FirstOrDefault(z=>z.MacAddress==null||mac==null||string.Equals(z.MacAddress,mac,StringComparison.OrdinalIgnoreCase)||z.AgentId!=null);
        if(d is null&&byIp.TryGetValue(ip,out var ipMatches))d=ipMatches.FirstOrDefault(z=>z.MacAddress==null||mac==null||string.Equals(z.MacAddress,mac,StringComparison.OrdinalIgnoreCase));
        if(d?.ArchivedAt is not null)continue;
        if(d is null)
        {
            d=new Device{SiteId=r.SiteId,RelayId=r.Id,Kind=x.Kind,Name=hostname??ip,FirstSeenAt=captured};db.Devices.Add(d);existing.Add(d);
            if(mac is not null)byMac.TryAdd(mac,d);
            if(hostname is not null){if(!byHost.TryGetValue(hostname,out var list)){list=new List<Device>();byHost[hostname]=list;}list.Add(d);}
            if(!byIp.TryGetValue(ip,out var ipList)){ipList=new List<Device>();byIp[ip]=ipList;}ipList.Add(d);
        }
        d.RelayId=r.Id;d.IpAddress=ip;d.MacAddress=mac??d.MacAddress;d.Hostname=hostname??d.Hostname;d.Name=hostname??d.Name;d.Vendor=TrimTo(x.Vendor,200)??d.Vendor;d.Model=TrimTo(x.Model,200)??d.Model;d.SerialNumber=TrimTo(x.SerialNumber,200)??d.SerialNumber;if(d.AgentId is null)d.Kind=x.Kind;if(x.Online)MarkReachable(d,captured);
        if(x.Metadata is not null)
        {
            var safeMetadata=x.Metadata.Where(kv=>kv.Key.Length<=128&&kv.Value is not null&&kv.Value.Length<=1024).Take(64).ToDictionary(kv=>kv.Key,kv=>kv.Value);
            d.MetadataJson=JsonSerializer.Serialize(safeMetadata);if(safeMetadata.TryGetValue("broadcast",out var broadcast)&&System.Net.IPAddress.TryParse(broadcast,out _))d.BroadcastAddress=broadcast;
        }
        if((d.Kind is DeviceKind.WindowsPc or DeviceKind.WindowsServer)&&d.RelayId!=null&&!string.IsNullOrWhiteSpace(d.MacAddress)&&!string.IsNullOrWhiteSpace(d.BroadcastAddress))d.WakeOnLanEnabled=true;
    }
    r.LastSeenAt=now;await db.SaveChangesAsync(ct);return Results.NoContent();
});
app.MapPost("/api/relay/{relayId:guid}/presence",async(Guid relayId,RelayPresenceDto payload,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    if(await AuthenticateRelay(relayId,request,db,ct) is null)return Results.Unauthorized();
    if(payload.Devices is null||payload.Devices.Count>4096)return Results.BadRequest(new{error="Presence payload exceeds 4096 devices"});
    var ids=payload.Devices.Select(x=>x.DeviceId).Distinct().ToList();var devices=await db.Devices.Where(x=>x.RelayId==relayId&&x.ArchivedAt==null&&ids.Contains(x.Id)).ToDictionaryAsync(x=>x.Id,ct);var now=DateTimeOffset.UtcNow;var captured=NormalizeClientTime(payload.CapturedAt,now);
    foreach(var row in payload.Devices)
    {
        if(!devices.TryGetValue(row.DeviceId,out var d))continue;
        db.MetricSamples.Add(new MetricSample{DeviceId=d.Id,Key="network.reachable",Value=row.Online?1:0,Unit="bool",CapturedAt=captured});
        if(row.Online&&row.LatencyMs.HasValue&&double.IsFinite(row.LatencyMs.Value)&&row.LatencyMs.Value is >=0 and <=60000)db.MetricSamples.Add(new MetricSample{DeviceId=d.Id,Key="network.ping_ms",Value=row.LatencyMs.Value,Unit="ms",CapturedAt=captured});
        d.LastMetricAt=now;if(row.Online)MarkReachable(d,now);
    }
    await db.SaveChangesAsync(ct);return Results.NoContent();
});
app.MapPost("/api/relay/{relayId:guid}/printer",async(Guid relayId,PrinterStatusDto p,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    if(await AuthenticateRelay(relayId,request,db,ct) is null)return Results.Unauthorized();var d=await db.Devices.FirstOrDefaultAsync(x=>x.Id==p.DeviceId&&x.RelayId==relayId&&x.ArchivedAt==null,ct);if(d is null)return Results.NotFound();
    static int? Percent(int? v)=>v.HasValue?Math.Clamp(v.Value,0,100):null;
    int? pageCount=p.PageCount.HasValue?Math.Max(0,p.PageCount.Value):null;var black=Percent(p.TonerBlackPercent);var cyan=Percent(p.TonerCyanPercent);var magenta=Percent(p.TonerMagentaPercent);var yellow=Percent(p.TonerYellowPercent);
    var errorsJson=TrimTo(p.ErrorsJson,65535);var errorCount=0;if(!string.IsNullOrWhiteSpace(errorsJson)){try{using var doc=JsonDocument.Parse(errorsJson);if(doc.RootElement.TryGetProperty("errors",out var errors)&&errors.ValueKind==JsonValueKind.Array)errorCount=errors.GetArrayLength();}catch(JsonException){}}
    var s=await db.PrinterStatuses.FindAsync([p.DeviceId],ct);s??=new PrinterStatus{DeviceId=p.DeviceId};s.PageCount=pageCount;s.TonerBlackPercent=black;s.TonerCyanPercent=cyan;s.TonerMagentaPercent=magenta;s.TonerYellowPercent=yellow;s.SuppliesJson=TrimTo(p.SuppliesJson,65535);s.ErrorsJson=errorsJson;s.UpdatedAt=DateTimeOffset.UtcNow;if(db.Entry(s).State==EntityState.Detached)db.PrinterStatuses.Add(s);
    void M(string k,int? v){if(v.HasValue)db.MetricSamples.Add(new MetricSample{DeviceId=d.Id,Key=k,Value=v.Value,CapturedAt=DateTimeOffset.UtcNow});}M("printer.toner.black_percent",black);M("printer.toner.cyan_percent",cyan);M("printer.toner.magenta_percent",magenta);M("printer.toner.yellow_percent",yellow);M("printer.error_count",errorCount);MarkReachable(d,DateTimeOffset.UtcNow);await db.SaveChangesAsync(ct);return Results.NoContent();
});
app.MapPost("/api/relay/{relayId:guid}/metrics",async(Guid relayId,List<RelayMetricDto> rows,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    if(await AuthenticateRelay(relayId,request,db,ct) is null)return Results.Unauthorized();
    if(rows is null||rows.Count>10000)return Results.BadRequest(new{error="Metric payload exceeds 10000 rows"});
    var ids=rows.Select(x=>x.DeviceId).Distinct().ToList();if(ids.Count>4096)return Results.BadRequest(new{error="Metric payload references more than 4096 devices"});var allowed=await db.Devices.Where(x=>x.RelayId==relayId&&x.ArchivedAt==null&&ids.Contains(x.Id)).ToListAsync(ct);var set=allowed.Select(x=>x.Id).ToHashSet();var now=DateTimeOffset.UtcNow;
    foreach(var x in rows.Where(x=>set.Contains(x.DeviceId)&&IsValidMetric(x.Key,x.Value)))db.MetricSamples.Add(new MetricSample{DeviceId=x.DeviceId,Key=x.Key.Trim(),Value=x.Value,Unit=TrimTo(x.Unit,32),CapturedAt=NormalizeClientTime(x.CapturedAt??now,now)});
    foreach(var d in allowed){d.LastSeenAt=now;d.LastMetricAt=now;}
    await db.SaveChangesAsync(ct);return Results.NoContent();
});
app.MapPost("/api/relay/{relayId:guid}/links",async(Guid relayId,List<NetworkLinkDto> rows,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    var relay=await AuthenticateRelay(relayId,request,db,ct);if(relay is null)return Results.Unauthorized();if(rows is null||rows.Count>10000)return Results.BadRequest(new{error="Link payload exceeds 10000 rows"});var now=DateTimeOffset.UtcNow;
    var localIds=rows.Select(x=>x.LocalDeviceId).Distinct().ToList();if(localIds.Count>4096)return Results.BadRequest(new{error="Link payload references more than 4096 local devices"});var locals=await db.Devices.Where(x=>x.RelayId==relayId&&x.ArchivedAt==null&&localIds.Contains(x.Id)).ToDictionaryAsync(x=>x.Id,ct);var siteIds=locals.Values.Select(x=>x.SiteId).Distinct().ToList();
    var siteDevices=await db.Devices.AsNoTracking().Where(x=>x.ArchivedAt==null&&siteIds.Contains(x.SiteId)).Select(x=>new{x.Id,x.SiteId,x.Name,x.Hostname}).ToListAsync(ct);
    var remoteByName=new Dictionary<(Guid Site,string Name),Guid>();foreach(var d in siteDevices){if(!string.IsNullOrWhiteSpace(d.Name))remoteByName.TryAdd((d.SiteId,d.Name.ToUpperInvariant()),d.Id);if(!string.IsNullOrWhiteSpace(d.Hostname))remoteByName.TryAdd((d.SiteId,d.Hostname.ToUpperInvariant()),d.Id);}
    var existingLinks=await db.NetworkLinks.Where(x=>localIds.Contains(x.LocalDeviceId)).ToListAsync(ct);var linkMap=existingLinks.ToDictionary(x=>(x.LocalDeviceId,x.LocalIfIndex,x.RemoteDeviceId));
    foreach(var x in rows)
    {
        if(!locals.TryGetValue(x.LocalDeviceId,out var local))continue;local.LastSeenAt=now;var name=TrimTo(x.RemoteSystemName,200);if(string.IsNullOrWhiteSpace(name)||!remoteByName.TryGetValue((local.SiteId,name.ToUpperInvariant()),out var remoteId)||remoteId==local.Id)continue;
        var key=(local.Id,x.LocalIfIndex,remoteId);if(!linkMap.TryGetValue(key,out var link)){link=new NetworkLink{LocalDeviceId=local.Id,LocalIfIndex=x.LocalIfIndex,RemoteDeviceId=remoteId};db.NetworkLinks.Add(link);linkMap[key]=link;}
        link.RemotePort=TrimTo(x.RemotePort,200);link.Source=TrimTo(x.Source,32)??"LLDP";link.LastSeenAt=now;
    }
    await db.SaveChangesAsync(ct);return Results.NoContent();
});
app.MapPost("/api/relay/{relayId:guid}/interfaces",async(Guid relayId,List<NetworkInterfaceDto> rows,HttpRequest request,AppDbContext db,CancellationToken ct)=>
{
    if(await AuthenticateRelay(relayId,request,db,ct) is null)return Results.Unauthorized();if(rows is null||rows.Count>10000)return Results.BadRequest(new{error="Interface payload exceeds 10000 rows"});var now=DateTimeOffset.UtcNow;
    var deviceIds=rows.Select(x=>x.DeviceId).Distinct().ToList();if(deviceIds.Count>4096)return Results.BadRequest(new{error="Interface payload references more than 4096 devices"});var devices=await db.Devices.Where(x=>x.RelayId==relayId&&x.ArchivedAt==null&&deviceIds.Contains(x.Id)).ToDictionaryAsync(x=>x.Id,ct);var current=await db.NetworkInterfaces.Where(x=>deviceIds.Contains(x.DeviceId)).ToListAsync(ct);var map=current.ToDictionary(x=>(x.DeviceId,x.IfIndex));
    foreach(var x in rows)
    {
        if(!devices.TryGetValue(x.DeviceId,out var d)||x.IfIndex<=0||x.IfIndex>100000)continue;d.LastSeenAt=now;d.LastMetricAt=now;if(!map.TryGetValue((x.DeviceId,x.IfIndex),out var n)){n=new NetworkInterface{DeviceId=x.DeviceId,IfIndex=x.IfIndex};db.NetworkInterfaces.Add(n);map[(x.DeviceId,x.IfIndex)]=n;}
        n.Name=TrimTo(x.Name,256)??$"if{x.IfIndex}";n.MacAddress=NormalizeMacAddress(x.MacAddress);n.IsUp=x.IsUp;n.SpeedBps=Math.Max(0,x.SpeedBps);n.InOctets=Math.Max(0,x.InOctets);n.OutOctets=Math.Max(0,x.OutOctets);n.VlanId=x.VlanId is >=1 and <=4094?x.VlanId:null;n.UpdatedAt=now;
    }
    await db.SaveChangesAsync(ct);return Results.NoContent();
});

app.Run();

static object CommandForUser(RemoteCommand command,bool administrator)
{
    var privileged=CommandCatalog.RequiresAdministrator(command.Type);
    return new
    {
        command.Id,command.DeviceId,command.RelayId,command.Target,command.Type,command.State,
        command.CreatedAt,command.DispatchedAt,command.DispatchAttempts,command.CompletedAt,command.RequestedBy,command.ExitCode,
        argumentsJson=administrator||!privileged?command.ArgumentsJson:null,
        resultText=administrator||!privileged?command.ResultText:(command.CompletedAt is null?"Privileged command details are restricted":"Privileged command result is restricted")
    };
}

static void MarkReachable(Device device,DateTimeOffset seenAt)
{
    device.LastSeenAt=seenAt;
    if(device.State is DeviceState.Unknown or DeviceState.Offline)device.State=DeviceState.Online;
}

static DateTimeOffset NormalizeClientTime(DateTimeOffset value,DateTimeOffset now)
{
    if(value==default||value<now.AddMinutes(-10)||value>now.AddMinutes(10))return now;
    return value;
}
static bool IsValidMetric(string? key,double value)=>!string.IsNullOrWhiteSpace(key)&&key.Trim().Length<=128&&double.IsFinite(value);
static string? TrimTo(string? value,int max)
{
    if(string.IsNullOrWhiteSpace(value))return null;var v=value.Trim();return v.Length<=max?v:v[..max];
}
static string? NormalizeMacAddress(string? value)
{
    if(string.IsNullOrWhiteSpace(value))return null;var hex=new string(value.Where(Uri.IsHexDigit).ToArray());if(hex.Length!=12)return null;return string.Join(':',Enumerable.Range(0,6).Select(i=>hex.Substring(i*2,2).ToUpperInvariant()));
}

static async Task<string?> ValidateAsset(AssetRecord asset,Guid? currentId,AppDbContext db,CancellationToken ct)
{
    var inv=asset.InventoryNumber?.Trim()??"";if(inv.Length is <1 or >160)return "InventoryNumber is required and must be <= 160 characters";
    if((asset.ResponsiblePerson?.Trim().Length??0)>160)return "ResponsiblePerson must be <= 160 characters";
    if((asset.Department?.Trim().Length??0)>160)return "Department must be <= 160 characters";
    if((asset.Room?.Trim().Length??0)>160)return "Room must be <= 160 characters";
    if((asset.MetadataJson?.Length??0)>65535)return "MetadataJson is too large";
    var statuses=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"InStock","InUse","Reserved","Repair","Retired","Lost","Disposed"};
    if(!statuses.Contains(asset.LifecycleStatus??""))return "Unsupported lifecycle status";
    if(asset.WarrantyUntil.HasValue&&asset.PurchaseDate.HasValue&&asset.WarrantyUntil<asset.PurchaseDate)return "WarrantyUntil cannot be earlier than PurchaseDate";
    if(await db.Assets.AnyAsync(x=>x.InventoryNumber==inv&&(!currentId.HasValue||x.Id!=currentId.Value),ct))return "InventoryNumber already exists";
    if(asset.DeviceId.HasValue)
    {
        if(!await db.Devices.AnyAsync(x=>x.Id==asset.DeviceId.Value,ct))return "Linked device not found";
        if(await db.Assets.AnyAsync(x=>x.DeviceId==asset.DeviceId&&(!currentId.HasValue||x.Id!=currentId.Value),ct))return "This device is already linked to another asset";
    }
    try{using var _=JsonDocument.Parse(string.IsNullOrWhiteSpace(asset.MetadataJson)?"{}":asset.MetadataJson);}catch(JsonException){return "MetadataJson must contain valid JSON";}
    return null;
}
static void NormalizeAsset(AssetRecord asset)
{
    asset.InventoryNumber=asset.InventoryNumber.Trim();asset.ResponsiblePerson=asset.ResponsiblePerson?.Trim();asset.Department=asset.Department?.Trim();asset.Room=asset.Room?.Trim();asset.LifecycleStatus=asset.LifecycleStatus.Trim();asset.MetadataJson=string.IsNullOrWhiteSpace(asset.MetadataJson)?"{}":asset.MetadataJson;
}


static string? ValidateMaintenanceRequest(bool enabled,DateTimeOffset? until,string? reason,DateTimeOffset now)
{
    if(!enabled&&until.HasValue)return "MaintenanceUntil requires maintenance=true";
    if(!enabled&&!string.IsNullOrWhiteSpace(reason))return "MaintenanceReason requires maintenance=true";
    if(enabled&&until.HasValue&&until.Value<=now.AddMinutes(1))return "MaintenanceUntil must be at least one minute in the future";
    if(enabled&&until.HasValue&&until.Value>now.AddDays(365))return "MaintenanceUntil cannot be more than 365 days in the future";
    if((reason?.Trim().Length??0)>512)return "MaintenanceReason must be <= 512 characters";
    return null;
}
static void ApplyMaintenance(Device d,bool enabled,DateTimeOffset? until,string? reason,string actor,DateTimeOffset now)
{
    if(enabled)
    {
        if(d.State!=DeviceState.Maintenance||!d.MaintenanceStartedAt.HasValue)d.MaintenanceStartedAt=now;
        d.State=DeviceState.Maintenance;d.MaintenanceUntil=until?.ToUniversalTime();var normalized=reason?.Trim();d.MaintenanceReason=string.IsNullOrWhiteSpace(normalized)?null:normalized;d.MaintenanceBy=actor;
    }
    else
    {
        if(d.State==DeviceState.Maintenance)d.State=DeviceState.Unknown;
        d.MaintenanceStartedAt=null;d.MaintenanceUntil=null;d.MaintenanceReason=null;d.MaintenanceBy=null;
    }
}

static string RedactAutomationActionsForExport(string? actionsJson,out bool privilegedArgumentsRedacted)
{
    privilegedArgumentsRedacted=false;
    if(string.IsNullOrWhiteSpace(actionsJson))return "[]";
    try
    {
        using var doc=JsonDocument.Parse(actionsJson);
        if(doc.RootElement.ValueKind!=JsonValueKind.Array){privilegedArgumentsRedacted=true;return "[]";}
        var safeActions=new List<object?>();
        foreach(var action in doc.RootElement.EnumerateArray())
        {
            if(action.ValueKind!=JsonValueKind.Object){safeActions.Add(JsonSerializer.Deserialize<object?>(action.GetRawText()));continue;}
            var type=action.TryGetProperty("type",out var typeNode)&&typeNode.ValueKind==JsonValueKind.String?typeNode.GetString():null;
            if(CommandCatalog.RequiresAdministrator(type))
            {
                privilegedArgumentsRedacted=true;
                safeActions.Add(new{type,args=new{redacted=true,reason="administrator_only_command_arguments"}});
                continue;
            }
            safeActions.Add(JsonSerializer.Deserialize<object?>(action.GetRawText()));
        }
        return JsonSerializer.Serialize(safeActions,new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }
    catch(JsonException)
    {
        privilegedArgumentsRedacted=true;
        return "[]";
    }
}

static string? NormalizePlatform(string? value)
{
    var p=value?.Trim().ToLowerInvariant();return p is "win-x64" or "linux-x64"?p:null;
}
static bool IsSafeVersion(string? value)=>!string.IsNullOrWhiteSpace(value)&&value.Length<=64&&System.Text.RegularExpressions.Regex.IsMatch(value,"^[0-9]+(?:\\.[0-9]+){1,3}(?:-[0-9A-Za-z.-]+)?$");
static Version ParseVersionForSort(string? value)
{
    var core=(value??"").Split('-',2)[0];return Version.TryParse(core,out var v)?v:new Version(0,0);
}
static int CompareSafeVersions(string? left,string? right)
{
    var l=left?.Trim()??"";var r=right?.Trim()??"";
    var lp=l.Split('-',2);var rp=r.Split('-',2);
    var core=ParseVersionForSort(l).CompareTo(ParseVersionForSort(r));if(core!=0)return core;
    var lPre=lp.Length==2?lp[1]:null;var rPre=rp.Length==2?rp[1]:null;
    if(lPre is null&&rPre is null)return 0;if(lPre is null)return 1;if(rPre is null)return -1;
    var la=lPre.Split('.');var ra=rPre.Split('.');
    for(var i=0;i<Math.Max(la.Length,ra.Length);i++)
    {
        if(i>=la.Length)return -1;if(i>=ra.Length)return 1;
        var ln=long.TryParse(la[i],out var lnum);var rn=long.TryParse(ra[i],out var rnum);
        int cmp;if(ln&&rn)cmp=lnum.CompareTo(rnum);else if(ln)cmp=-1;else if(rn)cmp=1;else cmp=string.CompareOrdinal(la[i],ra[i]);
        if(cmp!=0)return cmp;
    }
    return 0;
}
static bool IsVersionOlder(string? current,string target)=>CompareSafeVersions(current,target)<0;
static string? ValidateUpdateArchive(string path,string expectedExecutable,string platform)
{
    try
    {
        using var zip=ZipFile.OpenRead(path);if(zip.Entries.Count is <1 or >5000)return "Update archive must contain 1-5000 files";long total=0;var expected=platform=="win-x64"?expectedExecutable:expectedExecutable+"";var found=false;
        foreach(var e in zip.Entries){total+=e.Length;if(total>1L*1024*1024*1024)return "Expanded update archive is too large (maximum 1 GiB)";var name=e.FullName.Replace('\\','/');if(name.StartsWith('/')||name.Contains("../",StringComparison.Ordinal)||Path.IsPathRooted(name))return "Update archive contains an unsafe path";var leaf=Path.GetFileName(name);if((leaf.StartsWith("appsettings",StringComparison.OrdinalIgnoreCase)&&leaf.EndsWith(".json",StringComparison.OrdinalIgnoreCase))||leaf.StartsWith("relay-state",StringComparison.OrdinalIgnoreCase)||leaf.StartsWith("relay-bootstrap",StringComparison.OrdinalIgnoreCase)||leaf.StartsWith("relay-snmp-community",StringComparison.OrdinalIgnoreCase)||leaf.Equals("relay-known-hosts",StringComparison.OrdinalIgnoreCase))return "Update archive must not contain runtime configuration or protected credential/state files";if(string.Equals(name,expected,StringComparison.OrdinalIgnoreCase)||(!expected.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)&&string.Equals(name,expected+".exe",StringComparison.OrdinalIgnoreCase)))found=true;}
        return found?null:$"Update archive does not contain {expectedExecutable}";
    }
    catch(InvalidDataException){return "Invalid ZIP update archive";}
}
static bool CommandReferencesPackage(RemoteCommand command,Guid packageId)
{
    try{using var doc=JsonDocument.Parse(command.ArgumentsJson);return doc.RootElement.TryGetProperty("packageId",out var p)&&Guid.TryParse(p.GetString(),out var id)&&id==packageId;}catch{return false;}
}
static bool CommandTargetVersionMatches(string argumentsJson,string? runningVersion)
{
    if(string.IsNullOrWhiteSpace(runningVersion))return false;
    try
    {
        using var doc=JsonDocument.Parse(argumentsJson);
        return doc.RootElement.TryGetProperty("version",out var value)&&value.ValueKind==JsonValueKind.String&&string.Equals(value.GetString()?.Trim(),runningVersion.Trim(),StringComparison.OrdinalIgnoreCase);
    }
    catch{return false;}
}

static string? NormalizeRole(string? role)
{
    if(role?.Equals("Administrator",StringComparison.OrdinalIgnoreCase)==true)return "Administrator";
    if(role?.Equals("IT Engineer",StringComparison.OrdinalIgnoreCase)==true)return "IT Engineer";
    return null;
}
static bool StrongPassword(string? password)=>!string.IsNullOrWhiteSpace(password)&&password.Length is >=12 and <=256&&!password.Contains("replace-with",StringComparison.OrdinalIgnoreCase)&&!password.Contains("changeme",StringComparison.OrdinalIgnoreCase);
static string? ValidateAlertRule(AlertRule rule)
{
    if(string.IsNullOrWhiteSpace(rule.Name)||rule.Name.Trim().Length>200)return "Alert rule name is required and must be <= 200 characters";
    if(string.IsNullOrWhiteSpace(rule.MetricKey)||rule.MetricKey.Trim().Length>128)return "MetricKey is required and must be <= 128 characters";
    if(double.IsNaN(rule.Threshold)||double.IsInfinity(rule.Threshold))return "Threshold must be a finite number";
    if(rule.DurationSeconds is <0 or >604800)return "DurationSeconds must be between 0 and 604800";
    return null;
}

static async Task<Device?> AuthenticateAgent(string agentId,HttpRequest request,AppDbContext db,CancellationToken ct)
{
    if(!request.Headers.TryGetValue("X-Agent-Secret",out var secret))return null;var d=await db.Devices.FirstOrDefaultAsync(x=>x.AgentId==agentId,ct);return d is not null&&d.AgentSecretHash is not null&&Security.FixedEquals(secret.ToString(),d.AgentSecretHash)?d:null;
}
static async Task<RelayNode?> AuthenticateRelay(Guid relayId,HttpRequest request,AppDbContext db,CancellationToken ct)
{
    if(!request.Headers.TryGetValue("X-Relay-Secret",out var secret))return null;var r=await db.Relays.FirstOrDefaultAsync(x=>x.Id==relayId&&x.Enabled,ct);return r is not null&&Security.FixedEquals(secret.ToString(),r.SecretHash)?r:null;
}

record LoginRequest(string Username,string Password);
record UserCreateRequest(string? Username,string? DisplayName,string? Role,string? Password);
record UserUpdateRequest(string? DisplayName,string? Role,bool? Enabled,string? Password);
record SiteCreateRequest(string? Name,string? Code,string? Description);
record SiteUpdateRequest(string? Name,string? Description);
record RelayUpdateRequest(string? Name,bool? Enabled);
record DeviceUpdateRequest(string? Name,bool? WakeOnLanEnabled,string? BroadcastAddress,string? MetadataJson,bool? Maintenance,DateTimeOffset? MaintenanceUntil,string? MaintenanceReason);
record CommandRequest(string Type,JsonElement Arguments);
record CommandLeaseHeartbeatRequest(string DispatchToken);
record BulkCommandRequest(string Type,List<Guid> DeviceIds,JsonElement Arguments);
record BulkMaintenanceRequest(List<Guid>? DeviceIds,bool Maintenance,DateTimeOffset? MaintenanceUntil,string? MaintenanceReason);
record SoftwareDeployRequest(Guid PackageId,List<Guid> DeviceIds,string? SilentArgs);
record UpdateDeployRequest(Guid PackageId,List<Guid>? DeviceIds,List<Guid>? RelayIds);
record NotificationChannelRequest(string? Name,string? Kind,bool? Enabled,JsonElement? Config);
record AlertNotificationBindingItem(Guid NotificationChannelId,bool NotifyOnOpen=true,bool NotifyOnResolve=true);
record AlertNotificationBindingRequest(List<AlertNotificationBindingItem>? Items);
