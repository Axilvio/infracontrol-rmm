[Русская версия](NOTIFICATIONS.ru.md)

# External notifications — InfraControl 0.5.9

InfraControl 0.5.9 supports external notifications for opening and closing Alert Incidents through the **Telegram Bot API** and **generic HTTPS Webhook**.

## Delivery model

The alert transition and the `NotificationOutbox` row are saved in one transaction. A separate `NotificationWorker` delivers events asynchronously, and a PostgreSQL advisory lease limits delivery to a single API replica.

Delivery is **at-least-once**: if the API crashes after a successful HTTP request but before recording `Sent` in PostgreSQL, the same event may be delivered again. Receivers must use the stable `X-InfraControl-Event-Id` / `eventId` to deduplicate.

Retry policy: 30 seconds → 2 minutes → 10 minutes → 30 minutes → 1 hour → 3 hours → 6 hours. After the eighth unsuccessful attempt, the row becomes `DeadLetter`; an Administrator can retry delivery in the Web console.

## Master key

Channel credentials are not stored in plaintext in PostgreSQL. AES-256-GCM uses a master key external to the database.

Generate a key:

```bash
openssl rand -base64 32
```

In `.env`:

```text
NOTIFICATION_MASTER_KEY=<Base64 32 random bytes>
NOTIFICATION_PREVIOUS_MASTER_KEY=
ALLOW_PRIVATE_NOTIFICATION_TARGETS=false
```

Back up `NOTIFICATION_MASTER_KEY` separately from the PostgreSQL backup. A database dump alone **cannot restore Telegram/Webhook credentials** without this key.

If the current key is absent, core monitoring and Alert Engine continue but channel creation and modification are blocked, and pending deliveries remain in the outbox until the key is restored.

## Key rotation

1. Save the old current key.
2. Generate a new 32-byte key.
3. Set the new key in `NOTIFICATION_MASTER_KEY`.
4. Temporarily set the old one in `NOTIFICATION_PREVIOUS_MASTER_KEY`.
5. Restart the API.
6. In Web → Notifications, complete key rotation.
7. Test delivery for each channel (authorized recipient only).
8. Remove `NOTIFICATION_PREVIOUS_MASTER_KEY` and restart the API again.

Rekey is transactional: if any channel config cannot be decrypted with current/previous key, changes are not committed.

## HTTPS Webhook

The webhook URL must use `https://`. Redirects are disabled.

Before TCP connect, the server resolves DNS and validates each address. These are blocked by default:

- localhost/loopback;
- link-local;
- multicast/unspecified;
- RFC1918 IPv4;
- CGNAT `100.64.0.0/10`;
- IPv6 ULA;
- IPv4-mapped IPv6 variants of those addresses.

For a deliberately approved webhook on a private network, enable explicitly:

```text
ALLOW_PRIVATE_NOTIFICATION_TARGETS=true
```

Use only if the API server must access that specific private infrastructure; restrict egress separately.

### Webhook headers

Always sent:

```text
Content-Type: application/json
X-InfraControl-Event-Id: <stable event UUID>
User-Agent: InfraControl-Notifier/1.0
```

A Bearer token is optional.

To authenticate the request, configure `hmacSecret`. InfraControl calculates HMAC-SHA256 over the **exact UTF-8 bytes of the JSON body** and adds:

```text
X-InfraControl-Signature: sha256=<lowercase hex digest>
```

The receiver should compare signatures in constant time.

Custom headers cannot override Host, Content-Length, Authorization, Proxy-Authorization, framing/hop-by-hop headers, or the `X-InfraControl-*` signature/event ID.

## Payload

Schema identifier:

```text
InfraControl.AlertNotification.v1
```

Main fields:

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

On closing, `eventKind` is `AlertResolved`.

## Telegram

Create a bot token through Telegram Bot API and specify `chatId`. InfraControl sends plain-text messages without `parse_mode`, so alert title/description are not interpreted as Markdown/HTML.

The bot token and chat ID are part of encrypted channel config and are not returned via API/Web after saving.

## Backup and config export

`/api/system/config-export` contains only safe channel metadata and bindings. Telegram tokens, Bearer/HMAC secrets and encrypted config blobs are excluded.

Full disaster recovery needs:

1. PostgreSQL backup;
2. `NOTIFICATION_MASTER_KEY` from separate secret backup;
3. temporary previous key if rotation is incomplete.
