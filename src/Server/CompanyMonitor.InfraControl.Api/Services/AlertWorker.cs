using CompanyMonitor.InfraControl.Api.Data;
using CompanyMonitor.InfraControl.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CompanyMonitor.InfraControl.Api.Services;

public sealed class AlertWorker(IServiceScopeFactory scopes, ILogger<AlertWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await using var workerLease=await WorkerLease.TryAcquireAsync(db,WorkerLeaseKeys.Alerts,ct);
                if(workerLease is null){try{await Task.Delay(TimeSpan.FromSeconds(30),ct);}catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}continue;}
                var now = DateTimeOffset.UtcNow;
                var rules = await db.AlertRules.AsNoTracking().Where(x => x.Enabled).ToListAsync(ct);
                var devices = await db.Devices.AsNoTracking().Where(x => x.ArchivedAt == null).ToListAsync(ct);
                var openIncidents = await db.AlertIncidents.Where(x => x.ResolvedAt == null).ToListAsync(ct);
                var enabledRuleIds = rules.Select(x => x.Id).ToHashSet();

                // Disabled/deleted rules must not leave permanent active incidents behind.
                foreach (var orphan in openIncidents.Where(x => !enabledRuleIds.Contains(x.AlertRuleId)))
                    orphan.ResolvedAt = now;

                foreach (var rule in rules)
                {
                    // Maintenance is an explicit suppression state: do not open threshold/offline
                    // incidents while planned work is in progress, and resolve an existing one.
                    var eligible = devices.Where(x => x.State != DeviceState.Maintenance && (rule.SiteId == null || x.SiteId == rule.SiteId) && (rule.DeviceKind == null || x.Kind == rule.DeviceKind)).ToList();
                    var eligibleIds = eligible.Select(x => x.Id).ToHashSet();
                    var openForRule = openIncidents.Where(x => x.AlertRuleId == rule.Id && x.ResolvedAt == null).ToDictionary(x => x.DeviceId);

                    foreach (var stale in openForRule.Values.Where(x => !eligibleIds.Contains(x.DeviceId)))
                        stale.ResolvedAt = now;

                    if (rule.MetricKey.Equals("OfflineSeconds", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var device in eligible)
                        {
                            var current = (now - device.LastSeenAt).TotalSeconds;
                            Apply(rule, device, current, Compare(current, rule.Operator, rule.Threshold), openForRule, db, now);
                        }
                        continue;
                    }

                    if (eligible.Count == 0) continue;
                    var duration = TimeSpan.FromSeconds(Math.Max(0, rule.DurationSeconds));
                    var since = now - duration;
                    var queryFrom = rule.DurationSeconds <= 0 ? now.AddMinutes(-10) : since.AddMinutes(-2);
                    var eligibleById = eligible.ToDictionary(x => x.Id);
                    var ids = eligibleById.Keys.ToArray();
                    // Do not globally Take(N) metric rows here: with long duration windows that can
                    // silently omit later devices and produce false alert resolutions. Evaluate in
                    // bounded device batches instead, keeping memory bounded without truncating data.
                    foreach (var idBatch in ids.Chunk(16))
                    {
                        var batchIds = idBatch.ToArray();
                        var samples = await db.MetricSamples.AsNoTracking()
                            .Where(x => batchIds.Contains(x.DeviceId) && x.Key == rule.MetricKey && x.CapturedAt >= queryFrom)
                            .OrderBy(x => x.CapturedAt)
                            .ToListAsync(ct);
                        var byDevice = samples.GroupBy(x => x.DeviceId).ToDictionary(g => g.Key, g => g.ToList());

                        foreach (var deviceId in batchIds)
                        {
                            var device = eligibleById[deviceId];
                            if (!byDevice.TryGetValue(device.Id, out var series) || series.Count == 0)
                            {
                                Apply(rule, device, 0, false, openForRule, db, now);
                                continue;
                            }
                            var latest = series[^1];
                            if (latest.CapturedAt < now.AddMinutes(-5))
                            {
                                // A stale threshold sample must not keep a threshold incident open.
                                // Device/offline monitoring is responsible for missing telemetry.
                                Apply(rule, device, latest.Value, false, openForRule, db, now);
                                continue;
                            }
                            var current = latest.Value;
                            bool breached;
                            if (rule.DurationSeconds <= 0)
                            {
                                breached = Compare(current, rule.Operator, rule.Threshold);
                            }
                            else
                            {
                                var window = series.Where(x => x.CapturedAt >= since).ToList();
                                var hasCoverageAtStart = series.Any(x => x.CapturedAt <= since);
                                breached = hasCoverageAtStart && window.Count > 0 && window.All(x => Compare(x.Value, rule.Operator, rule.Threshold));
                            }
                            Apply(rule, device, current, breached, openForRule, db, now);
                        }
                    }
                }

                await using(var tx=await db.Database.BeginTransactionAsync(ct))
                {
                    await AlertNotificationOutbox.EnqueueTrackedAsync(db,ct);
                    await db.SaveChangesAsync(ct);
                    await tx.CommitAsync(ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (DbUpdateException ex) { log.LogError(ex, "Alert persistence failed"); }
            catch (Exception ex) { log.LogError(ex, "Alert evaluation failed"); }
            try { await Task.Delay(TimeSpan.FromSeconds(30), ct); } catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
        }
    }

    static void Apply(AlertRule rule, Device device, double current, bool breached, IReadOnlyDictionary<Guid, AlertIncident> openForRule, AppDbContext db, DateTimeOffset now)
    {
        openForRule.TryGetValue(device.Id, out var open);
        if (breached && open is null)
        {
            db.AlertIncidents.Add(new AlertIncident
            {
                AlertRuleId = rule.Id,
                DeviceId = device.Id,
                Severity = rule.Severity,
                Title = $"{device.Name}: {rule.Name}",
                Description = $"{rule.MetricKey}={current:0.##}; порог {rule.Operator} {rule.Threshold}; duration={rule.DurationSeconds}s"
            });
        }
        else if (!breached && open is not null)
        {
            open.ResolvedAt = now;
        }
        else if (breached && open is not null && open.Severity != rule.Severity)
        {
            open.Severity = rule.Severity;
        }
    }

    static bool Compare(double v, CompareOperator op, double t) => op switch
    {
        CompareOperator.GreaterThan => v > t,
        CompareOperator.GreaterOrEqual => v >= t,
        CompareOperator.LessThan => v < t,
        CompareOperator.LessOrEqual => v <= t,
        CompareOperator.Equal => Math.Abs(v - t) < 0.0001,
        CompareOperator.NotEqual => Math.Abs(v - t) >= 0.0001,
        _ => false
    };
}
