> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# Changelog — InfraControl 0.5.7

## Timed Maintenance

- `Device` получил `MaintenanceStartedAt`, `MaintenanceUntil`, `MaintenanceReason`, `MaintenanceBy`.
- Maintenance может быть бессрочным или иметь срок до 365 дней.
- PresenceWorker автоматически завершает просроченное окно и в том же цикле пересчитывает фактический статус устройства.
- Автоматическое завершение фиксируется в Audit как `device.maintenance-expired` с причиной, автором и прежним сроком.
- При ручном старте Maintenance открытые incidents устройства закрываются немедленно, а не ждут следующего AlertWorker cycle.
- Ручные операции используют отдельные audit actions `device.maintenance-start` / `device.maintenance-end`.
- Добавлена bulk-операция до 500 устройств с общей причиной и сроком.
- Web поддерживает 1/4/8/24/72/168 часов либо бессрочное обслуживание и показывает срок/причину/автора.
- Dashboard/System Diagnostics показывают активные Maintenance и количество окон, истекающих в течение часа.

## Транзакционность lifecycle

- Maintenance start теперь атомарно сохраняет состояние устройства и закрывает текущие incidents в одной DB transaction.
- Device archive аналогично атомарно сохраняет archive state, отменяет outstanding commands и закрывает incidents.
- Restore очищает остаточные maintenance metadata.

## Relay administration

- При административном `Enabled: true → false` Relay все его `Queued/Dispatched/Running` команды атомарно переводятся в `Cancelled`.
- В Audit записывается фактическое `cancelledOutstandingCommands`.
- Повторное включение Relay не восстанавливает уже отменённые команды.

## Alert acknowledgement

- `AlertIncident` получил `AcknowledgedAt` и `AcknowledgedBy`.
- ACK endpoint идемпотентен: повторное подтверждение уже подтверждённого incident возвращает success без перезаписи первоначального actor/time.
- Web показывает, кто и когда подтвердил incident.
- Добавлен переключатель активных оповещений и полной истории, включая resolved incidents.

## Schema

Добавлены forward migrations:

- `20260820_011_TimedMaintenance_0_5_7`;
- `20260820_012_AlertAcknowledgement_0_5_7`.

Schema validation проверяет новые maintenance/acknowledgement колонки и `IX_Devices_MaintenanceUntil`.

## QA

`qa-static.py` расширен regression-инвариантами для timed/bulk maintenance, automatic expiry, immediate incident resolution, transaction boundary, Relay-disable cancellation, acknowledgement actor/time и соответствующего Web UI.
