using System.Text.Json;
using CompanyMonitor.InfraControl.Api.Data;
using CompanyMonitor.InfraControl.Api.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CompanyMonitor.InfraControl.Api.Services;

/// <summary>
/// Durable automation evaluator. Trigger cursors and edge states are persisted in
/// AutomationCheckpoints; AutomationRun.TriggerKey provides an idempotency barrier.
/// This lets API restarts replay unconsumed events without duplicating already
/// enqueued actions or re-running the same schedule slot.
/// </summary>
public sealed class AutomationWorker(IServiceScopeFactory scopes, ILogger<AutomationWorker> log) : BackgroundService
{
    // Inventory timestamps may legitimately arrive up to 10 minutes behind server time.
    // Keep a wider persisted overlap so events committed after a cycle query are replayed
    // on a later cycle. AutomationRun.TriggerKey is the idempotency barrier.
    static readonly TimeSpan EventCommitOverlap = TimeSpan.FromMinutes(15);
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var cycleStarted = DateTimeOffset.UtcNow;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await using var workerLease=await WorkerLease.TryAcquireAsync(db,WorkerLeaseKeys.Automation,ct);
                if(workerLease is null){try{await Task.Delay(TimeSpan.FromSeconds(30),ct);}catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}continue;}
                var rules = await db.AutomationRules.AsNoTracking().Where(x => x.Enabled).ToListAsync(ct);
                var devices = await db.Devices.AsNoTracking().Where(x => x.ArchivedAt == null).ToListAsync(ct);

                foreach (var rule in rules)
                {
                    try
                    {
                        switch (rule.TriggerKind)
                        {
                            case AutomationTriggerKind.DeviceOffline:
                            case AutomationTriggerKind.DeviceOnline:
                                await EvaluateDeviceStateRule(db, rule, devices, ct);
                                break;

                            case AutomationTriggerKind.AlertOpened:
                                await EvaluateAlertRule(db, rule, devices, cycleStarted, ct);
                                break;

                            case AutomationTriggerKind.InventoryChanged:
                                await EvaluateInventoryRule(db, rule, devices, cycleStarted, ct);
                                break;

                            case AutomationTriggerKind.MetricThreshold:
                                await EvaluateMetricRule(db, rule, devices, ct);
                                break;

                            case AutomationTriggerKind.Schedule:
                                await EvaluateScheduleRule(db, rule, devices, cycleStarted, ct);
                                break;
                        }
                        await db.SaveChangesAsync(ct);
                    }
                    catch (Exception ex)
                    {
                        log.LogError(ex, "Automation rule {RuleId} ({RuleName}) failed; checkpoint was not advanced", rule.Id, rule.Name);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogError(ex, "Automation cycle failed"); }

            try { await Task.Delay(TimeSpan.FromSeconds(30), ct); } catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
        }
    }

    async Task EvaluateDeviceStateRule(AppDbContext db, AutomationRule rule, List<Device> devices, CancellationToken ct)
    {
        var wanted = rule.TriggerKind == AutomationTriggerKind.DeviceOffline ? DeviceState.Offline : DeviceState.Online;
        foreach (var d in FilterDevices(rule.TriggerJson, devices))
        {
            var checkpointKey = $"automation:state:{rule.Id:N}:{d.Id:N}";
            var previousRaw = await ReadCheckpoint(db, checkpointKey, ct);
            var hasPrevious = Enum.TryParse<DeviceState>(previousRaw, true, out var previous);

            if (hasPrevious && d.State == wanted && previous != wanted)
            {
                var triggerKey = $"state:{d.Id:N}:{wanted}:{d.LastSeenAt.UtcDateTime.Ticks}";
                await Fire(db, rule, d, triggerKey, ct);
            }
            await WriteCheckpoint(db, checkpointKey, d.State.ToString(), ct);
        }
    }

    async Task EvaluateAlertRule(AppDbContext db, AutomationRule rule, List<Device> devices, DateTimeOffset cycleStarted, CancellationToken ct)
    {
        var cursorKey = $"automation:cursor:alert:{rule.Id:N}";
        var cursor = ParseDate(await ReadCheckpoint(db, cursorKey, ct)) ?? rule.CreatedAt;
        const int batchSize = 2000;
        var offset = 0;
        while (true)
        {
            var incidents = await db.AlertIncidents.AsNoTracking()
                .Where(x => x.OpenedAt > cursor && x.OpenedAt <= cycleStarted)
                .OrderBy(x => x.OpenedAt).ThenBy(x => x.Id)
                .Skip(offset).Take(batchSize)
                .ToListAsync(ct);
            if (incidents.Count == 0) break;

            foreach (var incident in incidents)
            {
                var d = devices.FirstOrDefault(x => x.Id == incident.DeviceId);
                if (d is not null && DeviceMatchesJson(rule.TriggerJson, d) && TriggerMatchesAlert(rule.TriggerJson, incident))
                    await Fire(db, rule, d, $"alert:{incident.Id:N}", ct);
            }
            offset += incidents.Count;
            if (incidents.Count < batchSize) break;
        }
        // Keep a bounded overlap instead of advancing to the exact query watermark. An
        // incident may commit after this SELECT while carrying an OpenedAt <= cycleStarted.
        // Re-reading the overlap is safe because Fire() is idempotent by TriggerKey.
        var nextCursor = Max(cursor, cycleStarted - EventCommitOverlap);
        await WriteCheckpoint(db, cursorKey, nextCursor.ToString("O"), ct);
    }

    async Task EvaluateInventoryRule(AppDbContext db, AutomationRule rule, List<Device> devices, DateTimeOffset cycleStarted, CancellationToken ct)
    {
        var cursorKey = $"automation:cursor:inventory:{rule.Id:N}";
        var cursor = ParseDate(await ReadCheckpoint(db, cursorKey, ct)) ?? rule.CreatedAt;
        const int batchSize = 2000;
        var offset = 0;
        var latestByDevice = new Dictionary<Guid, InventoryChange>();
        while (true)
        {
            var changes = await db.InventoryChanges.AsNoTracking()
                .Where(x => x.DetectedAt > cursor && x.DetectedAt <= cycleStarted)
                .OrderBy(x => x.DetectedAt).ThenBy(x => x.Id)
                .Skip(offset).Take(batchSize)
                .ToListAsync(ct);
            if (changes.Count == 0) break;
            foreach (var change in changes) latestByDevice[change.DeviceId] = change;
            offset += changes.Count;
            if (changes.Count < batchSize) break;
        }

        foreach (var (deviceId, latest) in latestByDevice)
        {
            var d = devices.FirstOrDefault(x => x.Id == deviceId);
            if (d is null || !DeviceMatchesJson(rule.TriggerJson, d)) continue;
            await Fire(db, rule, d, $"inventory:{d.Id:N}:{latest.Id}", ct);
        }
        // Snapshot timestamps are accepted up to 10 minutes behind server time, so a
        // just-committed InventoryChange can legitimately fall behind cycleStarted.
        var nextCursor = Max(cursor, cycleStarted - EventCommitOverlap);
        await WriteCheckpoint(db, cursorKey, nextCursor.ToString("O"), ct);
    }

    async Task EvaluateMetricRule(AppDbContext db, AutomationRule rule, List<Device> devices, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(rule.TriggerJson);
        var root = doc.RootElement;
        var key = root.TryGetProperty("metricKey", out var mk) ? mk.GetString() : null;
        var op = root.TryGetProperty("operator", out var oo) ? oo.GetString() : ">";
        var threshold = root.TryGetProperty("threshold", out var th) && th.TryGetDouble(out var tv) ? tv : 0;
        if (string.IsNullOrWhiteSpace(key)) return;

        var candidates = devices.Where(d => DeviceMatches(root, d)).ToList();
        var from = DateTimeOffset.UtcNow.AddMinutes(-10);
        foreach (var deviceBatch in candidates.Chunk(64))
        {
            var ids = deviceBatch.Select(x => x.Id).ToArray();
            var raw = await db.MetricSamples.AsNoTracking()
                .Where(x => ids.Contains(x.DeviceId) && x.Key == key && x.CapturedAt > from)
                .OrderByDescending(x => x.CapturedAt)
                .ToListAsync(ct);
            var latest = raw.GroupBy(x => x.DeviceId).Select(g => g.First()).ToDictionary(x => x.DeviceId);

            foreach (var d in deviceBatch)
            {
                if (!latest.TryGetValue(d.Id, out var m)) continue;
                var breached = Threshold(m.Value, op, threshold);
                var checkpointKey = $"automation:metric:{rule.Id:N}:{d.Id:N}";
                var previousRaw = await ReadCheckpoint(db, checkpointKey, ct);
                var hasPrevious = bool.TryParse(previousRaw, out var previous);

                // New rules should react to a breach observed after rule creation. Existing
                // rules retain their persisted edge state across process restarts.
                if (breached && ((!hasPrevious && m.CapturedAt >= rule.CreatedAt) || (hasPrevious && !previous)))
                    await Fire(db, rule, d, $"metric:{d.Id:N}:{m.Id}", ct);

                await WriteCheckpoint(db, checkpointKey, breached.ToString(), ct);
            }
        }
    }

    async Task EvaluateScheduleRule(AppDbContext db, AutomationRule rule, List<Device> devices, DateTimeOffset cycleStarted, CancellationToken ct)
    {
        if (!TryGetScheduleSlot(rule.TriggerJson, cycleStarted, out var slot)) return;
        var checkpointKey = $"automation:schedule:{rule.Id:N}";
        var previousSlot = await ReadCheckpoint(db, checkpointKey, ct);
        if (string.Equals(previousSlot, slot, StringComparison.Ordinal)) return;

        foreach (var d in FilterDevices(rule.TriggerJson, devices).Where(x => x.Managed || x.RelayId != null))
            await Fire(db, rule, d, $"schedule:{slot}:{d.Id:N}", ct);

        await WriteCheckpoint(db, checkpointKey, slot, ct);
    }

    static bool TriggerMatchesAlert(string json, AlertIncident incident)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("severity", out var s) && Enum.TryParse<AlertSeverity>(s.GetString(), true, out var severity) && incident.Severity != severity) return false;
            if (root.TryGetProperty("alertRuleId", out var r) && Guid.TryParse(r.GetString(), out var ruleId) && incident.AlertRuleId != ruleId) return false;
            return true;
        }
        catch { return false; }
    }

    static IEnumerable<Device> FilterDevices(string json, IEnumerable<Device> devices)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return devices.Where(d => DeviceMatches(doc.RootElement, d)).ToList();
        }
        catch { return []; }
    }

    static bool DeviceMatchesJson(string json, Device d)
    {
        try { using var doc = JsonDocument.Parse(json); return DeviceMatches(doc.RootElement, d); }
        catch { return false; }
    }

    static bool DeviceMatches(JsonElement root, Device d)
    {
        if (d.State == DeviceState.Maintenance) return false;
        if (root.TryGetProperty("deviceKind", out var kind) && Enum.TryParse<DeviceKind>(kind.GetString(), true, out var k) && d.Kind != k) return false;
        if (root.TryGetProperty("deviceId", out var id) && Guid.TryParse(id.GetString(), out var deviceId) && d.Id != deviceId) return false;
        if (root.TryGetProperty("siteId", out var site) && Guid.TryParse(site.GetString(), out var siteId) && d.SiteId != siteId) return false;
        return true;
    }

    static bool TryGetScheduleSlot(string json, DateTimeOffset utcNow, out string slot)
    {
        slot = "";
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var hour = root.TryGetProperty("hour", out var h) && h.TryGetInt32(out var hv) ? hv : 0;
            var minute = root.TryGetProperty("minute", out var m) && m.TryGetInt32(out var mv) ? mv : 0;
            if (hour is < 0 or > 23 || minute is < 0 or > 59) return false;
            var zone = root.TryGetProperty("timeZone", out var z) ? z.GetString() : "UTC";
            TimeZoneInfo tz;
            try { tz = TimeZoneInfo.FindSystemTimeZoneById(zone ?? "UTC"); } catch { return false; }
            var local = TimeZoneInfo.ConvertTime(utcNow, tz);
            var dayAllowed = !root.TryGetProperty("days", out var days) || days.ValueKind != JsonValueKind.Array || days.EnumerateArray().Any(x => x.TryGetInt32(out var d) && d == (int)local.DayOfWeek);
            if (!dayAllowed || local.Hour != hour || local.Minute != minute) return false;
            slot = $"{local:yyyyMMddHHmm}:{tz.Id}";
            return true;
        }
        catch (JsonException) { return false; }
    }

    static bool Threshold(double v, string? op, double t) => op switch
    {
        "<" => v < t, "<=" => v <= t, ">=" => v >= t, "==" => Math.Abs(v - t) < 0.0001,
        "!=" => Math.Abs(v - t) >= 0.0001, _ => v > t
    };

    async Task Fire(AppDbContext db, AutomationRule rule, Device d, string triggerKey, CancellationToken ct)
    {
        if (await db.AutomationRuns.AsNoTracking().AnyAsync(x => x.AutomationRuleId == rule.Id && x.TriggerKey == triggerKey, ct)) return;

        var run = new AutomationRun { AutomationRuleId = rule.Id, DeviceId = d.Id, TriggerKey = triggerKey };
        db.AutomationRuns.Add(run);
        try
        {
            using var doc = JsonDocument.Parse(rule.ActionsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidOperationException("ActionsJson must be an array");
            var commandIds = new List<Guid>();
            foreach (var action in doc.RootElement.EnumerateArray())
            {
                var type = action.TryGetProperty("type", out var t) ? t.GetString() : null;
                if (!CommandCatalog.TryGetTarget(type, out var target)) throw new InvalidOperationException($"Unsupported automation action: {type}");
                if (target == CommandTarget.Agent && (string.IsNullOrWhiteSpace(d.AgentId) || !d.Managed)) throw new InvalidOperationException($"{d.Name}: Agent is not available for {type}");
                if (target == CommandTarget.Relay && d.RelayId is null) throw new InvalidOperationException($"{d.Name}: Relay is not assigned for {type}");
                if (type!.Equals("WakeOnLan", StringComparison.OrdinalIgnoreCase) && (!d.WakeOnLanEnabled || string.IsNullOrWhiteSpace(d.MacAddress)))
                    throw new InvalidOperationException($"{d.Name}: Wake-on-LAN is not configured");

                var actionArgs = action.TryGetProperty("args", out var a) ? a : default;
                var commandError = CommandCatalog.ValidateArguments(type, actionArgs);
                if (commandError is not null) throw new InvalidOperationException(commandError);
                var args = actionArgs.ValueKind == JsonValueKind.Object ? CommandCatalog.ParseArguments(actionArgs) : new Dictionary<string, object?>();
                if (target == CommandTarget.Relay) CommandCatalog.EnrichRelayArguments(d, args);
                var command = new RemoteCommand
                {
                    DeviceId = d.Id, RelayId = d.RelayId, Target = target, Type = type,
                    ArgumentsJson = JsonSerializer.Serialize(args), RequestedBy = $"automation:{rule.Name}"
                };
                db.RemoteCommands.Add(command);
                commandIds.Add(command.Id);
            }
            run.Status = "Enqueued";
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.LogJson = JsonSerializer.Serialize(new { commandIds });
        }
        catch (Exception ex)
        {
            run.Status = "Failed";
            run.FinishedAt = DateTimeOffset.UtcNow;
            run.LogJson = JsonSerializer.Serialize(new[] { ex.Message });
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // Another API replica already processed this exact trigger. The transaction
            // is rolled back by EF, so none of this duplicate run's commands are kept.
            db.ChangeTracker.Clear();
            log.LogDebug("Automation trigger {TriggerKey} for rule {RuleId} was already processed", triggerKey, rule.Id);
        }
    }

    static bool IsUniqueViolation(DbUpdateException ex)
    {
        for (Exception? current = ex; current is not null; current = current.InnerException)
            if (current is PostgresException p && p.SqlState == PostgresErrorCodes.UniqueViolation) return true;
        return false;
    }

    static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a >= b ? a : b;

    static DateTimeOffset? ParseDate(string? value) => DateTimeOffset.TryParse(value, null, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed) ? parsed : null;

    static async Task<string?> ReadCheckpoint(AppDbContext db, string key, CancellationToken ct) =>
        await db.AutomationCheckpoints.AsNoTracking().Where(x => x.Key == key).Select(x => x.ValueJson).FirstOrDefaultAsync(ct);

    static async Task WriteCheckpoint(AppDbContext db, string key, string value, CancellationToken ct)
    {
        var row = await db.AutomationCheckpoints.FirstOrDefaultAsync(x => x.Key == key, ct);
        if (row is null) db.AutomationCheckpoints.Add(new AutomationCheckpoint { Key = key, ValueJson = value, UpdatedAt = DateTimeOffset.UtcNow });
        else { row.ValueJson = value; row.UpdatedAt = DateTimeOffset.UtcNow; }
    }
}
