[Русская версия](DEVELOPMENT.ru.md)

# Developer guide

Prerequisites: .NET 10.0.405 SDK or compatible secure patch in that feature band, Node 24/npm, Python 3, OpenSSL, Docker Compose (v2-compatible or v5) for Compose/runtime tests. Dependency restore needs internet access to official registries. Lockfiles are committed; do not silently update dependencies.

```bash
bash scripts/verify-release.sh
# Focused tests:
dotnet test tests/InfraControl.Tests/InfraControl.Tests.csproj -c Release
cd src/Web
npm ci
npm run build
```
For API development use your own isolated PostgreSQL 16 instance, non-placeholder random keys and a temporary package directory. The web dev server proxies API requests to localhost:5080; never run it on a shared/untrusted network.

## Runtime integration
Use a **fresh disposable database** only. The smoke script creates fake device/relay/user records and a disabled automation to validate authorization; it never installs a real service or sends a real command to an endpoint. Start the server per [deployment](DEPLOYMENT.md), then export the fixture's secrets locally without logging them:
```bash
set -a
. ./.env
set +a
SMOKE_BASE_URL=http://127.0.0.1:5080 \
SMOKE_DISPOSABLE_DB=yes \
SMOKE_ADMIN_USERNAME="$ADMIN_USERNAME" \
SMOKE_ADMIN_PASSWORD="$ADMIN_PASSWORD" \
SMOKE_AGENT_ENROLLMENT_TOKEN="$AGENT_ENROLLMENT_TOKEN" \
SMOKE_RELAY_ENROLLMENT_TOKEN="$RELAY_ENROLLMENT_TOKEN" \
python3 scripts/smoke-api.py
```

After the main and browser smoke has finished, `python3 scripts/smoke-admin-race.py` (same environment) tests the two-administrator concurrency invariant. It deliberately disables one synthetic admin account and is never appropriate for a real deployment.

The smoke harness refuses non-loopback hosts and an unconfirmed disposable DB. It checks readiness/authentication, credential redaction, RBAC and automation restrictions, fake enrollment/heartbeat, queued inventory cancellation and token invalidation. The test is not a live-device exercise.

## CI / supply chain
Proposed GitHub workflow compiles components on Linux/Windows, executes tests, runs npm audit and NuGet vulnerability audit, validates Compose and runs disposable API and RU/EN browser smoke tests. Only repository read permission is requested; the Actions versions are pinned to resolved upstream tag commits. See GitHub Actions for the actual CI run status; local test results do not establish that CI has run. Dependabot settings offer routine review rather than automatic dependency deployment. Do not reuse production credentials in CI.

For changes: add tests, document compatibility, preserve backward-compatible DTOs or describe breaking changes, run checks locally, and keep diagnostic logs out of commits. Never attach internal inventories, hostnames, IP allocations or real screenshots containing credentials to issue reports.

## Browser acceptance

After the API smoke (before the optional administrator race), in another terminal run `cd src/Web && npm run build && npm run preview -- --host 127.0.0.1 --port 4173`. Install the Playwright browser with `npx playwright install chromium` from src/Web, then execute `npm run test:i18n` with `SMOKE_DISPOSABLE_DB=yes` and your local `SMOKE_ADMIN_PASSWORD` inherited from the fixture, using the default loopback URL. Optionally set CHROMIUM_EXECUTABLE for an existing compatible local test browser and SMOKE_SCREENSHOT_DIR for a private screenshot directory. The test checks both browser defaults, all management sections, language persistence, wrong-password feedback, a dismissed security confirmation, canonical form values, sign-out and 390px mobile layout. It blocks mutations other than login and outbound browser traffic. The original `npm run test:ui` remains a focused Russian regression harness. Never run these scripts against real inventory.
