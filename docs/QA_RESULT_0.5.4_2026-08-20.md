> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# QA result — 2026-08-20 — InfraControl 0.5.4

## Фактически выполнено в artifact-среде

- `python3 scripts/qa-static.py` — PASS.
- JSON parse всех `*.json` — PASS.
- XML parse всех `*.csproj` — PASS.
- `docker-compose.yml` parse через PyYAML — PASS.
- `bash -n` для shell scripts — PASS.
- TypeScript/TSX syntax transpilation установленным TypeScript compiler API — PASS.
- version consistency `VERSION / Directory.Build.props / src/Web/package.json` — PASS.
- C# artifact/regression guards — PASS; это не заменяет Roslyn compilation.

## Новые regression-инварианты 0.5.4

QA падает, если возвращается любой из следующих дефектов:

- legacy cancellable `Ping.SendPingAsync(... int timeout ..., CancellationToken)` вместо .NET 10 `TimeSpan` overload;
- baseline adoption без structural column fingerprint;
- случайный unmigrated `RelayNode.AuthVersion`;
- rotation managed Agent secret без persisted `ExistingAgentId + current AgentSecret`;
- rotation Relay secret без persisted `RelayId + current RelaySecret`;
- отправка stale command result после подтверждённой потери lease;
- глобальный `.Take(50000)` в Alert metric history;
- потеря atomic command leasing/recovery, dispatch token, long-command heartbeat или privileged-command RBAC;
- shared Agent/Relay enrollment token;
- plaintext Relay SNMP community в deployed credential path.

## Reviewed source contracts, not runtime PASS

- schema baseline 0.5.2 + migrations `002..008`;
- PostgreSQL advisory lock для schema migration;
- atomic command lease / recovery / completion and per-dispatch token;
- Agent/Relay command lease heartbeat and local cancellation on rejected lease;
- Agent/Relay identity-bound secret rotation;
- Site-scoped alerts/automation and durable automation checkpoints;
- Maintenance suppression;
- NMS reachability polling and printer error decoding;
- package storage/readiness and per-request body limits;
- batch/capped Agent/Relay ingest;
- expanded retention/index model.

Эти пункты требуют runtime acceptance на PostgreSQL/.NET/Windows/Linux test environment и поэтому не обозначаются как runtime PASS.

## Ограничения текущей среды

### .NET

`dotnet`, `csc` и `msbuild` отсутствуют. Официальный .NET 10 SDK binary URL доступен через web, но artifact environment блокирует загрузку gzip SDK archive, а container не имеет внешнего DNS. Поэтому `dotnet restore/build/test` здесь не выполнены.

### Web dependency build

Node.js и глобальный TypeScript доступны, но локальный React/Vite dependency tree отсутствует. Полный `npm install && npm run build` требует registry/build-host; здесь выполняется syntax transpilation исходных TS/TSX.

### Docker / Windows acceptance

Docker daemon и Windows runtime отсутствуют. Service installation, DPAPI round-trip, actual WOL, SNMP devices, PostgreSQL migration execution и Docker integration должны быть проверены на test environment.

## Полная проверка на build-host

Windows:

```powershell
.\scripts\verify-release.ps1
```

Linux/Ubuntu:

```bash
./scripts/verify-release.sh
```

## Functional acceptance matrix

1. Fresh DB bootstrap и повторный startup с `Database__AutoMigrate=false`.
2. Upgrade копии standalone 0.5.2/0.5.3 DB до 0.5.4; migration history должна содержать `001..008`.
3. Попытка adopted baseline с отсутствующей обязательной колонкой должна завершить startup fail-fast.
4. Два параллельных Agent poll — одна queued command выдаётся только одному poll.
5. Long-running test command >40 минут: состояние `Running`, lease продлевается, recovery её не перехватывает.
6. Потеря lease во время команды: локальное execution отменяется, stale final result не меняет server state.
7. Retry-safe recovery: новый dispatch token инвалидирует старую попытку.
8. At-most-once Restart/Shutdown/InstallPackage после неизвестного результата не requeue.
9. Re-enrollment Agent: bootstrap + MAC/ID без валидного current `AgentSecret` не ротирует existing managed secret; Site move с корректным ID+secret проходит.
10. Re-enrollment Relay: bootstrap + известное ID/Site/Name без валидного current `RelaySecret` возвращает conflict; authenticated Site/Name move проходит; disabled Relay не re-enroll.
11. API restart между Automation event и следующей итерацией — event не теряется и штатно не дублируется.
12. Maintenance + heartbeat/discovery/presence — Device остаётся `Maintenance`, alerts/remediation подавлены.
13. Alert duration на объёме >50k metric rows — все eligible devices оцениваются.
14. Relay discovery `/24`, затем reachability loss — unmanaged device становится Offline без ожидания следующего полного discovery.
15. Printer SNMP: paper jam/no paper/no toner/offline корректно отражаются в `ErrorsJson` и Web.
16. Package boundary upload/download + insufficient disk reserve + signature rejection.
17. Proxy spoof tests для `X-Forwarded-For` через trusted и untrusted peer.
18. DPAPI/root-only round-trip для Agent bootstrap, Relay bootstrap, Relay identity и SNMP community.
19. WOL в каждой office broadcast domain.
20. Backup + restore PostgreSQL/package storage.
