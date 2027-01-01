using System.Text.Json;
using CompanyMonitor.InfraControl.Api.Data;
using CompanyMonitor.InfraControl.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CompanyMonitor.InfraControl.Api.Services;

/// <summary>
/// Converts tracked AlertIncident open/resolve transitions into durable outbox rows.
/// The caller must own a database transaction: notification intent is inserted with
/// ON CONFLICT DO NOTHING before SaveChanges and therefore commits/rolls back together
/// with the incident mutation. Delivery remains intentionally at-least-once.
/// </summary>
public static class AlertNotificationOutbox
{
    public static async Task EnqueueTrackedAsync(AppDbContext db,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null)throw new InvalidOperationException("Alert notification outbox requires an explicit database transaction.");
        var transitions=new List<(AlertIncident Incident,NotificationEventKind EventKind,DateTimeOffset EventAt)>();
        foreach(var entry in db.ChangeTracker.Entries<AlertIncident>())
        {
            if(entry.State==EntityState.Added)transitions.Add((entry.Entity,NotificationEventKind.AlertOpened,entry.Entity.OpenedAt));
            else if(entry.State==EntityState.Modified)
            {
                var p=entry.Property(x=>x.ResolvedAt);
                if(p.IsModified&&p.OriginalValue is null&&p.CurrentValue is DateTimeOffset resolved)transitions.Add((entry.Entity,NotificationEventKind.AlertResolved,resolved));
            }
        }
        if(transitions.Count==0)return;
        var ruleIds=transitions.Select(x=>x.Incident.AlertRuleId).Distinct().ToArray();
        var bindings=await (from b in db.AlertNotificationBindings.AsNoTracking()
                            join c in db.NotificationChannels.AsNoTracking() on b.NotificationChannelId equals c.Id
                            where ruleIds.Contains(b.AlertRuleId)&&c.Enabled
                            select new{b.AlertRuleId,b.NotificationChannelId,b.NotifyOnOpen,b.NotifyOnResolve}).ToListAsync(ct);
        if(bindings.Count==0)return;
        var byRule=bindings.GroupBy(x=>x.AlertRuleId).ToDictionary(g=>g.Key,g=>g.ToList());
        var deviceIds=transitions.Select(x=>x.Incident.DeviceId).Distinct().ToArray();
        var devices=await db.Devices.AsNoTracking().Where(x=>deviceIds.Contains(x.Id)).Select(x=>new{x.Id,x.SiteId,x.Name,x.IpAddress,x.Kind}).ToDictionaryAsync(x=>x.Id,ct);
        foreach(var transition in transitions)
        {
            if(!byRule.TryGetValue(transition.Incident.AlertRuleId,out var targets))continue;
            foreach(var target in targets)
            {
                if(transition.EventKind==NotificationEventKind.AlertOpened&&!target.NotifyOnOpen)continue;
                if(transition.EventKind==NotificationEventKind.AlertResolved&&!target.NotifyOnResolve)continue;
                var dedup=$"{transition.Incident.Id:N}:{transition.EventKind}:{target.NotificationChannelId:N}";
                var id=Guid.NewGuid();
                devices.TryGetValue(transition.Incident.DeviceId,out var device);
                var payload=JsonSerializer.Serialize(new
                {
                    schema="InfraControl.AlertNotification.v1",eventId=id,eventKind=transition.EventKind.ToString(),eventAt=transition.EventAt,
                    incidentId=transition.Incident.Id,alertRuleId=transition.Incident.AlertRuleId,deviceId=transition.Incident.DeviceId,siteId=device?.SiteId,deviceName=device?.Name,ipAddress=device?.IpAddress,deviceKind=device?.Kind.ToString(),
                    severity=transition.Incident.Severity.ToString(),transition.Incident.Title,transition.Incident.Description,
                    transition.Incident.OpenedAt,transition.Incident.ResolvedAt
                });
                var nextAttemptAt=DateTimeOffset.UtcNow;
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "NotificationOutbox" ("Id","AlertIncidentId","NotificationChannelId","EventKind","DedupKey","PayloadJson","State","Attempts","NextAttemptAt","CreatedAt","SentAt","LastError")
                    VALUES ({id},{transition.Incident.Id},{target.NotificationChannelId},{(int)transition.EventKind},{dedup},{payload},{(int)NotificationDeliveryState.Pending},{0},{nextAttemptAt},{nextAttemptAt},NULL,NULL)
                    ON CONFLICT ("DedupKey") DO NOTHING
                    """,ct);
            }
        }
    }
}
