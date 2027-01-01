> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# QA — InfraControl 0.5.9 — 2026-08-20

## Scope

Release-source verification после добавления external notification subsystem: Telegram/Webhook channels, transactional notification outbox, encrypted channel credentials, key rotation, SSRF-resistant webhook transport, Web notification administration и migration `015`.

## Выполненные проверки

- `python3 scripts/qa-static.py` — PASS.
- `python3 scripts/qa-update-protocol.py` — PASS.
- `python3 scripts/qa-notification-protocol.py` — PASS.
- JSON parse — PASS, 6 файлов.
- XML/csproj parse — PASS, 3 проекта.
- Docker Compose YAML parse — PASS.
- `bash -n scripts/*.sh` — PASS, 5 shell scripts.
- Python compile (`scripts`) — PASS.
- TypeScript/TSX syntax через локально установленный TypeScript `transpileModule` — PASS, 22 файла.
- C# artifact lexical/brace guard из `qa-static.py` — PASS, 39 `.cs` файлов в дереве.
- Historical release documents 0.5.1–0.5.8 — byte-for-byte comparison against 0.5.8 baseline: PASS, 13 файлов.
- Accidental secret material scan — PASS.
- Generated build-directory scan (`bin/obj/node_modules`) — PASS.
- TODO/FIXME/HACK release scan — PASS.
- Version alignment `VERSION` / `Directory.Build.props` / Web package — PASS (`0.5.9`).
- Local documentation-link validation актуальной документации — PASS, 15 ссылок.

## Notification-specific regression invariants

Проверяются отдельно `qa-notification-protocol.py` и общим static QA:

- migration `20260820_015_NotificationOutbox_0_5_9`;
- unique AlertRule/channel binding и outbox dedup indexes;
- transactional outbox требует explicit DB transaction;
- duplicate outbox race использует PostgreSQL `ON CONFLICT DO NOTHING`;
- AlertWorker фиксирует incident transition/outbox в одной транзакции;
- AES-GCM channel encryption и 32-byte key requirement;
- current/previous-key rotation и fail-fast invalid key configuration;
- channel encrypted config не сериализуется;
- Administrator-only channel/routing/delivery APIs;
- retry/dead-letter + cross-replica notification worker lease;
- redirects disabled;
- DNS/connect target validation и private-address deny-by-default;
- IPv4-mapped IPv6 normalization;
- HTTPS target revalidation непосредственно перед отправкой;
- Bearer/HMAC support, minimum HMAC length и managed/header-framing restrictions;
- Docker/.env private-target opt-in по умолчанию `false`;
- Web channel identity refresh, rule selection stability и сохранение enabled-state при credential replacement.

## Что не удалось проверить в текущей среде

### .NET build/runtime

В sandbox отсутствует .NET 10 SDK (`dotnet` не установлен). Поэтому **не заявляются как выполненные**:

- `dotnet restore`;
- `dotnet build` API;
- `dotnet build` Agent;
- `dotnet build` Relay;
- запуск ASP.NET Core против реального PostgreSQL;
- Windows Service/DPAPI/updater runtime acceptance;
- Linux systemd Relay runtime acceptance.

Для build-host в релизе остаются `scripts/verify-release.ps1` и `scripts/verify-release.sh`.

### Web dependency build

Node/npm присутствуют, но `npm install --no-audit --no-fund` в sandbox завис без ответа от registry и был остановлен. Поэтому полноценный Vite/React dependency build не объявляется PASS. Синтаксис всех TS/TSX файлов проверен локальным TypeScript parser без загрузки зависимостей.

### Docker runtime

Docker CLI/runtime в sandbox отсутствует. Compose проверен как YAML и статическими release-инвариантами, но `docker compose up`/runtime health acceptance здесь не выполнялись.

### PowerShell

`pwsh` в sandbox отсутствует, поэтому Windows installer/update scripts не исполнялись; их структура контролируется static/update protocol QA.

## Required acceptance на build/staging host

Перед production deployment выполнить:

```bash
./scripts/verify-release.sh
```

или на Windows build-host:

```powershell
.\scripts\verify-release.ps1
```

После этого на staging PostgreSQL отдельно проверить:

1. upgrade копии 0.5.8 DB с `Database__AutoMigrate=true`;
2. наличие migration `015` в `InfraSchemaMigrations`;
3. создание Webhook и Telegram channel;
4. test delivery;
5. AlertOpened → Sent;
6. AlertResolved → Sent;
7. intentionally failing target → retry → DeadLetter → manual retry;
8. key rotation current/previous/rekey/remove previous;
9. blocked private Webhook при default policy;
10. HMAC verification на тестовом HTTPS receiver;
11. restart API между outbox insert и delivery — событие сохраняется;
12. multi-replica API — delivery worker выполняется одной репликой.
