> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# Changelog — InfraControl 0.5.5

Дата: 20.08.2026

## Device lifecycle

- Добавлены `Device.ArchivedAt` и `Device.ArchivedBy`.
- `POST /api/devices/{id}/archive` доступен только Administrator.
- Archive атомарно отменяет незавершённые `Queued/Dispatched/Running` команды, очищает dispatch token, фиксирует причину и закрывает открытые incidents.
- `POST /api/devices/{id}/restore` возвращает узел в active registry со state `Unknown`; Agent identity, inventory, metrics, changes, commands и Audit сохраняются.
- Presence, Alert и Automation workers исключают archive devices.
- Topology/printers/software deployment/обычный Device list работают только с active devices.
- Agent heartbeat/snapshot/command/download/lease/result отвергают archived identity (`410 Gone`).
- Relay ingest принимает только active devices; discovery видит archived matches, но не создаёт дубль и не изменяет архивную запись.
- Agent enrollment запрещает изменение archived identity через AgentId, MAC, hostname или IP fallback до явного Restore.

## Web / reports

- В `Устройства` добавлены отдельный archive view и Restore.
- Перед archive показывается подтверждение с предупреждением об отмене незавершённых команд.
- Dashboard показывает количество archived devices.
- Добавлен CSV archive export (`/api/reports/devices.csv?archived=true`).
- ITAM загружает active + archived registry, поэтому исторические asset→device связи остаются читаемыми.
- Software deployment возвращает отдельную причину `Device archived` для skipped targets.

## Observability

- Добавлен `GET /api/devices/{id}/metrics/history`.
- В Device card появились SVG history charts без дополнительной chart dependency.
- Периоды UI: 6h / 24h / 3d / 7d.
- Windows/Linux: CPU, RAM, minimum disk-free %, ping latency.
- Printer: black toner, error count, ping latency.
- Server-side sampling ограничивает ключи/окно/число output points; при raw cap выбирается свежий край окна, после чего series равномерно downsampled с сохранением первой/последней точки.

## Version consistency

- API/Agent/Relay runtime-version берётся из `AssemblyInformationalVersionAttribute`/assembly version.
- Web получает фактическую server version из `/health/ready` и больше не показывает вручную продублированную константу.
- `VERSION`, `Directory.Build.props` и Web package version остаются единым release-source и проверяются QA.

## Database

Новая forward migration:

```text
20260820_009_DeviceArchive_0_5_5
```

Добавляет:

```text
Devices.ArchivedAt
Devices.ArchivedBy
IX_Devices_ArchivedAt
```

Standalone migration rules и ограничения production merge описаны в `DATABASE_MIGRATIONS.md`.

## Regression fixes, найденные при разработке 0.5.5

- `GET /api/devices` archive selector сделан nullable/optional: старые Web/API callers без `archived=` не получают ошибку binding и продолжают видеть active registry.
- Archive enrollment guard применяется после всех fallback-способов matching, а не только AgentId/MAC.
- Metric history больше не делает ascending `Take(15000)`, который на длинном окне оставлял старую часть данных и терял самые свежие samples.
