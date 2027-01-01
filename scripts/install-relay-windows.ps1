param(
  [string]$InstallDir="$env:ProgramFiles\CompanyMonitor\InfraControl Relay",
  [string]$ServerUrl="",
  [string]$EnrollmentToken="",
  [string]$SiteCode="main",
  [string[]]$Subnets=@(),
  [string]$SnmpCommunity=""
)
$ErrorActionPreference='Stop'
if(-not([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Run as Administrator'}
$root=Split-Path $PSScriptRoot -Parent
$src=Join-Path $root 'artifacts\relay'
$exeName='CompanyMonitor.InfraControl.Relay.exe'
$serviceName='CompanyMonitorInfraRelay'
if(-not(Test-Path (Join-Path $src $exeName))){throw 'Build Windows artifacts first: .\scripts\build-windows.ps1'}
$configPath=Join-Path $InstallDir 'appsettings.json'
$previousCfg=$null
if(Test-Path $configPath){try{$previousCfg=Get-Content $configPath -Raw | ConvertFrom-Json}catch{Write-Warning 'Existing appsettings.json could not be parsed; package defaults will be used'}}
if($Subnets.Count -eq 0 -and (-not $previousCfg -or @($previousCfg.Relay.Subnets).Count -eq 0)){throw 'Specify authorized IPv4 CIDRs with -Subnets on first install.'}
$existingService=Get-Service -Name $serviceName -ErrorAction SilentlyContinue
$backupDir=$null
$createdService=$false

function Restore-InInstallFile([string]$configured,[string]$defaultName){
  if(-not $backupDir -or -not(Test-Path $backupDir)){return}
  $name=if([string]::IsNullOrWhiteSpace($configured)){$defaultName}else{$configured}
  if([string]::IsNullOrWhiteSpace($name)){return}
  $installFull=[IO.Path]::GetFullPath($InstallDir).TrimEnd('\')+'\'
  $oldAbs=if([IO.Path]::IsPathRooted($name)){[IO.Path]::GetFullPath($name)}else{[IO.Path]::GetFullPath((Join-Path $InstallDir $name))}
  if(-not $oldAbs.StartsWith($installFull,[StringComparison]::OrdinalIgnoreCase)){return}
  $rel=$oldAbs.Substring($installFull.Length)
  if([string]::IsNullOrWhiteSpace($rel) -or $rel.StartsWith('..')){return}
  $source=Join-Path $backupDir $rel
  $dest=Join-Path $InstallDir $rel
  if(Test-Path $source){New-Item -ItemType Directory -Force (Split-Path $dest -Parent)|Out-Null;Copy-Item -LiteralPath $source -Destination $dest -Force}
}

try {
  if(Test-Path $InstallDir){
    $backupDir=Join-Path $env:ProgramData ("CompanyMonitor\InfraControl Relay\manual-backup-relay-"+[Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force $backupDir|Out-Null
    Get-ChildItem -LiteralPath $InstallDir -Force | Copy-Item -Destination $backupDir -Recurse -Force
  }
  if($existingService){Stop-Service -Name $serviceName -Force -ErrorAction Stop;Start-Sleep -Milliseconds 500}
  New-Item -ItemType Directory -Force $InstallDir|Out-Null
  Get-ChildItem -LiteralPath $InstallDir -Force -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force
  Copy-Item "$src\*" $InstallDir -Recurse -Force
  if(-not(Test-Path $configPath)){throw "Relay config missing: $configPath"}
  $cfg=Get-Content $configPath -Raw | ConvertFrom-Json
  if($previousCfg -and $previousCfg.Relay){
    foreach($p in $previousCfg.Relay.PSObject.Properties){
      if($cfg.Relay.PSObject.Properties.Name -contains $p.Name){$cfg.Relay.($p.Name)=$p.Value}
      else{$cfg.Relay | Add-Member -NotePropertyName $p.Name -NotePropertyValue $p.Value}
    }
    Restore-InInstallFile $previousCfg.Relay.StateFile 'relay-state.json'
    Restore-InInstallFile $previousCfg.Relay.KnownHostsFile 'relay-known-hosts'
    Restore-InInstallFile $previousCfg.Relay.BootstrapTokenFile 'relay-bootstrap.dat'
    Restore-InInstallFile $previousCfg.Relay.SnmpCommunityFile 'relay-snmp-community.dat'
    if($previousCfg.Relay.SshKeys){foreach($key in $previousCfg.Relay.SshKeys.PSObject.Properties){Restore-InInstallFile ([string]$key.Value) ''}}
  }
  if($ServerUrl){$cfg.Relay.ServerUrl=$ServerUrl.TrimEnd('/')}
  if((-not $previousCfg -or $PSBoundParameters.ContainsKey('SiteCode')) -and $SiteCode){$cfg.Relay.SiteCode=$SiteCode}
  if((-not $previousCfg -or $PSBoundParameters.ContainsKey('Subnets')) -and $Subnets.Count -gt 0){$cfg.Relay.Subnets=@($Subnets)}
  if([string]::IsNullOrWhiteSpace($cfg.Relay.ServerUrl) -or $cfg.Relay.ServerUrl -match 'monitor\.example\.com'){throw 'Specify -ServerUrl https://monitor.example.org'}
  if([string]::IsNullOrWhiteSpace($cfg.Relay.SiteCode)){throw 'Specify -SiteCode <site-code>'}

  $bootstrapName=if([string]::IsNullOrWhiteSpace($cfg.Relay.BootstrapTokenFile)){'relay-bootstrap.dat'}else{$cfg.Relay.BootstrapTokenFile}
  $bootstrapPath=if([IO.Path]::IsPathRooted($bootstrapName)){$bootstrapName}else{Join-Path $InstallDir $bootstrapName}
  $tokenToProtect=if($EnrollmentToken){$EnrollmentToken}else{$cfg.Relay.EnrollmentToken}
  $hasProtectedBootstrap=Test-Path $bootstrapPath
  if(-not [string]::IsNullOrWhiteSpace($tokenToProtect)){
    if($tokenToProtect.Length -lt 24 -or $tokenToProtect -match 'CHANGE-ME|replace-with'){throw 'Specify -EnrollmentToken <strong-bootstrap-token>'}
    $plain=[Text.Encoding]::UTF8.GetBytes($tokenToProtect)
    $protected=[Security.Cryptography.ProtectedData]::Protect($plain,$null,[Security.Cryptography.DataProtectionScope]::LocalMachine)
    $tmp="$bootstrapPath.$([Guid]::NewGuid().ToString('N')).tmp"
    try{[IO.File]::WriteAllBytes($tmp,$protected);Move-Item -Force $tmp $bootstrapPath}finally{if(Test-Path $tmp){Remove-Item -Force $tmp -ErrorAction SilentlyContinue}}
  }elseif(-not $hasProtectedBootstrap){throw 'Specify -EnrollmentToken <strong-bootstrap-token> on first install; an existing protected bootstrap token is reused during upgrades'}

  $snmpName=if([string]::IsNullOrWhiteSpace($cfg.Relay.SnmpCommunityFile)){'relay-snmp-community.dat'}else{$cfg.Relay.SnmpCommunityFile}
  $snmpPath=if([IO.Path]::IsPathRooted($snmpName)){$snmpName}else{Join-Path $InstallDir $snmpName}
  $snmpToProtect=if($SnmpCommunity){$SnmpCommunity}else{$cfg.Relay.SnmpCommunity}
  $hasProtectedSnmp=Test-Path $snmpPath
  if(-not [string]::IsNullOrWhiteSpace($snmpToProtect)){
    if($snmpToProtect.Length -gt 255 -or $snmpToProtect -match 'CHANGE-ME|replace-with'){throw 'Specify -SnmpCommunity <community> (1-255 characters)'}
    $snmpPlain=[Text.Encoding]::UTF8.GetBytes($snmpToProtect)
    $snmpProtected=[Security.Cryptography.ProtectedData]::Protect($snmpPlain,$null,[Security.Cryptography.DataProtectionScope]::LocalMachine)
    $snmpTmp="$snmpPath.$([Guid]::NewGuid().ToString('N')).tmp"
    try{[IO.File]::WriteAllBytes($snmpTmp,$snmpProtected);Move-Item -Force $snmpTmp $snmpPath}finally{if(Test-Path $snmpTmp){Remove-Item -Force $snmpTmp -ErrorAction SilentlyContinue}}
  }elseif(-not $hasProtectedSnmp){throw 'Specify -SnmpCommunity <community> on first install; an existing protected SNMP credential is reused during upgrades'}

  $cfg.Relay.EnrollmentToken='';$cfg.Relay.SnmpCommunity=''
  $cfg | ConvertTo-Json -Depth 12 | Set-Content $configPath -Encoding UTF8
  $exe=Join-Path $InstallDir $exeName
  if(-not $existingService){
    & sc.exe create $serviceName binPath= "`"$exe`"" start= delayed-auto DisplayName= "CompanyMonitor InfraControl Relay" | Out-Null
    if($LASTEXITCODE -ne 0){throw 'Could not create Relay Windows service'}
    $createdService=$true
  }
  & sc.exe description $serviceName "CompanyMonitor local network discovery, SNMP, SSH and Wake-on-LAN relay" | Out-Null
  & sc.exe failure $serviceName reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Null
  Start-Service -Name $serviceName -ErrorAction Stop
  Start-Sleep -Milliseconds 700
  if((Get-Service -Name $serviceName).Status -ne 'Running'){throw 'Relay service did not reach Running state'}
  if($backupDir -and (Test-Path $backupDir)){Remove-Item -LiteralPath $backupDir -Recurse -Force -ErrorAction SilentlyContinue}
  Write-Host "Installed Relay: $exe" -ForegroundColor Green
  Write-Host "Enrollment bootstrap token protected with DPAPI LocalMachine: $bootstrapPath" -ForegroundColor Green
  Write-Host "SNMP community protected with DPAPI LocalMachine: $snmpPath" -ForegroundColor Green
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
    }catch{Write-Warning "Relay rollback failed: $($_.Exception.Message)"}
  }elseif($createdService){& sc.exe delete $serviceName 2>$null|Out-Null}
  throw $failure
}
finally {
  if($backupDir -and (Test-Path $backupDir)){Remove-Item -LiteralPath $backupDir -Recurse -Force -ErrorAction SilentlyContinue}
}
