using CompanyMonitor.InfraControl.Api.Data;
using CompanyMonitor.InfraControl.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CompanyMonitor.InfraControl.Api.Services;

public sealed class NotificationWorker(IServiceScopeFactory scopes,ILogger<NotificationWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while(!ct.IsCancellationRequested)
        {
            try
            {
                await using var scope=scopes.CreateAsyncScope();
                var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var protector=scope.ServiceProvider.GetRequiredService<NotificationSecretProtector>();
                await using var lease=await WorkerLease.TryAcquireAsync(db,WorkerLeaseKeys.Notifications,ct);
                if(lease is not null&&protector.IsConfigured)await DeliverBatch(db,scope.ServiceProvider.GetRequiredService<NotificationSender>(),ct);
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}
            catch(Exception ex){log.LogError(ex,"Notification worker cycle failed");}
            try{await Task.Delay(TimeSpan.FromSeconds(10),ct);}catch(OperationCanceledException) when(ct.IsCancellationRequested){break;}
        }
    }

    static async Task DeliverBatch(AppDbContext db,NotificationSender sender,CancellationToken ct)
    {
        var now=DateTimeOffset.UtcNow;
        var rows=await db.NotificationOutbox.Where(x=>x.State==NotificationDeliveryState.Pending&&x.NextAttemptAt<=now).OrderBy(x=>x.NextAttemptAt).ThenBy(x=>x.CreatedAt).Take(20).ToListAsync(ct);
        if(rows.Count==0)return;
        var channelIds=rows.Select(x=>x.NotificationChannelId).Distinct().ToArray();
        var channels=await db.NotificationChannels.AsNoTracking().Where(x=>channelIds.Contains(x.Id)).ToDictionaryAsync(x=>x.Id,ct);
        foreach(var row in rows)
        {
            if(!channels.TryGetValue(row.NotificationChannelId,out var channel)||!channel.Enabled)
            {
                row.State=NotificationDeliveryState.DeadLetter;row.LastError=channel is null?"Notification channel was deleted":"Notification channel is disabled";await db.SaveChangesAsync(ct);continue;
            }
            var (ok,error)=await sender.SendAsync(channel,row.Id,row.PayloadJson,ct);
            row.Attempts++;
            if(ok){row.State=NotificationDeliveryState.Sent;row.SentAt=DateTimeOffset.UtcNow;row.LastError=null;}
            else if(row.Attempts>=8){row.State=NotificationDeliveryState.DeadLetter;row.LastError=Clamp(error);}
            else{row.NextAttemptAt=DateTimeOffset.UtcNow+Backoff(row.Attempts);row.LastError=Clamp(error);}
            await db.SaveChangesAsync(ct);
        }
    }

    static TimeSpan Backoff(int attempts)=>attempts switch{<=1=>TimeSpan.FromSeconds(30),2=>TimeSpan.FromMinutes(2),3=>TimeSpan.FromMinutes(10),4=>TimeSpan.FromMinutes(30),5=>TimeSpan.FromHours(1),6=>TimeSpan.FromHours(3),_=>TimeSpan.FromHours(6)};
    static string? Clamp(string? value)=>string.IsNullOrWhiteSpace(value)?null:value.Length<=2000?value:value[..2000];
}
