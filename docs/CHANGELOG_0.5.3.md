> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# Changelog — CompanyMonitor InfraControl 0.5.3

Дата: 2026-08-20

## Надёжность удалённых команд

- Добавлен атомарный `CommandLeaseService` на conditional `ExecuteUpdateAsync`.
- Параллельные poll-запросы Agent/Relay больше не могут штатно получить одну queued-команду одновременно.
- Каждая выдача команды получает новый случайный `DispatchToken`.
- Agent и Relay возвращают token вместе с результатом; API принимает результат только от текущей активной выдачи.
- Поздний ответ от истёкшей/повторно выданной попытки возвращает conflict и не завершает новую попытку.
- Retry-safe recovery очищает старый dispatch token перед повторной постановкой в очередь.
- Потенциально неидемпотентные команды сохраняют at-most-once политику.
- Добавлена безопасная отмена команды, пока она находится в `Queued`; cancellation и result completion выполняются conditional atomic UPDATE без read/write race.
- Package download теперь связан одновременно с `device + packageId + commandId + dispatchToken`.

## Automation durability

- Состояние automation triggers больше не хранится только в памяти API.
- Добавлена таблица `AutomationCheckpoints`.
- Добавлен `AutomationRun.TriggerKey` и уникальный idempotency barrier.
- После перезапуска API alert/inventory cursors продолжаются с сохранённой позиции.
- Schedule trigger не выполняет один и тот же временной slot повторно после restart.
- Metric threshold хранит edge-state отдельно для `rule + device`.
- Добавлен `siteId` filter для automation rules и выбор площадки в Web.
- Ошибка одного automation rule изолирована от остальных правил.

## Alerts

- Alert Engine переведён с N+1 запросов на пакетную загрузку metrics/incidents.
- Disabled/deleted rule автоматически закрывает оставшиеся active incidents.
- При смене `DeviceKind` несовместимые incidents закрываются.
- Добавлена DB-гарантия: не более одного unresolved incident для `rule + device`.
- Добавлен nullable `AlertRule.SiteId` и фильтрация rules по площадке.
- Web Alerts получил выбор площадки для просмотра и создания правил.
- API `/api/alerts` поддерживает `siteId`.

## PostgreSQL / retention

- Добавлены forward migrations 0.5.3 поверх standalone baseline 0.5.2:
  - `20260820_002_CommandLeaseToken_0_5_3`;
  - `20260820_003_AutomationDurability_0_5_3`;
  - `20260820_004_AlertIntegrity_0_5_3`;
  - `20260820_005_TimeIndexes_0_5_3`;
  - `20260820_006_AlertSiteScope_0_5_3`;
  - `20260820_007_UserAuthVersion_0_5_3`.
- Добавлены отдельные time indexes для retention/event scans: snapshots, metrics, inventory changes, commands, incidents, LLDP links, automation runs/checkpoints.
- Retention теперь очищает также completed commands, automation runs, resolved incidents, Audit и устаревшие checkpoints.
- Сроки хранения вынесены в `Retention:*Days`.

## Authentication / hardening

- JWT теперь проверяет `issuer`, `audience`, signature и lifetime.
- Добавлен `UserAccount.AuthVersion`: смена пароля/роли/Enabled немедленно отзывает ранее выданные JWT.
- При каждом authenticated request сохраняется проверка текущего enabled-user и роли в БД.
- Maintenance state больше не перезаписывается Agent heartbeat или Relay discovery.
- Site deletion блокируется, пока Site используется Relay, Device, Alert rule или Automation rule.

## Build / release

- `Directory.Build.props` обновлён до 0.5.3.
- Убран `LangVersion=preview`.
- Включён deterministic build.
- Добавлен `global.json` для .NET 10 feature band.
- Добавлены `scripts/verify-release.sh` и `scripts/verify-release.ps1` для полного build/QA на целевой build-машине.
- `qa-static.py` расширен regression-инвариантами 0.5.3.
- Web top-level dependencies остаются зафиксированными точными версиями; `package-lock.json` в текущей artifact-среде получить нельзя из-за недоступного npm registry.

## Ограничение QA среды

Официальная страница Microsoft подтверждает доступность .NET SDK 10.0.302, но текущая sandbox-среда запрещает загрузку SDK gzip и не имеет внешнего DNS из container runtime. Поэтому настоящий `dotnet restore/build` этого artifact должен быть выполнен через `verify-release.ps1` или `verify-release.sh` на целевой build-машине до production deployment.
