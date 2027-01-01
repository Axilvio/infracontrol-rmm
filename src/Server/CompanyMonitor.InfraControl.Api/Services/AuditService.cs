using System.Text.Json;
using CompanyMonitor.InfraControl.Api.Data;
using CompanyMonitor.InfraControl.Api.Models;

namespace CompanyMonitor.InfraControl.Api.Services;
public sealed class AuditService(AppDbContext db,IConfiguration configuration)
{
    public async Task Write(string actor,string action,string? targetType,string? targetId,object? data,HttpContext? http,CancellationToken ct)
    {
        db.AuditEntries.Add(new AuditEntry{Actor=actor,Action=action,TargetType=targetType,TargetId=targetId,DataJson=data is null?null:JsonSerializer.Serialize(data),IpAddress=ClientIp(http)});
        await db.SaveChangesAsync(ct);
    }

    string? ClientIp(HttpContext? http)
    {
        if(http is null)return null;
        var trust=configuration.GetValue<bool>("Proxy:TrustClientIpHeaders");
        var cidrs=configuration.GetSection("Proxy:TrustedProxyCidrs").Get<string[]>()??[];
        return ClientAddressResolver.Resolve(http,trust,cidrs);
    }
}
