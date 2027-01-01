using CompanyMonitor.InfraControl.Api.Data;
using CompanyMonitor.InfraControl.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CompanyMonitor.InfraControl.Api.Services;

/// <summary>
/// Atomically claims queued commands one-by-one. The conditional ExecuteUpdate is the
/// compare-and-swap gate: concurrent Agent/Relay polls may inspect the same candidates,
/// but only one caller can transition a particular row from Queued to Dispatched.
/// A fresh dispatch token is minted for every lease so a late result from an older
/// delivery attempt cannot complete a command that has already been recovered/reissued.
/// </summary>
public static class CommandLeaseService
{
    public static Task<List<RemoteCommand>> LeaseAgentAsync(AppDbContext db, Guid deviceId, int limit, CancellationToken ct) =>
        LeaseAsync(db, CommandTarget.Agent, deviceId, null, Math.Clamp(limit, 1, 100), ct);

    public static Task<List<RemoteCommand>> LeaseRelayAsync(AppDbContext db, Guid relayId, int limit, CancellationToken ct) =>
        LeaseAsync(db, CommandTarget.Relay, null, relayId, Math.Clamp(limit, 1, 200), ct);

    static async Task<List<RemoteCommand>> LeaseAsync(AppDbContext db, CommandTarget target, Guid? deviceId, Guid? relayId, int limit, CancellationToken ct)
    {
        // Look ahead to reduce starvation if several pollers race over the same front rows.
        var candidateIds = await db.RemoteCommands.AsNoTracking()
            .Where(x => x.Target == target && x.State == CommandState.Queued &&
                        (!deviceId.HasValue || x.DeviceId == deviceId.Value) &&
                        (!relayId.HasValue || x.RelayId == relayId.Value))
            .OrderBy(x => x.CreatedAt)
            .Select(x => x.Id)
            .Take(limit * 4)
            .ToListAsync(ct);

        if (candidateIds.Count == 0) return [];

        var claimed = new List<Guid>(limit);
        var now = DateTimeOffset.UtcNow;
        foreach (var id in candidateIds)
        {
            if (claimed.Count >= limit) break;
            var token = Guid.NewGuid().ToString("N");
            var updated = await db.RemoteCommands
                .Where(x => x.Id == id && x.State == CommandState.Queued && x.Target == target &&
                            (!deviceId.HasValue || x.DeviceId == deviceId.Value) &&
                            (!relayId.HasValue || x.RelayId == relayId.Value))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.State, CommandState.Dispatched)
                    .SetProperty(x => x.DispatchedAt, now)
                    .SetProperty(x => x.DispatchAttempts, x => x.DispatchAttempts + 1)
                    .SetProperty(x => x.DispatchToken, token), ct);
            if (updated == 1) claimed.Add(id);
        }

        if (claimed.Count == 0) return [];
        return await db.RemoteCommands.AsNoTracking()
            .Where(x => claimed.Contains(x.Id))
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(ct);
    }

    public static bool MatchesDispatch(RemoteCommand command, string? token) =>
        !string.IsNullOrWhiteSpace(command.DispatchToken) &&
        !string.IsNullOrWhiteSpace(token) &&
        string.Equals(command.DispatchToken, token, StringComparison.Ordinal);
}
