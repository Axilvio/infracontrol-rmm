> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# QA — CompanyMonitor InfraControl 0.5.8

Дата: 20.08.2026

## Итог

Доступный в sandbox release-gate для исходного artifact 0.5.8 завершён успешно. Релиз допускается к упаковке как **source release**, но не помечается как runtime-скомпилированный/интеграционно проверенный: в среде нет .NET 10 SDK, PowerShell и Docker daemon.

## Выполненные проверки

| Проверка | Результат |
|---|---|
| `scripts/qa-static.py` | PASS |
| `scripts/qa-update-protocol.py` | PASS |
| Python compile QA scripts | PASS |
| JSON parse | 6/6 PASS |
| XML/csproj parse | 3/3 PASS |
| `docker-compose.yml` YAML parse | PASS |
| `bash -n` shell scripts | 5/5 PASS |
| TypeScript compiler API syntax parse | 20/20 TS/TSX PASS |
| C# lexical/structure guard | 33/33 PASS |
| TODO/FIXME/HACK scan | PASS |
| version alignment (`VERSION`, Directory.Build.props, Web package) | 0.5.8 PASS |
| historical release changelog/QA 0.5.1–0.5.7 | 11/11 byte-for-byte PASS |

После freeze дерева дополнительно проходят `MANIFEST.sha256` (**108 content-файлов**), ZIP CRC и embedded-manifest verification; итоговые значения фиксируются при упаковке release artifact.

## Managed update protocol

Отдельный `qa-update-protocol.py` проверяет следующие инварианты:

- `UpdateAgent` / `UpdateRelay` имеют recovery window не менее 3 часов;
- `InstallPackage` recovery не короче допустимого двухчасового installer runtime;
- после restart Agent/Relay сначала отправляет heartbeat текущей версии;
- staged update lease продлевается, пока внешний updater ещё не создал stability marker;
- успешный command result принимается API только при совпадении heartbeat version с target artifact version;
- update artifact скачивается только по matching node + packageId + commandId + DispatchToken;
- artifact проверяется SHA-256;
- clean replacement/rollback не смешивает старые и новые assemblies;
- после terminal confirmation удаляются staging/apply/status/temp artifacts;
- active update uniqueness обеспечивается PostgreSQL indexes/API lock;
- prerelease version ordering не считает `beta` новее соответствующего stable release;
- update packaging исключает runtime configuration/state/credential files.

## Исправления, найденные во время 0.5.8 QA

До freeze были дополнительно устранены:

1. update recovery 35 минут конфликтовал с двухчасовым apply-status window — увеличен до 3 часов;
2. сервер мог подтвердить update до доказательства реально запущенной target-version — добавлена heartbeat/version validation;
3. после restart staged command могла потерять lease до stability marker — добавлен lease refresh;
4. rollback Relay мог смешать backup с частично новым install tree — replacement/rollback сделаны clean;
5. временные stage/apply/status ZIP могли оставаться после terminal state — добавлен cleanup;
6. Windows manual upgrade заменял файлы до остановки Windows Service — installer переведён на backup → stop → replace → rollback;
7. Linux manual upgrade копировал executable при работающем systemd service — добавлены stop-before-copy и EXIT rollback;
8. update upload наследовал слишком широкий 2 GiB software body limit — выделен отдельный request limit;
9. concurrent duplicate update artifact мог закончиться unique-constraint `500` — возвращается контролируемый `409`;
10. массовая раскатка могла охватывать все площадки — добавлен Site scope и выбор только `Outdated` nodes;
11. non-secret config export сериализовал privileged automation `ActionsJson` целиком — PowerShell/CMD/SSH/admin-only action arguments теперь редактируются.

## Что не проверено в sandbox

Следующее **не выдаётся за проверенное**:

- `dotnet restore` / `dotnet build` API, Agent и Relay;
- фактическая Windows Service установка/upgrade/rollback;
- выполнение PowerShell installer/updater scripts через `pwsh`/Windows PowerShell;
- Linux systemd service replacement/rollback на реальном host;
- EF/PostgreSQL migrations `013/014` против реальной копии 0.5.7 database;
- multi-replica API execution с PostgreSQL advisory locks;
- полный npm/Vite build с установленным dependency tree;
- Docker Compose runtime и reverse-proxy integration;
- реальный rolling upgrade 0.5.7 → 0.5.8;
- simulated network-loss/reboot во всех фазах self-update.

Причина: в текущем runtime отсутствуют .NET SDK, `pwsh` и Docker daemon; бинарная загрузка SDK ранее блокировалась средой.

## Проверка на build-host

После распаковки на полноценной build-машине выполнить:

Windows:

```powershell
.\scripts\verify-release.ps1
```

Linux:

```bash
./scripts/verify-release.sh
```

Verification scripts последовательно запускают static/update protocol QA, .NET restore/build, Agent/Relay build, Web dependency/build и Docker Compose validation при наличии соответствующих инструментов.

## Release classification

0.5.8 после manifest/ZIP verification считается **проверенным source artifact**. Перед production rollout обязателен полноценный build-host pass и тест первого перехода на копии инфраструктуры/БД.
