> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# QA Result — InfraControl 0.5.7 — 2026-08-20

## Итог

Доступный artifact/regression gate для source release 0.5.7 проходит после отдельной проверки timed Maintenance, Relay-disable lifecycle и Alert acknowledgement. В sandbox отсутствует .NET SDK и отсутствует установленное `src/Web/node_modules`, поэтому этот результат **не является заявлением о выполненном `dotnet build`, полном project-level TypeScript type-check или runtime acceptance**.

## Что проверено фактически

- `python3 scripts/qa-static.py` — PASS.
- все JSON-файлы — parse PASS (6 файлов).
- все `.csproj` — XML parse PASS (3 проекта).
- `docker-compose.yml` — YAML parse PASS (1 файл).
- все `scripts/*.sh` — `bash -n` PASS (4 файла).
- `scripts/qa-static.py` — Python byte-code compile PASS; `__pycache__` удаляется до freeze.
- Web TypeScript/TSX — syntax/transpile PASS для 19 файлов через доступный TypeScript parser (`transpileModule`); это syntax-level проверка, не project type-check.
- C# source lexical structure guard — PASS для 33 файлов; это не Roslyn compilation.
- локальные Markdown file references — PASS.
- исторические release changelog/QA файлы из базового 0.5.6 tree — byte-for-byte PASS (11 файлов).
- TODO/FIXME source scan — PASS.
- `MANIFEST.sha256` — PASS для 102 content-файлов; ZIP CRC и проверка embedded manifest — PASS.

## Regression invariants 0.5.7

PASS для следующих условий:

1. Migrations `20260820_011_TimedMaintenance_0_5_7` и `20260820_012_AlertAcknowledgement_0_5_7` присутствуют в forward chain и schema validation.
2. `Device` содержит `MaintenanceStartedAt`, `MaintenanceUntil`, `MaintenanceReason`, `MaintenanceBy`; БД содержит индекс `IX_Devices_MaintenanceUntil`.
3. Timed Maintenance auto-expires в singleton PresenceWorker; бессрочное и ещё не истёкшее окно остаются подавленными.
4. Automatic expiry очищает maintenance metadata, пересчитывает фактический state в том же presence cycle и пишет `device.maintenance-expired` Audit.
5. Single/bulk Maintenance валидирует срок/причину; bulk ограничен 500 устройствами.
6. При старте Maintenance открытые incidents закрываются немедленно, а device state + incident resolution сохраняются в одной DB transaction.
7. Device archive транзакционно отменяет outstanding commands, закрывает incidents и очищает maintenance metadata.
8. При отключении Relay outstanding Relay-команды `Queued/Dispatched/Running` транзакционно отменяются; Audit содержит фактический count.
9. Alert acknowledgement хранит первоначальные `AcknowledgedAt/AcknowledgedBy`, повторный ACK идемпотентен.
10. Web показывает timed/indefinite Maintenance, bulk Maintenance, active/history Alerts, acknowledgement actor/time и maintenance diagnostics.
11. VERSION / `Directory.Build.props` / Web package version согласованы как 0.5.7.

## Что не проверено в sandbox

### .NET

`dotnet` отсутствует. Поэтому не выполнены:

- `dotnet restore`;
- Release build API;
- Release build Windows Agent;
- Release build Relay;
- реальное выполнение migrations 011/012 на PostgreSQL test DB;
- Windows Service / systemd Relay runtime tests.

Для build-host используются:

```bash
./scripts/verify-release.sh
```

или Windows:

```powershell
.\scripts\verify-release.ps1
```

### Web dependency/type build

Node/npm доступны, но dependencies не установлены в release tree. Поэтому не заявлены полный `tsc -b`, Vite production bundle и browser smoke test. Syntax parsing всех текущих TS/TSX выполняется отдельно.

### Runtime/Docker acceptance

Docker daemon/реальная PostgreSQL instance в sandbox не используются. Перед production merge необходимо проверить чистую DB, upgrade копии standalone 0.5.6 → 0.5.7, timed maintenance expiry, bulk maintenance, Relay disable с outstanding commands и Alert acknowledgement/history через реальный Web/API.
