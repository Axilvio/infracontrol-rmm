from pathlib import Path
import sys
root=Path(__file__).resolve().parents[1]
errors=[]
def text(rel): return (root/rel).read_text(encoding='utf-8')
def need(rel,needle,msg):
    if needle not in text(rel): errors.append(msg)
def before(rel,a,b,msg):
    s=text(rel);ia=s.find(a);ib=s.find(b)
    if ia<0 or ib<0 or ia>=ib: errors.append(msg)

entities='src/Server/CompanyMonitor.InfraControl.Api/Models/Entities.cs'
db='src/Server/CompanyMonitor.InfraControl.Api/Data/AppDbContext.cs'
server='src/Server/CompanyMonitor.InfraControl.Api/Program.cs'
alert='src/Server/CompanyMonitor.InfraControl.Api/Services/AlertWorker.cs'
outbox='src/Server/CompanyMonitor.InfraControl.Api/Services/AlertNotificationOutbox.cs'
worker='src/Server/CompanyMonitor.InfraControl.Api/Services/NotificationWorker.cs'
protector='src/Server/CompanyMonitor.InfraControl.Api/Services/NotificationSecretProtector.cs'
network='src/Server/CompanyMonitor.InfraControl.Api/Services/NotificationNetworkPolicy.cs'
migrator='src/Server/CompanyMonitor.InfraControl.Api/Services/SchemaMigrator.cs'

for rel in [entities,db,server,alert,outbox,worker,protector,network,migrator,'src/Web/src/pages/Notifications.tsx']:
    if not (root/rel).exists(): errors.append('missing '+rel)
need(migrator,'20260820_015_NotificationOutbox_0_5_9','notification schema migration 015 missing')
need(db,'HasIndex(x => x.DedupKey).IsUnique()','notification outbox must have unique dedup key')
need(entities,'[JsonIgnore] public string SecretConfigEncrypted','notification channel encrypted config must never serialize through API entities')
need(protector,'new AesGcm(key,16)','notification credentials must use authenticated AES-GCM encryption')
need(protector,'decoded.Length!=32','notification master key must be exactly 32 bytes')
need(server,'RequireAuthorization("Administrator")','notification management must remain administrator-only')
need(server,'/notification-channels/{id:guid}/test','notification channel test endpoint missing')
need(server,'/alert-rules/{id:guid}/notifications','alert rule notification binding endpoint missing')
need(server,'/notifications/deliveries/{id:guid}/retry','dead-letter retry endpoint missing')
need(outbox,'db.ChangeTracker.Entries<AlertIncident>()','outbox must derive from tracked incident transitions')
need(outbox,'NotificationEventKind.AlertOpened','alert-open notification event missing')
need(outbox,'NotificationEventKind.AlertResolved','alert-resolved notification event missing')
before(alert,'AlertNotificationOutbox.EnqueueTrackedAsync(db,ct);','await db.SaveChangesAsync(ct);','alert/outbox intent must be persisted in the same SaveChanges unit')
need(worker,'WorkerLeaseKeys.Notifications','notification delivery must be singleton across API replicas')
need(worker,'row.Attempts>=8','notification retry policy must terminate in dead-letter state')
need(worker,'NotificationDeliveryState.DeadLetter','notification dead-letter state missing')
need(network,'AllowAutoRedirect=false','webhook sender must disable redirects to prevent redirect-based SSRF')
need(network,'Dns.GetHostAddressesAsync','notification transport must validate resolved target IPs')
need(network,'Notification target resolves only to blocked local/private addresses','notification transport must block local/private targets by default')
need(server,'notificationKeyConfigured','system diagnostics must expose notification encryption readiness')
need('docker-compose.yml','Notifications__MasterKey','notification master key must be passable into API container')
need('src/Web/src/App.tsx',"['/notifications',t('Уведомления','Notifications')]",'administrator navigation must expose notifications page')
need('src/Web/src/pages/Notifications.tsx','Маршрутизация оповещений','notification Web UI must configure rule/channel bindings')
need('src/Web/src/pages/Notifications.tsx','DeadLetter','notification Web UI must surface failed deliveries')


need('src/Server/CompanyMonitor.InfraControl.Api/Services/NotificationSender.cs','Uri.UriSchemeHttps','notification sender must revalidate HTTPS target at delivery time')
need('src/Server/CompanyMonitor.InfraControl.Api/Services/NotificationSender.cs','X-InfraControl-Signature','webhook HMAC signature header missing')
need('src/Server/CompanyMonitor.InfraControl.Api/Services/NotificationSender.cs','HMACSHA256','webhook HMAC-SHA256 signing missing')
need(protector,'NOTIFICATION_PREVIOUS_MASTER_KEY','notification protector must support previous key during rotation')
need(server,'/notification-channels/rekey','notification credential rekey endpoint missing')
need(worker,'lease is not null&&protector.IsConfigured','worker must leave pending deliveries untouched when encryption key is unavailable')
need('docker-compose.yml','Notifications__AllowPrivateWebhookTargets','private webhook target policy must be explicit in container configuration')
need('.env.example','ALLOW_PRIVATE_NOTIFICATION_TARGETS=false','private webhook target policy must default to false')
need('src/Web/src/pages/Notifications.tsx','channelKey','notification bindings must react to actual channel identity changes')

need(network,'IsIPv4MappedToIPv6','webhook SSRF policy must normalize IPv4-mapped IPv6 addresses')
need('src/Server/CompanyMonitor.InfraControl.Api/Services/NotificationChannelValidator.cs','Proxy-Authorization','webhook custom headers must block proxy/hop-by-hop sensitive headers')
need('src/Server/CompanyMonitor.InfraControl.Api/Services/NotificationChannelValidator.cs','Transfer-Encoding','webhook custom headers must block transfer framing overrides')

need(protector,'NOTIFICATION_PREVIOUS_MASTER_KEY requires NOTIFICATION_MASTER_KEY','previous notification key without current key must fail fast')
need('src/Server/CompanyMonitor.InfraControl.Api/Services/NotificationChannelValidator.cs','hmacSecret must be at least 16 characters','configured webhook HMAC secret must have a minimum length')

need('src/Web/src/pages/Notifications.tsx',"setRuleId(current=>current||(r[0]?.id??''))",'notification polling must not reset the operator-selected alert rule')
need('src/Web/src/pages/Notifications.tsx',"const body=editId?{name,kind,config}:{name,kind,enabled:true,config}",'credential replacement must preserve the existing channel enabled state')

need(outbox,'CurrentTransaction is null','notification outbox must require an explicit transaction')
need(outbox,'ON CONFLICT ("DedupKey") DO NOTHING','notification outbox duplicate races must not abort incident transactions')
need(alert,'BeginTransactionAsync(ct)','AlertWorker must wrap incident transitions and outbox writes in one explicit transaction')

need(migrator,'IX_AlertNotificationBindings_AlertRuleId_NotificationChannelId','schema validation must require notification binding uniqueness index')
need('src/Server/CompanyMonitor.InfraControl.Api/Services/NotificationChannelValidator.cs','Content-Type','webhook custom headers must not override JSON content type')

need(outbox,'{nextAttemptAt},{nextAttemptAt},NULL,NULL','outbox raw SQL must use typed SQL NULL literals for nullable delivery fields')

if errors:
    print('\n'.join(errors));sys.exit(1)
print('Notification protocol checks PASS')
