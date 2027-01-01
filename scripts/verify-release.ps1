$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
Set-Location $Root

Write-Host '[1/9] Static artifact checks'
$python = Get-Command python -ErrorAction SilentlyContinue
if (-not $python) { $python = Get-Command py -ErrorAction SilentlyContinue }
if (-not $python) { throw 'Python 3 is required for scripts/qa-static.py' }
if ($python.Name -eq 'py.exe' -or $python.Name -eq 'py') { & $python.Source -3 scripts/qa-static.py } else { & $python.Source scripts/qa-static.py }
if ($LASTEXITCODE -ne 0) { throw 'Static QA failed' }

Write-Host '[2/9] Managed update protocol checks'
if ($python.Name -eq 'py.exe' -or $python.Name -eq 'py') { & $python.Source -3 scripts/qa-update-protocol.py } else { & $python.Source scripts/qa-update-protocol.py }
if ($LASTEXITCODE -ne 0) { throw 'Managed update protocol QA failed' }

Write-Host '[3/9] Notification protocol checks'
if ($python.Name -eq 'py.exe' -or $python.Name -eq 'py') { & $python.Source -3 scripts/qa-notification-protocol.py } else { & $python.Source scripts/qa-notification-protocol.py }
if ($LASTEXITCODE -ne 0) { throw 'Notification protocol QA failed' }

Write-Host '[4/9] .NET SDK'
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw '.NET 10 SDK is required' }
dotnet --version

Write-Host '[5/9] API build'
dotnet restore --locked-mode src/Server/CompanyMonitor.InfraControl.Api/CompanyMonitor.InfraControl.Api.csproj
if ($LASTEXITCODE -ne 0) { throw 'API restore failed' }
dotnet build src/Server/CompanyMonitor.InfraControl.Api/CompanyMonitor.InfraControl.Api.csproj -c Release --no-restore
if ($LASTEXITCODE -ne 0) { throw 'API build failed' }

Write-Host '[6/9] Agent + Relay build'
dotnet restore --locked-mode src/Agent/CompanyMonitor.InfraControl.Agent/CompanyMonitor.InfraControl.Agent.csproj
if ($LASTEXITCODE -ne 0) { throw 'Agent restore failed' }
dotnet build src/Agent/CompanyMonitor.InfraControl.Agent/CompanyMonitor.InfraControl.Agent.csproj -c Release --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Agent build failed' }
dotnet restore --locked-mode src/Relay/CompanyMonitor.InfraControl.Relay/CompanyMonitor.InfraControl.Relay.csproj
if ($LASTEXITCODE -ne 0) { throw 'Relay restore failed' }
dotnet build src/Relay/CompanyMonitor.InfraControl.Relay/CompanyMonitor.InfraControl.Relay.csproj -c Release --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Relay build failed' }

Write-Host '[7/9] Web build'
if (-not (Get-Command npm -ErrorAction SilentlyContinue)) { throw 'Node.js/npm is required' }
Push-Location src/Web
try {
    npm ci
    if ($LASTEXITCODE -ne 0) { throw 'npm dependency installation failed' }
    npm run build
    if ($LASTEXITCODE -ne 0) { throw 'Web build failed' }
} finally { Pop-Location }

Write-Host '[8/9] .NET regression tests'
dotnet restore tests/InfraControl.Tests/InfraControl.Tests.csproj --locked-mode
if ($LASTEXITCODE -ne 0) { throw 'Test restore failed' }
dotnet test tests/InfraControl.Tests/InfraControl.Tests.csproj -c Release --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Policy tests failed' }

Write-Host '[9/9] Docker Compose validation'
if (Get-Command docker -ErrorAction SilentlyContinue) {
    docker compose version *> $null
    if ($LASTEXITCODE -eq 0) {
        docker compose --env-file .env.example config *> $null
        if ($LASTEXITCODE -ne 0) { throw 'docker compose config validation failed' }
    } else { Write-Warning 'docker compose plugin not installed; validation skipped' }
} else { Write-Warning 'Docker not installed; compose runtime validation skipped' }

Write-Host 'InfraControl local build and policy verification PASS (runtime acceptance is separate)' -ForegroundColor Green
