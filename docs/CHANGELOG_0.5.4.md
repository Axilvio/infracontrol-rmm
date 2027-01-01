> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# Changelog — InfraControl 0.5.4

## Command delivery / RMM reliability

- Command recovery переведён на conditional atomic `ExecuteUpdateAsync`; recovery больше не может перезаписать поздно завершившуюся команду через tracked entity.
- Agent и Relay long-running commands переводятся в `Running` и продлевают server lease heartbeat каждые 30 секунд.
- Heartbeat привязан к текущему `DispatchToken`; `409/403/401` означает подтверждённую потерю lease и отменяет локальное выполнение.
- После подтверждённой потери lease stale result не отправляется повторно; race на final result обрабатывается как ожидаемое отклонение, а не как fault всего polling cycle.
- Generic command API отделён от software deployment: `InstallPackage` нельзя поставить в очередь без package binding.
- Server-side argument validation добавлена для process/service/shell command families.
- Windows Agent получил read-only `ProcessList` / `ServiceList`; Device Web UI позволяет запросить списки и затем управлять процессом/службой.
- PowerShell/CMD/SSH и deployment считаются privileged actions и требуют `Administrator`, включая Automation rules.

## Agent / Relay resilience and trust

- Первичная регистрация и reconnect Agent/Relay больше не завершают BackgroundService при временно недоступном API; используется exponential retry/backoff с jitter.
- Agent и Relay bootstrap credentials разделены на `AGENT_ENROLLMENT_TOKEN` и `RELAY_ENROLLMENT_TOKEN`; одинаковые secrets отклоняются startup validation.
- Rotation/перенос существующего managed Agent требует persisted `ExistingAgentId + current AgentSecret`; bootstrap token + MAC/hostname не могут перехватить уже managed Device.
- Rotation/перенос существующего Relay требует persisted `RelayId + current RelaySecret`; после proof допускается изменение Site/Name, bootstrap token сам по себе не может ротировать существующую identity.
- Disabled Relay не re-enroll до явного включения администратором; старая DPAPI/root-only identity сохраняется до успешного re-enrollment и не уничтожается при временном отказе API.
- Relay SNMP community вынесена из plaintext `appsettings.json`: DPAPI LocalMachine на Windows и owner-only `0600` credential file на Linux.
- Relay state/bootstrap/SNMP writes выполняются атомарно.

## NMS / network monitoring

- Relay CIDR settings валидируются до старта; discovery и managed polling имеют bounded concurrency.
- Добавлен отдельный reachability poll (~30 сек): ICMP + TCP fallback, `reachable`/latency metrics и более быстрый unmanaged-device presence state.
- `Ping.SendPingAsync` приведён к документированным .NET 10 cancellable overloads `TimeSpan + CancellationToken` во всех трёх местах.
- Успешный heartbeat/discovery обновляет reachability, но не сбрасывает `Warning`, `Critical` или `Maintenance` напрямую.
- Printer polling декодирует `hrPrinterStatus` и `hrPrinterDetectedErrorState`: paper jam, no paper, no toner, door open, offline, service requested и другие стандартные состояния.
- Relay discovery/metrics/interfaces/LLDP ingest ограничен по cardinality и обрабатывается batch-операциями.

## Alerts / automation

- Maintenance state подавляет threshold/offline incidents и remediation automation; открытый threshold incident для maintenance Device закрывается.
- Alert metric evaluation больше не использует глобальный `.Take(50000)`, который мог пропустить часть устройств на длинных duration-window. Обработка идёт bounded device batches без глобального усечения истории.
- Existing durable Automation checkpoints/idempotency сохраняются; stored actions повторно валидируются непосредственно перед исполнением.

## API / storage / security

- Readiness проверяет PostgreSQL и writable package storage с минимальным резервом свободного места.
- Большой request body разрешён только для package upload; control-plane JSON имеет отдельный ограниченный лимит.
- MSI/EXE upload проверяет extension, basic file signature, SHA-256 и наличие свободного пространства под файл + reserve.
- Agent/Relay ingest валидирует timestamp, MAC/IP, metric finite values и explicit batch limits.
- Reverse-proxy trust default сужен до dedicated Docker gateway `172.31.240.1/32`; production Nginx использует TLS 1.2/1.3.
- Unknown login user проходит dummy password hashing для снижения username timing leakage.
- `/api/system/status` показывает central diagnostics: package storage, stale Agents/Relays, failed commands/automations и oldest queued command.

## Database / migrations

- Добавлена migration `20260820_008_OperationalIndexes_0_5_4` для command/relay/alert hot paths.
- `SchemaMigrator` сериализует migration через PostgreSQL advisory lock, чтобы параллельные API replicas не применяли одну migration одновременно.
- Adoption unversioned baseline теперь проверяет structural fingerprint обязательных колонок 0.5.2, а не только имена таблиц.
- Удалено случайное unmigrated поле `RelayNode.AuthVersion`; `AuthVersion` остаётся только у `UserAccount`, где оно покрыто migration 007.

## Web / operations

- Infrastructure page показывает central diagnostics вместе с Site/Relay состоянием.
- Device card содержит Windows management actions: Lock, Defender scan, Windows Update scan, gpupdate, DNS flush, service/process controls и Admin-only PowerShell/CMD console.
- Printer page показывает декодированные printer errors/status.

## Release QA

- `qa-static.py` дополнен regression-инвариантами для command lease, Agent/Relay identity rotation, baseline fingerprint, .NET 10 Ping overload и alert non-truncation.
- Реальный `dotnet build` в artifact sandbox не выполнен: .NET SDK отсутствует, sandbox блокирует загрузку SDK binary archive. Для build-host остаются `scripts/verify-release.ps1` и `scripts/verify-release.sh`.
