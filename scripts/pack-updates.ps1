param([string]$Version=(Get-Content (Join-Path (Split-Path $PSScriptRoot -Parent) 'VERSION') -Raw).Trim())
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$out=Join-Path $root 'artifacts\updates'
New-Item -ItemType Directory -Force $out|Out-Null
function Pack([string]$Source,[string]$Name,[string]$RequiredExe){
  if(-not(Test-Path (Join-Path $Source $RequiredExe))){throw "Missing $RequiredExe in $Source. Build publish artifacts first."}
  $stage=Join-Path $env:TEMP ("cm-update-"+[Guid]::NewGuid().ToString('N'))
  try{
    New-Item -ItemType Directory -Force $stage|Out-Null
    Get-ChildItem -LiteralPath $Source -Force | Where-Object {($_.Name -notlike 'appsettings*.json') -and $_.Name -notlike 'relay-state*' -and $_.Name -notlike 'relay-bootstrap*' -and $_.Name -notlike 'relay-snmp-community*' -and $_.Name -ne 'relay-known-hosts'} | Copy-Item -Destination $stage -Recurse -Force
    $zip=Join-Path $out $Name
    if(Test-Path $zip){Remove-Item -Force $zip}
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal
    $hash=(Get-FileHash $zip -Algorithm SHA256).Hash
    Write-Host "$zip  SHA256=$hash" -ForegroundColor Green
  } finally {if(Test-Path $stage){Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue}}
}
Pack (Join-Path $root 'artifacts\agent') "agent-win-x64-$Version.zip" 'CompanyMonitor.InfraControl.Agent.exe'
Pack (Join-Path $root 'artifacts\relay') "relay-win-x64-$Version.zip" 'CompanyMonitor.InfraControl.Relay.exe'
