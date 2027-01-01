> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# QA Result — InfraControl 0.5.6 — 2026-08-20

## Итог

Доступный artifact/regression gate для source release 0.5.6 проходит. В этой sandbox-среде отсутствует .NET SDK и отсутствуют установленные Web dependencies, поэтому результат **не является заявлением о выполненном `dotnet build` или полном `npm run build`**.

## Что проверено фактически

- `python3 scripts/qa-static.py` — PASS.
- все JSON-файлы — parse PASS.
- все `.csproj` — XML parse PASS.
- `docker-compose.yml` — YAML parse PASS.
- все `scripts/*.sh` — `bash -n` PASS.
- `scripts/qa-static.py` — Python byte-code compile PASS; временный `__pycache__` удаляется до packaging.
- Web TypeScript/TSX — syntax/transpile PASS для 19 файлов через доступный TypeScript 5.8.3 parser (`transpileModule`). Это проверка синтаксиса, не project type-check.
- локальные Markdown links/references — PASS после создания этого отчёта.
- исторические release docs 0.5.1–0.5.5 — byte-for-byte comparison с базовым 0.5.5 tree PASS.
- итоговый `MANIFEST.sha256` и ZIP integrity проверяются после freeze release tree.

## Regression invariants 0.5.6

PASS для следующих условий:

1. Presence, Alert, Automation, Retention и CommandRecovery используют PostgreSQL advisory worker leases с отдельными keys и явным unlock.
2. AlertOpened/InventoryChanged automation не содержит старых `.Take(5000)`/`.Take(10000)` truncation paths и читает bounded event windows страницами.
3. Durable event cursor сохраняет 15-минутный overlap для поздних DB commits/client inventory timestamps; повторная обработка защищена `AutomationRun.TriggerKey` unique idempotency.
4. MetricThreshold automation обрабатывает устройства device-batches без глобального silent truncation.
5. migration `20260820_010_AssetArchive_0_5_6` добавляет `Assets.ArchivedAt`, `Assets.ArchivedBy`, `IX_Assets_ArchivedAt`; EF model содержит соответствующий index.
6. ITAM archive/restore endpoints и archive UI/CSV присутствуют; hard delete требует предварительный archive.
7. Privileged remote-command arguments/results для IT Engineer редактируются; отмена privileged queued command требует Administrator.
8. Relay metrics/interfaces/links не используют `.Distinct().Take(4096)`; oversized device cardinality получает явный 400.
9. Windows Agent inventory использует стабильную сортировку network/hardware/software/security массивов до snapshot hash/diff.
10. VERSION / `Directory.Build.props` / Web package version согласованы как 0.5.6.

## Что не проверено в sandbox

### .NET

`dotnet` отсутствует. Поэтому не выполнены:

- `dotnet restore`;
- Release build API;
- Release build Windows Agent;
- Release build Relay;
- Windows Service runtime/integration test;
- реальная PostgreSQL migration execution на test DB.

Для build-host используется:

```bash
./scripts/verify-release.sh
```

или Windows:

```powershell
.\scripts\verify-release.ps1
```

### Web dependency/type build

Node/npm доступны, но `src/Web/node_modules` и `package-lock.json` в source tree отсутствуют, а sandbox не предоставляет необходимый registry dependency install. Поэтому не заявлены:

- project-level `tsc -b` с pinned TypeScript 7.0.2;
- Vite production bundle;
- browser runtime smoke test.

Syntax parsing всех текущих TS/TSX выполнен отдельно.

### Docker/runtime

Docker daemon/Compose runtime в sandbox не использовались. YAML Compose parse выполнен; реальный container startup, Nginx→API→PostgreSQL path, Agent/Relay polling и WOL/SNMP/SSH acceptance требуют целевого стенда.

## Acceptance перед production merge

На build/staging host необходимо выполнить `verify-release`, поднять чистую PostgreSQL DB, затем отдельно проверить upgrade копии standalone 0.5.5 → 0.5.6, два параллельных API instance для worker-leader поведения, Alert/Automation burst >5000 events, ITAM archive/restore и Agent inventory snapshot stability на Windows 10/11.
