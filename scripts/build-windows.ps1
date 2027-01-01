$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
New-Item -ItemType Directory -Force "$root\artifacts\agent","$root\artifacts\relay"|Out-Null
dotnet publish "$root\src\Agent\CompanyMonitor.InfraControl.Agent\CompanyMonitor.InfraControl.Agent.csproj" -c Release -r win-x64 --self-contained true -p:RestoreLockedMode=true -o "$root\artifacts\agent"
if ($LASTEXITCODE -ne 0) { throw "Agent publish failed" }
dotnet publish "$root\src\Relay\CompanyMonitor.InfraControl.Relay\CompanyMonitor.InfraControl.Relay.csproj" -c Release -r win-x64 --self-contained true -p:RestoreLockedMode=true -o "$root\artifacts\relay"
if ($LASTEXITCODE -ne 0) { throw "Relay publish failed" }
Write-Host 'Windows artifacts built.' -ForegroundColor Green
