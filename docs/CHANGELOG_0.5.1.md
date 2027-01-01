> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# CompanyMonitor InfraControl 0.5.1

## Исправления надёжности

- Исправлен polling Linux Server: Relay больше не исключает Linux из managed-цикла.
- Успешные SNMP/interface/Linux metric polls обновляют `LastSeenAt`, поэтому сетевое оборудование не становится ложным Offline.
- Presence и Alert workers больше не перезаписывают статусы друг друга: итоговое состояние учитывает reachability и активные incidents.
- Schedule automation выполняется не более одного раза за одну локальную минуту правила.
- CommandRecoveryWorker теперь различает retry-safe и at-most-once команды: `Restart`, `Shutdown`, произвольные PowerShell/CMD/SSH, `ProcessKill` и `InstallPackage` не исполняются повторно при потерянном результате; для long-running package deployment используется отдельный lease 35 минут.
- Зависшие Agent/Relay child-processes завершаются по timeout/cancellation.
- Agent и Relay автоматически проходят повторный enrollment при отклонённой server identity.
- Устаревшие topology links удаляются retention worker через 7 дней.

## Inventory и история

- Windows inventory расширен BIOS/baseboard/CPU/DIMM/physical disks/SMART-like reliability/GPU/monitors/USB/drivers/hotfixes/services/Defender/Firewall/thermal zones.
- Windows edition берётся из реестра; Windows Server автоматически классифицируется как `WindowsServer`.
- `collectedAt` исключён из snapshot hash/diff — неизменившийся ПК больше не генерирует фиктивное изменение каждый inventory cycle.
- Security/Network/Hardware изменения получают отдельные категории; выключение security boolean фиксируется как Critical change.
- Device details API возвращает последний полный snapshot и network interfaces.

## Wake-on-LAN и массовое управление

- Discovery сохраняет CIDR/broadcast; WOL больше не требует ручного предположения `.255`.
- Agent enrollment дедуплицируется с обнаруженным Relay-устройством по MAC/IP.
- Добавлена команда `ConfigureWakeOnLan` для Windows NIC и диагностика `wake_armed`.
- Добавлен `/api/commands/bulk` с лимитом 500 устройств, per-target validation, skip report и Audit Log.
- Web умеет включить все Offline WOL-устройства и выполнять bulk inventory/WOL configuration/restart.

## NMS

- SNMP Printer-MIB supplies коррелируются по OID index, а не по позиции результата; добавлены CMYK supplies.
- IF-MIB данные коррелируются по ifIndex, используется 64-bit HC counter fallback и MAC интерфейса.
- LLDP topology показывает реальные связи линиями между узлами, а таблица — имена устройств вместо GUID.
- `SnmpRefresh` реализован как адресный poll конкретного устройства.
- SSH команды используют только заранее настроенные server-side Relay keys и known_hosts (`accept-new`), а не путь ключа из Web-команды.

## Security/RBAC

- Убраны permissive CORS fallback и небезопасные default secrets; startup отклоняет placeholder JWT/enrollment/admin secrets.
- Enum API contract фиксирован через `JsonStringEnumConverter`.
- Agent/Relay требуют HTTPS по умолчанию; HTTP возможен только через явный `AllowInsecureHttp=true` для тестового стенда.
- Enrollment endpoints rate-limited.
- PasswordHash/AgentSecretHash/Relay SecretHash/StoragePath исключены из JSON.
- Remote command types проходят central allowlist и RBAC validation.
- Package download привязан к конкретным `packageId + commandId` текущей deployment-команды.
- Добавлен Administrator-only user management: `Administrator` / `IT Engineer`, смена пароля, enable/disable, защита последнего Administrator.
- JWT на каждом authenticated request сверяется с текущим enabled/role пользователя: блокировка или смена роли инвалидирует старый токен без ожидания 12 часов.
- Relay state на Windows защищён DPAPI LocalMachine; plaintext state от ранней 0.5.1 автоматически мигрируется.
- Automation rules валидируются до записи, а ошибка одного правила изолируется и не останавливает весь AutomationWorker cycle.
- Software package upload добавлен в Audit Log и удаляет частичный файл при server-side ошибке.
- Расширен Audit Log для bulk commands, user management, alert acknowledgement/rules, automation, package upload и software deployment.
- Production Nginx маршрутизирует `/api` напрямую на API; rate-limit/Audit client IP берётся из proxy headers только при явном `Proxy:TrustClientIpHeaders=true`.

## ITAM

- `AssetRecord` получил полноценный CRUD с server-side validation, уникальной привязкой одного Device к одному активу и lifecycle status validation.
- Web-форма позволяет привязать актив к обнаруженному устройству, вести ответственного, отдел, помещение, покупку, гарантию и metadata.
- Добавлен authenticated `assets.csv`; update/delete активов фиксируются в Audit Log, delete требует Administrator.

## Web

- Карточка устройства показывает latest inventory, disk health, Defender, WOL/broadcast и сетевые интерфейсы.
- CSV export выполняется через authenticated download helper.
- Alert UI позволяет создавать/включать правила и задавать duration/severity.
- Automation UI поддерживает все trigger kinds: Offline/Online/Alert/Inventory/Metric/Schedule.
- Printer UI показывает Black/Cyan/Magenta/Yellow и ручной SNMP refresh.
- Software deployment поддерживает authenticated upload, массовый выбор targets и silent args.
- Добавлен Administrator-only раздел пользователей.

- Web top-level dependencies больше не используют `latest`: версии Vite/TypeScript/plugin/types зафиксированы в `package.json`.

## Известное ограничение проверки

В artifact runtime отсутствует .NET SDK и Docker, поэтому фактический `dotnet build`/container integration/Windows service runtime здесь не выполнялись. Выполнены структурный QA, JSON/XML/shell validation и TypeScript syntax transpilation. Перед production rollout требуется build/test matrix из `docs/QA_RESULT_2026-08-19.md`.
