[English version](NOTIFICATIONS.md)

# Внешние уведомления — InfraControl 0.5.9

InfraControl 0.5.9 поддерживает внешние уведомления для событий открытия и закрытия Alert Incident через **Telegram Bot API** и **generic HTTPS Webhook**.

## Модель доставки

Alert transition и запись в `NotificationOutbox` сохраняются одной транзакцией. Отдельный `NotificationWorker` доставляет события асинхронно и выполняется только на одной API-реплике через PostgreSQL advisory lease.

Доставка имеет семантику **at-least-once**: при аварийном завершении API после успешного HTTP-запроса, но до фиксации `Sent` в PostgreSQL, одно событие может быть доставлено повторно. Для дедупликации принимающая сторона должна использовать стабильный `X-InfraControl-Event-Id`/`eventId`.

Retry policy: 30 секунд → 2 минуты → 10 минут → 30 минут → 1 час → 3 часа → 6 часов. После восьмой неудачной попытки запись переходит в `DeadLetter`; Administrator может запустить повторную доставку из Web.

## Master key

Credentials каналов не хранятся plaintext в PostgreSQL. Используется AES-256-GCM с master key вне БД.

Сгенерировать ключ:

```bash
openssl rand -base64 32
```

В `.env`:

```text
NOTIFICATION_MASTER_KEY=<Base64 32 random bytes>
NOTIFICATION_PREVIOUS_MASTER_KEY=
ALLOW_PRIVATE_NOTIFICATION_TARGETS=false
```

`NOTIFICATION_MASTER_KEY` нужно резервировать отдельно от PostgreSQL backup. Один dump БД без этого ключа **не позволяет восстановить Telegram/Webhook credentials**.

Если current key отсутствует, основной мониторинг/Alert Engine продолжают работать, но создание/изменение каналов блокируется, а существующие pending delivery остаются в outbox до восстановления ключа.

## Ротация ключа

1. Сохранить старый current key.
2. Сгенерировать новый 32-byte key.
3. Установить новый в `NOTIFICATION_MASTER_KEY`.
4. Временно установить старый в `NOTIFICATION_PREVIOUS_MASTER_KEY`.
5. Перезапустить API.
6. В Web → `Уведомления` выполнить `Завершить ротацию ключа`.
7. Проверить тестовую доставку по каждому каналу.
8. Удалить `NOTIFICATION_PREVIOUS_MASTER_KEY` и снова перезапустить API.

Rekey выполняется транзакционно: если хотя бы один channel config не расшифровывается current/previous key, изменения не фиксируются.

## HTTPS Webhook

Webhook URL обязан использовать `https://`. Redirects отключены.

Перед TCP connect сервер сам выполняет DNS resolution и проверяет каждый адрес. По умолчанию запрещены:

- localhost/loopback;
- link-local;
- multicast/unspecified;
- RFC1918 IPv4;
- CGNAT `100.64.0.0/10`;
- IPv6 ULA;
- IPv4-mapped IPv6 варианты этих адресов.

Если webhook действительно расположен в приватной сети, это нужно включить явно:

```text
ALLOW_PRIVATE_NOTIFICATION_TARGETS=true
```

Такой режим следует использовать только если внешний API-сервер должен иметь сетевой доступ к указанной private infrastructure.

### Webhook headers

Всегда отправляются:

```text
Content-Type: application/json
X-InfraControl-Event-Id: <stable event UUID>
User-Agent: InfraControl-Notifier/1.0
```

Опционально можно задать Bearer token.

Для проверки подлинности можно задать `hmacSecret`. Тогда InfraControl вычисляет HMAC-SHA256 над **точными UTF-8 bytes JSON body** и добавляет:

```text
X-InfraControl-Signature: sha256=<lowercase hex digest>
```

Принимающая сторона должна сравнивать подпись constant-time способом.

Пользовательские headers не могут переопределять Host, Content-Length, Authorization, Proxy-Authorization, framing/hop-by-hop headers и `X-InfraControl-*` подпись/event id.

## Payload

Schema identifier:

```text
InfraControl.AlertNotification.v1
```

Основные поля:

```json
{
  "schema": "InfraControl.AlertNotification.v1",
  "eventId": "...",
  "eventKind": "AlertOpened",
  "eventAt": "2026-08-20T...Z",
  "incidentId": "...",
  "alertRuleId": "...",
  "deviceId": "...",
  "siteId": "...",
  "deviceName": "PC-01",
  "ipAddress": "192.0.2.10",
  "deviceKind": "WindowsPc",
  "severity": "Critical",
  "title": "...",
  "description": "...",
  "openedAt": "...",
  "resolvedAt": null
}
```

На закрытии `eventKind` имеет значение `AlertResolved`.

## Telegram

Создайте bot token через Telegram Bot API и укажите `chatId`. InfraControl отправляет plain-text сообщение без `parse_mode`, поэтому alert title/description не интерпретируются как Markdown/HTML.

Bot token и chat ID входят в зашифрованный channel config и не возвращаются через API/Web после сохранения.

## Backup и config export

`/api/system/config-export` содержит только безопасные metadata каналов и bindings. Telegram token, Bearer/HMAC secrets и encrypted config blob в экспорт не попадают.

Для полного disaster recovery нужны:

1. PostgreSQL backup;
2. `NOTIFICATION_MASTER_KEY` из отдельного secret backup;
3. при незавершённой ротации — также temporary previous key.
