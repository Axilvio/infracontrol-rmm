#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p artifacts/relay
dotnet publish src/Relay/CompanyMonitor.InfraControl.Relay/CompanyMonitor.InfraControl.Relay.csproj -c Release -r linux-x64 --self-contained true -p:RestoreLockedMode=true -o artifacts/relay
echo 'Linux relay built.'
