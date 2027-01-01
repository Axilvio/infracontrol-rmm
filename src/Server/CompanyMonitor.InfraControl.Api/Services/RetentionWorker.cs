using CompanyMonitor.InfraControl.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace CompanyMonitor.InfraControl.Api.Services;

public sealed class RetentionWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<RetentionWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await using var workerLease=await WorkerLease.TryAcquireAsync(db,WorkerLeaseKeys.Retention,ct);
                if(workerLease is null){try{await Task.Delay(TimeSpan.FromHours(6),ct);}catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}continue;}
                var now = DateTimeOffset.UtcNow;

                await db.MetricSamples.Where(x => x.CapturedAt < now.AddDays(-Days("MetricsDays", 30, 1, 3650))).ExecuteDeleteAsync(ct);
                await db.DeviceSnapshots.Where(x => x.CapturedAt < now.AddDays(-Days("SnapshotsDays", 180, 1, 3650))).ExecuteDeleteAsync(ct);
                await db.InventoryChanges.Where(x => x.DetectedAt < now.AddDays(-Days("InventoryChangesDays", 365, 1, 3650))).ExecuteDeleteAsync(ct);
                await db.NetworkLinks.Where(x => x.LastSeenAt < now.AddDays(-Days("NetworkLinksDays", 7, 1, 365))).ExecuteDeleteAsync(ct);
                await db.RemoteCommands.Where(x => x.CompletedAt != null && x.CompletedAt < now.AddDays(-Days("CommandsDays", 180, 1, 3650))).ExecuteDeleteAsync(ct);
                await db.AutomationRuns.Where(x => x.FinishedAt != null && x.FinishedAt < now.AddDays(-Days("AutomationRunsDays", 180, 1, 3650))).ExecuteDeleteAsync(ct);
                await db.AlertIncidents.Where(x => x.ResolvedAt != null && x.ResolvedAt < now.AddDays(-Days("ResolvedAlertsDays", 365, 1, 3650))).ExecuteDeleteAsync(ct);
                await db.AuditEntries.Where(x => x.At < now.AddDays(-Days("AuditDays", 365, 30, 3650))).ExecuteDeleteAsync(ct);
                await db.AutomationCheckpoints.Where(x => x.UpdatedAt < now.AddDays(-Days("OrphanCheckpointsDays", 30, 7, 3650))).ExecuteDeleteAsync(ct);
                await db.NotificationOutbox.Where(x => x.State != CompanyMonitor.InfraControl.Api.Models.NotificationDeliveryState.Pending && x.CreatedAt < now.AddDays(-Days("NotificationDeliveriesDays", 90, 7, 3650))).ExecuteDeleteAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogError(ex, "Retention failed"); }

            try { await Task.Delay(TimeSpan.FromHours(6), ct); } catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
        }
    }

    int Days(string key, int fallback, int min, int max) =>
        Math.Clamp(configuration.GetValue<int?>($"Retention:{key}") ?? fallback, min, max);
}
