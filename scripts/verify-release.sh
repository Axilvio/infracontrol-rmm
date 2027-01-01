#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

echo "[1/9] Static artifact checks"
if command -v python3 >/dev/null 2>&1; then python3 scripts/qa-static.py
elif command -v python >/dev/null 2>&1; then python scripts/qa-static.py
else echo "ERROR: Python 3 is required for qa-static.py" >&2; exit 2
fi

echo "[2/9] Managed update protocol checks"
if command -v python3 >/dev/null 2>&1; then python3 scripts/qa-update-protocol.py
elif command -v python >/dev/null 2>&1; then python scripts/qa-update-protocol.py
else echo "ERROR: Python 3 is required for qa-update-protocol.py" >&2; exit 2
fi

echo "[3/9] Notification protocol checks"
if command -v python3 >/dev/null 2>&1; then python3 scripts/qa-notification-protocol.py
elif command -v python >/dev/null 2>&1; then python scripts/qa-notification-protocol.py
else echo "ERROR: Python 3 is required for qa-notification-protocol.py" >&2; exit 2
fi

echo "[4/9] .NET SDK"
command -v dotnet >/dev/null 2>&1 || { echo "ERROR: .NET 10 SDK is required" >&2; exit 2; }
dotnet --version

echo "[5/9] API build"
dotnet restore --locked-mode src/Server/CompanyMonitor.InfraControl.Api/CompanyMonitor.InfraControl.Api.csproj
dotnet build src/Server/CompanyMonitor.InfraControl.Api/CompanyMonitor.InfraControl.Api.csproj -c Release --no-restore

echo "[6/9] Agent + Relay build"
dotnet restore --locked-mode src/Agent/CompanyMonitor.InfraControl.Agent/CompanyMonitor.InfraControl.Agent.csproj
dotnet build src/Agent/CompanyMonitor.InfraControl.Agent/CompanyMonitor.InfraControl.Agent.csproj -c Release --no-restore
dotnet restore --locked-mode src/Relay/CompanyMonitor.InfraControl.Relay/CompanyMonitor.InfraControl.Relay.csproj
dotnet build src/Relay/CompanyMonitor.InfraControl.Relay/CompanyMonitor.InfraControl.Relay.csproj -c Release --no-restore

echo "[7/9] Web build"
command -v npm >/dev/null 2>&1 || { echo "ERROR: Node.js/npm is required" >&2; exit 2; }
(
  cd src/Web
  npm ci
  npm run build
)

echo "[8/9] .NET regression tests"
dotnet restore tests/InfraControl.Tests/InfraControl.Tests.csproj --locked-mode
dotnet test tests/InfraControl.Tests/InfraControl.Tests.csproj -c Release --no-restore

echo "[9/9] Docker Compose validation"
if command -v docker >/dev/null 2>&1 && docker compose version >/dev/null 2>&1; then
  docker compose --env-file .env.example config >/dev/null
else
  echo "WARN: docker compose not installed; compose runtime validation skipped"
fi

echo "InfraControl local build and policy verification PASS (see compose message above; runtime acceptance is separate)"
