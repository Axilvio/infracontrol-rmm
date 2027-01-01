param(
  [string]$InstallDir="$env:ProgramFiles\CompanyMonitor\InfraControl Agent",
  [string]$ServerUrl="",
  [string]$EnrollmentToken="",
  [string]$DisplayName=$env:COMPUTERNAME,
  [string]$SiteCode="main"
)
$ErrorActionPreference='Stop'
if(-not([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Run as Administrator'}
$root=Split-Path $PSScriptRoot -Parent
$src=Join-Path $root 'artifacts\agent'
$exeName='CompanyMonitor.InfraControl.Agent.exe'
$serviceName='CompanyMonitorInfraAgent'
if(-not(Test-Path (Join-Path $src $exeName))){throw '.\scripts\build-windows.ps1'}

$configPath=Join-Path $InstallDir 'appsettings.json'
$previousCfg=$null
if(Test-Path $configPath){try{$previousCfg=Get-Content $configPath -Raw | ConvertFrom-Json}catch{Write-Warning 'Existing appsettings.json could not be parsed; package defaults will be used'}}
$existingService=Get-Service -Name $serviceName -ErrorAction SilentlyContinue
$backupDir=$null
$createdService=$false

try {
  if(Test-Path $InstallDir){
    $backupDir=Join-Path $env:ProgramData ("CompanyMonitor\InfraControl\manual-backup-agent-"+[Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force $backupDir|Out-Null
    Get-ChildItem -LiteralPath $InstallDir -Force | Copy-Item -Destination $backupDir -Recurse -Force
  }
  if($existingService){
    Stop-Service -Name $serviceName -Force -ErrorAction Stop
    Start-Sleep -Milliseconds 500
  }

  New-Item -ItemType Directory -Force $InstallDir|Out-Null
  Get-ChildItem -LiteralPath $InstallDir -Force -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force
  Copy-Item "$src\*" $InstallDir -Recurse -Force
  if(-not(Test-Path $configPath)){throw "Agent config missing: $configPath"}
  $cfg=Get-Content $configPath -Raw | ConvertFrom-Json
  if($previousCfg -and $previousCfg.Agent){
    foreach($p in $previousCfg.Agent.PSObject.Properties){
      if($cfg.Agent.PSObject.Properties.Name -contains $p.Name){$cfg.Agent.($p.Name)=$p.Value}
      else{$cfg.Agent | Add-Member -NotePropertyName $p.Name -NotePropertyValue $p.Value}
    }
  }
  if($ServerUrl){$cfg.Agent.ServerUrl=$ServerUrl.TrimEnd('/')}
  if((-not $previousCfg -or $PSBoundParameters.ContainsKey('DisplayName')) -and $DisplayName){$cfg.Agent.DisplayName=$DisplayName}
  if((-not $previousCfg -or $PSBoundParameters.ContainsKey('SiteCode')) -and $SiteCode){$cfg.Agent.SiteCode=$SiteCode}
  if([string]::IsNullOrWhiteSpace($cfg.Agent.ServerUrl) -or $cfg.Agent.ServerUrl -match 'monitor\.example\.com'){throw 'Specify -ServerUrl https://monitor.example.org'}
  if([string]::IsNullOrWhiteSpace($cfg.Agent.SiteCode)){throw 'Specify -SiteCode <site-code>'}

  $bootstrapPath=$cfg.Agent.BootstrapTokenFile
  if([string]::IsNullOrWhiteSpace($bootstrapPath)){$bootstrapPath=Join-Path $env:ProgramData 'CompanyMonitor\InfraControl\bootstrap.dat'}
  $bootstrapPath=[Environment]::ExpandEnvironmentVariables($bootstrapPath)
  $bootstrapDir=Split-Path $bootstrapPath -Parent
  New-Item -ItemType Directory -Force $bootstrapDir|Out-Null
  $tokenToProtect=if($EnrollmentToken){$EnrollmentToken}else{$cfg.Agent.EnrollmentToken}
  $hasProtectedBootstrap=Test-Path $bootstrapPath
  if(-not [string]::IsNullOrWhiteSpace($tokenToProtect)){
    if($tokenToProtect.Length -lt 24 -or $tokenToProtect -match 'CHANGE-ME|replace-with'){throw 'Specify -EnrollmentToken <strong-bootstrap-token>'}
    $plain=[Text.Encoding]::UTF8.GetBytes($tokenToProtect)
    $protected=[Security.Cryptography.ProtectedData]::Protect($plain,$null,[Security.Cryptography.DataProtectionScope]::LocalMachine)
    $tmp="$bootstrapPath.$([Guid]::NewGuid().ToString('N')).tmp"
    try{[IO.File]::WriteAllBytes($tmp,$protected);Move-Item -Force $tmp $bootstrapPath}finally{if(Test-Path $tmp){Remove-Item -Force $tmp -ErrorAction SilentlyContinue}}
  }elseif(-not $hasProtectedBootstrap){
    throw 'Specify -EnrollmentToken <strong-bootstrap-token> on first install; an existing protected bootstrap.dat is reused during upgrades'
  }

  $cfg.Agent.EnrollmentToken=''
  $cfg | ConvertTo-Json -Depth 12 | Set-Content $configPath -Encoding UTF8
  $exe=Join-Path $InstallDir $exeName
  if(-not $existingService){
    & sc.exe create $serviceName binPath= "`"$exe`"" start= delayed-auto DisplayName= "CompanyMonitor InfraControl Agent" | Out-Null
    if($LASTEXITCODE -ne 0){throw 'Could not create Agent Windows service'}
    $createdService=$true
  }
  & sc.exe description $serviceName "CompanyMonitor inventory, metrics and remote management agent" | Out-Null
  & sc.exe failure $serviceName reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Null
  Start-Service -Name $serviceName -ErrorAction Stop
  Start-Sleep -Milliseconds 700
  if((Get-Service -Name $serviceName).Status -ne 'Running'){throw 'Agent service did not reach Running state'}
  if($backupDir -and (Test-Path $backupDir)){Remove-Item -LiteralPath $backupDir -Recurse -Force -ErrorAction SilentlyContinue}
  Write-Host "Installed Agent: $exe" -ForegroundColor Green
  Write-Host "Enrollment bootstrap token protected with DPAPI LocalMachine: $bootstrapPath" -ForegroundColor Green
}
catch {
  $failure=$_
  try{Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue}catch{}
  if($backupDir -and (Test-Path $backupDir)){
    try{
      New-Item -ItemType Directory -Force $InstallDir|Out-Null
      Get-ChildItem -LiteralPath $InstallDir -Force -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
      Get-ChildItem -LiteralPath $backupDir -Force | Copy-Item -Destination $InstallDir -Recurse -Force
      if($existingService){Start-Service -Name $serviceName -ErrorAction SilentlyContinue}
    }catch{Write-Warning "Agent rollback failed: $($_.Exception.Message)"}
  }elseif($createdService){& sc.exe delete $serviceName 2>$null|Out-Null}
  throw $failure
}
finally {
  if($backupDir -and (Test-Path $backupDir)){Remove-Item -LiteralPath $backupDir -Recurse -Force -ErrorAction SilentlyContinue}
}
