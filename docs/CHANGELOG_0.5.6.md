> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# Changelog — InfraControl 0.5.6

## Надёжность нескольких API-реплик

- Presence, Alert, Automation, Retention и CommandRecovery workers получили PostgreSQL session advisory leases.
- В один момент времени один тип фонового цикла выполняется только одной API-репликой.
- Lease освобождается до возврата PostgreSQL connection в pool.
- Retention при проигрыше lease ждёт обычный шестичасовой интервал и не создаёт повторную тяжёлую очистку через 30 секунд.

## Durable Automation

- Убраны глобальные `.Take(5000)` / `.Take(10000)`, из-за которых массовые AlertOpened/InventoryChanged события могли теряться после продвижения cursor.
- Event windows читаются постранично по детерминированной сортировке `timestamp + id`.
- MetricThreshold обрабатывает кандидатов device-batches без глобального ограничения количества метрик/устройств.
- Persisted event cursor хранит 15-минутный overlap: поздний commit AlertIncident или InventoryChange с client timestamp до 10 минут в прошлом будет повторно прочитан следующим циклом.
- Повторное чтение безопасно благодаря unique `AutomationRun(AutomationRuleId, TriggerKey)`.

## ITAM lifecycle

- Исправлен schema mismatch: `AssetRecord.ArchivedAt/ArchivedBy` существовали в модели, но отсутствовали в migration chain.
- Добавлена migration `20260820_010_AssetArchive_0_5_6` и индекс `IX_Assets_ArchivedAt`.
- ITAM получил soft archive/restore вместо немедленного hard delete.
- Permanent delete разрешён Administrator только для уже архивного актива.
- Архивирование фиксирует actor/time и переводит lifecycle в `Retired`, если актив не `Disposed`.
- Web получил активный/архивный режим ITAM, Restore, подтверждение permanent delete и отдельный `assets-archive.csv`.
- CSV содержит `ArchivedAt/ArchivedBy` и сохраняет связь с архивным Device.

## RBAC удалённых команд

- IT Engineer больше не получает arguments/result произвольных Administrator-команд PowerShell/CMD/SSH/deployment через Device details или `/commands/{id}`.
- Privileged command details выдаются через RBAC-aware projection.
- IT Engineer не может отменить queued privileged command, созданную Administrator/automation.

## Relay ingest

- Удалено тихое `.Distinct().Take(4096)` для metrics/interfaces/links.
- Oversized cardinality теперь явно возвращает `400`, а не сохраняет неполный набор данных без предупреждения.
- Существующие общие row caps остаются fail-fast.

## Стабильность inventory snapshots

- Windows Agent сортирует drives, network interfaces/IP/gateway/DNS, physical disks, CPU, RAM DIMM, disks, GPU, monitors, USB, drivers, hotfixes, services и firewall profiles перед сериализацией.
- Installed software получает стабильную сортировку `Name → Version → Publisher` после dedup.
- Это уменьшает ложные InventoryChange только из-за изменившегося порядка CIM/registry/network enumeration.

## QA

В `qa-static.py` добавлены regression-инварианты для advisory worker leases, durable automation pagination/overlap, ITAM archive migration/UI, privileged command redaction/cancel RBAC, fail-fast Relay cardinality и deterministic Agent inventory ordering.
