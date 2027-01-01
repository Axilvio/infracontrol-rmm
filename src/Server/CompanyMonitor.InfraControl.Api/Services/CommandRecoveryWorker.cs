using CompanyMonitor.InfraControl.Api.Data;
using CompanyMonitor.InfraControl.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CompanyMonitor.InfraControl.Api.Services;

public sealed class CommandRecoveryWorker(IServiceScopeFactory scopes,ILogger<CommandRecoveryWorker> log):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while(!ct.IsCancellationRequested)
        {
            try
            {
                await using var scope=scopes.CreateAsyncScope();
                var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await using var workerLease=await WorkerLease.TryAcquireAsync(db,WorkerLeaseKeys.CommandRecovery,ct);
                if(workerLease is null){try{await Task.Delay(TimeSpan.FromSeconds(30),ct);}catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}continue;}
                var now=DateTimeOffset.UtcNow;
                var candidates=await db.RemoteCommands.AsNoTracking()
                    .Where(x=>(x.State==CommandState.Dispatched||x.State==CommandState.Running)&&x.CompletedAt==null&&x.DispatchedAt<now.AddMinutes(-3))
                    .OrderBy(x=>x.DispatchedAt).Take(500)
                    .Select(x=>new{x.Id,x.Type,x.DispatchAttempts,x.DispatchedAt,x.DispatchToken})
                    .ToListAsync(ct);

                foreach(var c in candidates)
                {
                    if(c.DispatchedAt is null||now-c.DispatchedAt.Value<CommandCatalog.RecoveryTimeout(c.Type))continue;
                    if(string.IsNullOrWhiteSpace(c.DispatchToken))continue;

                    if(CommandCatalog.IsRetrySafe(c.Type)&&c.DispatchAttempts<3)
                    {
                        await db.RemoteCommands
                            .Where(x=>x.Id==c.Id&&(x.State==CommandState.Dispatched||x.State==CommandState.Running)&&x.CompletedAt==null&&x.DispatchToken==c.DispatchToken)
                            .ExecuteUpdateAsync(setters=>setters
                                .SetProperty(x=>x.State,CommandState.Queued)
                                .SetProperty(x=>x.DispatchedAt,(DateTimeOffset?)null)
                                .SetProperty(x=>x.DispatchToken,(string?)null)
                                .SetProperty(x=>x.ResultText,"Previous delivery lease expired; command safely requeued with a new dispatch token"),ct);
                    }
                    else
                    {
                        var text=CommandCatalog.IsRetrySafe(c.Type)
                            ? "Command delivery timed out after 3 attempts"
                            : "Command result was not received; not retried because the command is not safe to execute twice";
                        await db.RemoteCommands
                            .Where(x=>x.Id==c.Id&&(x.State==CommandState.Dispatched||x.State==CommandState.Running)&&x.CompletedAt==null&&x.DispatchToken==c.DispatchToken)
                            .ExecuteUpdateAsync(setters=>setters
                                .SetProperty(x=>x.State,CommandState.Failed)
                                .SetProperty(x=>x.CompletedAt,now)
                                .SetProperty(x=>x.DispatchToken,(string?)null)
                                .SetProperty(x=>x.ResultText,text),ct);
                    }
                }
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}
            catch(Exception ex){log.LogError(ex,"Command recovery failed");}
            try{await Task.Delay(TimeSpan.FromSeconds(30),ct);}catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}
        }
    }
}
