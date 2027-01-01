#!/usr/bin/env python3
from pathlib import Path
import re, sys

root=Path(__file__).resolve().parents[1]
errors=[]
def text(rel): return (root/rel).read_text(encoding='utf-8')
def need(rel,needle,msg):
    if needle not in text(rel): errors.append(msg)
def before(rel,a,b,msg):
    s=text(rel);ia=s.find(a);ib=s.find(b)
    if ia<0 or ib<0 or ia>=ib: errors.append(msg)

catalog=text('src/Server/CompanyMonitor.InfraControl.Api/Services/CommandCatalog.cs')
m=re.search(r'"updateagent"\s+or\s+"updaterelay"\s*=>\s*TimeSpan\.FromHours\((\d+)\)',catalog)
if not m or int(m.group(1))<3: errors.append('Managed update recovery must be at least 3 hours')
m=re.search(r'"installpackage"\s*=>\s*TimeSpan\.FromMinutes\((\d+)\)',catalog)
if not m or int(m.group(1))<125: errors.append('InstallPackage recovery must exceed the 2-hour local execution limit')

agent='src/Agent/CompanyMonitor.InfraControl.Agent/Services/AgentWorker.cs'
relay='src/Relay/CompanyMonitor.InfraControl.Relay/Program.cs'
server='src/Server/CompanyMonitor.InfraControl.Api/Program.cs'

# The restarted process must publish its real version before sending the final result.
before(agent,'await Heartbeat(ct);','await ConfirmPendingUpdate(ct);','Agent must heartbeat before final pending-update confirmation')
before(relay,'new RelayHeartbeatDto(CurrentVersion(),CurrentPlatform(),Capabilities())','await ConfirmPendingUpdate(ct);','Relay must heartbeat its running version before final update confirmation')

# Pending staged updates keep their command lease alive until updater stability status exists.
need(agent,'commands/{pending.CommandId}/heartbeat','Agent pending update must refresh its server lease')
need(relay,'commands/{pending.CommandId}/heartbeat','Relay pending update must refresh its server lease')
need(agent,'TimeSpan.FromHours(2)','Agent local apply-status window must remain explicitly bounded')
need(relay,'TimeSpan.FromHours(2)','Relay local apply-status window must remain explicitly bounded')

# Server-side success confirmation must depend on the version from heartbeat, not only client result text.
need(server,'CommandTargetVersionMatches(active.ArgumentsJson,d.AgentVersion)','Agent update success is not version-confirmed by the server')
need(server,'CommandTargetVersionMatches(active.ArgumentsJson,r.Version)','Relay update success is not version-confirmed by the server')
need(server,'Results.UnprocessableEntity(new{error="Agent update success rejected until heartbeat reports the target version"})','Agent version-confirmation mismatch must remain retryable, not be treated as stale lease')
need(server,'Results.UnprocessableEntity(new{error="Relay update success rejected until heartbeat reports the target version"})','Relay version-confirmation mismatch must remain retryable, not be treated as stale lease')

# Staged content/rollback must not mix old and new binary trees.
need(agent,'Get-ChildItem -LiteralPath $install -Force | Remove-Item','Agent updater must replace the install tree cleanly')
need(relay,'Get-ChildItem -LiteralPath $install -Force | Remove-Item','Windows Relay updater must replace the install tree cleanly')
need(relay,'-mindepth 1 -maxdepth 1 -exec rm -rf -- {} +','Linux Relay updater must replace the install tree cleanly')
need(agent,'CleanupUpdateArtifacts','Agent staged updater artifacts must be cleaned after confirmation')
need(relay,'CleanupUpdateArtifacts','Relay staged updater artifacts must be cleaned after confirmation')

# Artifact integrity/binding and concurrency controls.
need(server,'CommandReferencesPackage(command,packageId)','Update download must be bound to the leased command package')
need(server,'SHA256.HashDataAsync','Update upload must persist SHA-256')
need('src/Server/CompanyMonitor.InfraControl.Api/Services/SchemaMigrator.cs','UX_RemoteCommands_Active_UpdateAgent_Device','Only one active Agent update command may exist per node')
need('src/Server/CompanyMonitor.InfraControl.Api/Services/SchemaMigrator.cs','UX_RemoteCommands_Active_UpdateRelay_Relay','Only one active Relay update command may exist per node')
need(server,'PostgresErrorCodes.UniqueViolation','Concurrent duplicate artifact upload must be handled explicitly')

# Version semantics: prerelease is intentionally supported, so latest selection cannot use only numeric core.
need(server,'CompareSafeVersions','Prerelease-aware update version comparison is missing')
need(server,'OrderByDescending(x=>x.Version,versionComparer)','Latest artifact selection does not use prerelease-aware ordering')

# Packaging must not overwrite protected runtime configuration/state.
need('scripts/pack-updates.ps1','appsettings*.json','Windows update packer must exclude appsettings variants')
need('scripts/pack-relay-linux-update.sh','relay-known-hosts','Linux Relay update packer must exclude runtime trust state')

if errors:
    print('\n'.join(errors));sys.exit(1)
print('Managed update protocol checks PASS')
