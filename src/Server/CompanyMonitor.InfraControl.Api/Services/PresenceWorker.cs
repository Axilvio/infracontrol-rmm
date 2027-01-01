using CompanyMonitor.InfraControl.Api.Data;
using CompanyMonitor.InfraControl.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CompanyMonitor.InfraControl.Api.Services;

public sealed class PresenceWorker(IServiceScopeFactory scopes, ILogger<PresenceWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await using var workerLease=await WorkerLease.TryAcquireAsync(db,WorkerLeaseKeys.Presence,stoppingToken);
                if(workerLease is null){try{await Task.Delay(TimeSpan.FromSeconds(30),stoppingToken);}catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}continue;}
                var now = DateTimeOffset.UtcNow;
                var devices = await db.Devices.Where(x => x.ArchivedAt == null).ToListAsync(stoppingToken);
                var active = await db.AlertIncidents.AsNoTracking()
                    .Where(x => x.ResolvedAt == null)
                    .Select(x => new { x.DeviceId, x.Severity })
                    .ToListAsync(stoppingToken);
                var severities = active.GroupBy(x => x.DeviceId)
                    .ToDictionary(g => g.Key, g => g.Max(x => x.Severity));

                foreach (var d in devices)
                {
                    if (d.State == DeviceState.Maintenance)
                    {
                        // Null means an explicitly indefinite maintenance window. Timed
                        // maintenance is released automatically so forgotten windows do
                        // not suppress monitoring forever.
                        if (!d.MaintenanceUntil.HasValue || d.MaintenanceUntil.Value > now) continue;
                        var expiredUntil = d.MaintenanceUntil;
                        var expiredReason = d.MaintenanceReason;
                        var expiredBy = d.MaintenanceBy;
                        d.State = DeviceState.Unknown;
                        d.MaintenanceStartedAt = null;
                        d.MaintenanceUntil = null;
                        d.MaintenanceReason = null;
                        d.MaintenanceBy = null;
                        db.AuditEntries.Add(new AuditEntry
                        {
                            Actor = "system", Action = "device.maintenance-expired", TargetType = "Device", TargetId = d.Id.ToString(),
                            DataJson = System.Text.Json.JsonSerializer.Serialize(new { d.Name, maintenanceUntil = expiredUntil, reason = expiredReason, startedBy = expiredBy })
                        });
                    }
                    else if (d.MaintenanceStartedAt.HasValue || d.MaintenanceUntil.HasValue || d.MaintenanceReason is not null || d.MaintenanceBy is not null)
                    {
                        // Repair stale metadata if an older/manual update already moved
                        // the state out of Maintenance.
                        d.MaintenanceStartedAt = null;
                        d.MaintenanceUntil = null;
                        d.MaintenanceReason = null;
                        d.MaintenanceBy = null;
                    }
                    var age = now - d.LastSeenAt;
                    var agentManaged = d.Managed && !string.IsNullOrWhiteSpace(d.AgentId);
                    var relayObserved = d.RelayId.HasValue;
                    var warningAfter = agentManaged ? TimeSpan.FromSeconds(90) : relayObserved ? TimeSpan.FromSeconds(75) : TimeSpan.FromMinutes(11);
                    var offlineAfter = agentManaged ? TimeSpan.FromMinutes(3) : relayObserved ? TimeSpan.FromMinutes(2) : TimeSpan.FromMinutes(15);

                    if (age > offlineAfter) d.State = DeviceState.Offline;
                    else if (severities.TryGetValue(d.Id, out var severity) && severity == AlertSeverity.Critical) d.State = DeviceState.Critical;
                    else if (age > warningAfter || (severities.TryGetValue(d.Id, out severity) && severity == AlertSeverity.Warning)) d.State = DeviceState.Warning;
                    else d.State = DeviceState.Online;
                }
                await db.SaveChangesAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogError(ex, "Presence cycle failed"); }
            try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}
