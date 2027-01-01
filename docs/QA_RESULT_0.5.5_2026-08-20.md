> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# QA result — InfraControl 0.5.5 — 20.08.2026

## Scope

Проверка release artifact после добавления device soft archive/restore, metric history и runtime version consistency.

## Результат

**PASS для всех проверок, доступных в artifact environment.** Ограничения реальной .NET/npm build-проверки перечислены отдельно ниже.

## Реально выполненные проверки в artifact environment

- `python3 scripts/qa-static.py`;
- JSON parse всех `*.json`;
- XML parse всех `*.csproj`;
- YAML parse `docker-compose.yml`;
- `bash -n` всех shell scripts;
- Python compile `scripts/qa-static.py`;
- TypeScript/TSX syntax transpilation: **19 файлов, 0 syntax errors**;
- C# lexical structure guard с учётом comments/string literals;
- проверка локальных markdown references актуальной документации;
- проверка неизменности исторических changelog/QA 0.5.1–0.5.4;
- release-version consistency (`VERSION`, `Directory.Build.props`, Web package);
- archive/version/history regression invariants в `qa-static.py`;
- `MANIFEST.sha256` и ZIP integrity выполняются после фиксации этого отчёта и проверяются как отдельный release-artifact gate.

## 0.5.5 acceptance invariants

- архивное устройство не удаляет inventory/metrics/changes/commands/Audit;
- archive доступен только Administrator;
- archive отменяет незавершённые remote commands и закрывает open incidents;
- archived devices исключены из Presence/Alert/Automation и operational lists;
- Agent operational ingest архивного устройства возвращает `410 Gone`;
- Agent enrollment/discovery fallback не модифицирует archived identity;
- restore сохраняет identity/history и возвращает state `Unknown`;
- `/api/devices` без archive query остаётся active-only и обратно совместимым;
- `/api/devices/{id}/metrics/history` имеет optional defaults и bounded/even downsampling;
- Dashboard/Web/ITAM/CSV корректно различают active и archived registry;
- API/Agent/Relay runtime-version не hardcoded и берётся из assembly metadata; Web показывает version из health endpoint;
- schema migration `20260820_009_DeviceArchive_0_5_5` и archive index присутствуют.

## Ограничения текущей среды

Полный `dotnet restore/build` API/Agent/Relay не может быть выполнен в этой sandbox-среде: .NET SDK отсутствует, а загрузка SDK binary блокируется окружением. Это ограничение не заменяется статической проверкой и не обозначается как успешная C# компиляция.

Web dependency tree также не установлен локально; поэтому выполняется syntax-level TypeScript transpilation, но не полный `npm install && npm run build`.

Для реальной acceptance на build-host используйте:

```bash
./scripts/verify-release.sh
```

или на Windows:

```powershell
.\scripts\verify-release.ps1
```

Эти scripts требуют доступный .NET 10 SDK и npm registry/cache и выполняют реальный restore/build.
