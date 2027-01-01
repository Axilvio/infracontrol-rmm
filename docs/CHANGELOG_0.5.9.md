> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# Changelog — InfraControl 0.5.9

Дата: 2026-08-20

## External notifications

- Добавлены Telegram Bot API и generic HTTPS Webhook notification channels.
- Alert Rule может отдельно маршрутизировать `AlertOpened` и `AlertResolved` в выбранные каналы.
- Добавлены `NotificationChannels`, `AlertNotificationBindings` и durable `NotificationOutbox`.
- Incident transition и outbox intent фиксируются в одной explicit PostgreSQL transaction.
- Outbox insert использует `ON CONFLICT ("DedupKey") DO NOTHING`, поэтому конкурентное закрытие одного incident не ломает транзакцию unique violation.
- `NotificationWorker` сериализован между API replicas PostgreSQL advisory lease.
- Retry/backoff ограничен восемью попытками; дальнейшая ошибка переводит delivery в `DeadLetter`.
- Administrator может просматривать delivery history и повторно запускать DeadLetter из Web.
- Stable `eventId`/`X-InfraControl-Event-Id` позволяет consumer дедуплицировать at-least-once delivery.

## Notification credential security

- Channel credentials шифруются AES-256-GCM master key вне PostgreSQL.
- `NOTIFICATION_MASTER_KEY` обязан быть Base64 ровно 32 случайных bytes.
- Добавлен temporary `NOTIFICATION_PREVIOUS_MASTER_KEY` и транзакционный rekey всех channel credentials.
- Previous key без current key и одинаковые current/previous keys отклоняются fail-fast.
- Channel config/Telegram token/Bearer/HMAC secrets не сериализуются через API и не попадают в Administrator config export.
- Добавлена отдельная operational documentation `docs/NOTIFICATIONS.md`.

## Webhook hardening

- Webhook принимает только absolute HTTPS URL без embedded user info.
- HTTP redirects отключены.
- DNS разрешается непосредственно перед connect, соединение выполняется с уже проверенным IP.
- По умолчанию блокируются loopback, link-local, RFC1918, CGNAT, IPv6 ULA, multicast/unspecified и IPv4-mapped локальные addresses.
- Private webhook targets требуют явного `ALLOW_PRIVATE_NOTIFICATION_TARGETS=true`.
- Custom headers ограничены количеством/размером и не могут переопределять Host, Authorization, Proxy-Authorization, framing/hop-by-hop и `X-InfraControl-*` headers.
- Опционально поддерживаются Bearer token и HMAC-SHA256 signature `X-InfraControl-Signature`.
- HMAC secret при использовании должен быть не короче 16 символов.

## Alert lifecycle integration

`AlertResolved` notification создаётся не только при обычном восстановлении метрики, но и при контролируемом закрытии incident через:

- Maintenance;
- bulk Maintenance;
- Device archive;
- удаление Alert Rule.

Удаление notification channel переводит его ещё pending deliveries в `DeadLetter`, а не теряет их молча.

## Web / diagnostics

- Добавлена Administrator page `Уведомления`.
- Создание, включение/выключение, тест, replacement credentials и удаление каналов.
- UI для rule/channel open/resolve bindings.
- Delivery history и DeadLetter retry.
- UI для завершения current/previous key rotation.
- Исправлен stale polling closure: background refresh больше не сбрасывает выбранный Alert Rule.
- Замена credentials сохраняет существующий enabled/disabled state канала.
- Infrastructure diagnostics показывают pending notifications, DeadLetter за 24 часа и состояние current/previous encryption keys.

## Database / retention

- Migration `20260820_015_NotificationOutbox_0_5_9`.
- Unique outbox dedup index.
- Due-delivery index `State + NextAttemptAt`.
- Notification delivery retention по умолчанию 90 дней для `Sent/DeadLetter`; pending rows автоматически не удаляются.
- Notification tables намеренно не включены в 0.5.2 baseline fingerprint и создаются только forward migration `015`.

## QA

- Добавлен `scripts/qa-notification-protocol.py`.
- Verification scripts расширены до восьми этапов и запускают notification protocol checks отдельно от общего static QA.
