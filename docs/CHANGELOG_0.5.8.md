> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# Changelog — InfraControl 0.5.8

Дата: 20.08.2026

## Managed Agent / Relay updates

- Добавлен `NodeUpdatePackages` catalog для `Agent/Relay + platform + version` artifacts.
- Поддерживаемые managed-update targets в standalone 0.5.8:
  - Agent `win-x64`;
  - Relay `win-x64`;
  - Relay `linux-x64`.
- Web-раздел `Обновления` показывает текущую/latest version, `Current / Outdated / Updating`, площадку и enabled-state Relay.
- Массовая раскатка выполняется только по реально `Outdated` совместимым узлам, может быть ограничена Site и исключает disabled Relay.
- Download update artifact привязан к конкретным `node identity + packageId + commandId + DispatchToken`.
- Artifact проверяется SHA-256 до extraction.
- ZIP проверяется на path traversal, количество файлов, обязательный executable, compressed/expanded size и запрещённые runtime config/state/credential files.
- Update multipart body ограничен отдельно от software deployment: около 576 MiB request limit при максимальном ZIP 512 MiB; обычный control API остаётся 16 MiB.
- Перед staging Agent/Relay проверяют свободное место.

## Двухфазный update protocol

Последовательность:

`download → SHA verify → stage → server staged ACK → external updater → restart → stability check → apply-status marker → heartbeat target-version → final command confirmation`.

- После staged ACK command остаётся `Running`, а не `Succeeded`.
- Перезапущенный Agent/Relay сначала отправляет heartbeat с реально запущенной версией.
- Пока внешний updater ещё не создал stability marker, новый процесс продлевает lease той же update-команды через `DispatchToken`.
- API принимает успешное завершение только если heartbeat version совпадает с target version из command arguments.
- Update recovery window увеличен до 3 часов, чтобы не пересекаться с двухчасовым local apply-status window и временем reconnect.
- `InstallPackage` recovery увеличен до 135 минут и не меньше допустимого installer runtime.
- Потерянный staged/final HTTP response не создаёт ложный `Succeeded`.
- После подтверждения или явной потери lease очищаются stage/apply/status/temp ZIP.
- Rollback сначала удаляет частично заменённое бинарное дерево, затем восстанавливает backup; старые assemblies не смешиваются с новой версией.
- Хранятся ограниченные rollback backups.

## Queue integrity

- Только одна active `UpdateAgent` command на Device и одна `UpdateRelay` command на Relay.
- Защита реализована одновременно:
  - API pre-check;
  - PostgreSQL advisory transaction lock;
  - partial unique indexes.
- Повторный deploy возвращает/skips контролируемое состояние вместо создания параллельной update-команды.
- Concurrent upload одного `target/platform/version` возвращает `409 Conflict`, а не необработанный unique-constraint `500`.
- Version ordering учитывает prerelease: например, `0.5.8-beta < 0.5.8`.

## Rolling upgrade 0.5.7 → 0.5.8

Self-update отсутствует в бинарниках 0.5.7, поэтому первый переход выполняется installer-скриптами 0.5.8.

- Windows Agent installer:
  - читает старую конфигурацию;
  - создаёт rollback backup;
  - останавливает службу **до** замены бинарников;
  - сохраняет SiteCode и защищённый DPAPI bootstrap;
  - при ошибке восстанавливает старое дерево и службу.
- Windows Relay installer:
  - сохраняет Site/Subnets и явно не переопределённые Relay settings;
  - переиспользует DPAPI bootstrap/SNMP credentials;
  - сохраняет state/known-host/SSH runtime files;
  - останавливает службу до clean replacement;
  - выполняет rollback при ошибке.
- Linux Relay installer:
  - извлекает существующие ServerUrl/SiteCode из systemd unit/конфигурации;
  - отклоняет placeholder endpoint;
  - переиспользует root-only credential files;
  - сохраняет старое install tree + unit;
  - останавливает service до замены executable;
  - EXIT rollback восстанавливает старые файлы/unit и service.
- Relay heartbeat API обратно совместим с пустым heartbeat <=0.5.7; Relay 0.5.8 дополнительно передаёт version/platform/capabilities.
- Update ZIP не содержит `appsettings*.json`, node identity, bootstrap/SNMP или known-host state.

## Configuration / backup security

- Administrator-only `/api/system/config-export` экспортирует площадки, безопасную Relay metadata, Alert Rules, Automation metadata и ITAM fields без user hashes/node secrets.
- Аргументы administrator-only automation actions (`PowerShell`, `Cmd`, `SshCommand` и другие privileged command types) в config export редактируются; пользовательские script/command arguments в экспорт не попадают.
- PostgreSQL и package backup archives получают SHA-256 sidecar-файлы.

## Database

Добавлены migrations:

- `20260820_013_NodeUpdatePackages_0_5_8`;
- `20260820_014_ActiveNodeUpdateUniqueness_0_5_8`.

Baseline-adoption список не расширяется post-baseline таблицами: `NodeUpdatePackages` проверяется после применения migration, поэтому upgrade существующей 0.5.7 DB не блокируется до `013`.

## QA

- Добавлен отдельный `scripts/qa-update-protocol.py`.
- `verify-release.sh` / `verify-release.ps1` проверяют static invariants и managed-update protocol перед build steps.
- Protocol QA проверяет recovery windows, heartbeat-before-confirm, target-version validation, lease refresh, clean rollback, package/command binding, uniqueness и prerelease ordering.

## Security boundary

0.5.8 проверяет SHA-256 artifact и использует TLS + authenticated per-node command-bound delivery. Это защищает целостность относительно server metadata/storage и от выдачи пакета не той leased command.

0.5.8 **не заявляет независимую offline code-signing PKI**. Для отдельного supply-chain root of trust следующий слой должен использовать pinned signing public key в Agent/Relay и detached artifact signature.
