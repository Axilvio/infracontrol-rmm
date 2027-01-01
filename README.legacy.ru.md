> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](README.ru.md)

> Историческое описание 0.5.9 (не актуальная инструкция). Используйте README.md и README.ru.md для текущего кандидата. IP-примеры заменены на документальные адреса.

# CompanyMonitor InfraControl 0.5.9

CompanyMonitor InfraControl — единая web-платформа для мониторинга и управления офисной инфраструктурой: Windows ПК/серверы, Linux servers, принтеры, switches, routers, access points, NAS, hypervisors, UPS и другие IP-устройства.

## Архитектура

```text
                         Internet
                            |
                    HTTPS 443 outbound
                            |
              +-------------v-------------+
              | External InfraControl     |
              | Web + API + PostgreSQL    |
              | Alerts + Automation       |
              +------+---------------+----+
                     |               |
              HTTPS polling     HTTPS polling
                     |               |
            +--------v---+      +----v-----------+
            | Windows    |      | Office Relay   |
            | Agent      |      | per Site/VLAN  |
            +------------+      +---+---+---+-----+
                                   |   |   |
                                 SNMP WOL SSH
                                   |   |   |
                              printers switches Linux
```

Внешнему серверу не нужен входящий доступ к Windows ПК, WinRM, SMB, RDP, SNMP или SSH. Agent и Relay устанавливают исходящие HTTPS-соединения. Wake-on-LAN выполняет Relay внутри соответствующей площадки/broadcast domain.

## Основные возможности

- универсальный Device Registry;
- multi-site модель с отдельными Office Relay и `SiteCode`;
- Windows Agent: heartbeat, CPU/RAM/disk metrics, расширенный hardware/software/security inventory, snapshots и diff;
- Office Relay: CIDR discovery, ICMP/TCP, ARP/MAC, reverse DNS, SNMP v2c, Printer-MIB, IF-MIB, LLDP, SSH;
- Wake-on-LAN и `ConfigureWakeOnLan` для Windows NIC;
- remote commands: restart/shutdown/lock, PowerShell, CMD, services, process kill, gpupdate, flushdns, Defender scan, Windows Update scan, force inventory;
- bulk WOL/inventory/WOL configuration/restart;
- software deployment MSI/EXE с SHA-256, authenticated command-bound download и 2 GiB package limit;
- Linux metrics через SSH keys;
- printer toner/supplies/page counter, switch/router ports и traffic counters;
- актуальная LLDP topology;
- Alert Engine и Automation/Remediation Engine;
- внешние Telegram/HTTPS Webhook уведомления через transactional outbox, retry/dead-letter, AES-GCM credentials и HMAC webhook signatures;
- Maintenance mode;
- ITAM с привязкой актива к Device, lifecycle, purchase/warranty и CSV;
- Audit Log с validated reverse-proxy client IP;
- RBAC `Administrator` / `IT Engineer` и управление пользователями;
- retry-safe command recovery и at-most-once policy для потенциально опасных действий;
- PostgreSQL/package backups с SHA-256 sidecar manifest и retention;
- централизованные staged self-updates Agent/Relay с SHA-256 verification, rollback и подтверждением версии после restart;
- безопасный Administrator config export без node/user secrets.

Полная матрица: `docs/IMPLEMENTED_STAGES.md`.

## Что изменилось в 0.5.9

0.5.9 добавляет надёжную внешнюю доставку Alert-событий и отдельный security-контур для notification credentials:

- Telegram Bot API и generic HTTPS Webhook channels;
- привязка каналов к каждому Alert Rule отдельно для `AlertOpened` и `AlertResolved`;
- transactional outbox: incident transition и notification intent фиксируются одной транзакцией;
- cross-replica singleton `NotificationWorker`, retry/backoff и управляемый `DeadLetter`;
- стабильный `eventId` / `X-InfraControl-Event-Id` для дедупликации at-least-once delivery;
- AES-256-GCM credentials с внешним `NOTIFICATION_MASTER_KEY`; channel secrets не возвращаются API и не попадают в config export;
- безопасная rotation схема `current + previous key` и транзакционный rekey из Web;
- webhook redirects отключены; DNS/connect policy по умолчанию блокирует localhost, link-local, RFC1918, CGNAT, IPv6 ULA и IPv4-mapped local addresses;
- private webhook targets доступны только через явный `ALLOW_PRIVATE_NOTIFICATION_TARGETS=true`;
- опциональные Bearer token и HMAC-SHA256 `X-InfraControl-Signature`; hop-by-hop/proxy/framing headers нельзя переопределить;
- Maintenance/archive/delete-rule resolution также формирует `AlertResolved` notification в том же transactional flow;
- системная диагностика показывает pending/dead-letter и состояние notification encryption key;
- migration `015` добавляет `NotificationChannels`, `AlertNotificationBindings` и `NotificationOutbox`;
- отдельный `scripts/qa-notification-protocol.py`, встроенный в verification scripts.

Эксплуатация ключей, SSRF policy, webhook payload и HMAC: `docs/NOTIFICATIONS.md`.

## Что изменилось в 0.5.8

0.5.8 добавляет управляемый lifecycle обновлений Agent/Relay и укрепляет первый переход со старой версии:

- серверный каталог update artifacts для `Agent win-x64`, `Relay win-x64` и `Relay linux-x64`;
- ZIP проверяется на traversal, runtime configuration/state files, обязательный executable и размеры; SHA-256 проверяется до extraction;
- download разрешён только конкретной active command по `node + packageId + commandId + dispatchToken`;
- отдельный request limit для update ZIP: максимум 512 MiB artifact / примерно 576 MiB multipart request вместо общего 2 GiB software-upload лимита;
- двухфазное обновление: `download/verify/stage → server staged ACK → external updater → restart/stability → apply-status marker → heartbeat target-version → final result`;
- restarted Agent/Relay продлевает staged lease, пока ждёт stability marker; update recovery window — 3 часа;
- сервер принимает `Succeeded` только после heartbeat именно target-версии;
- rollback очищает частично заменённое дерево и восстанавливает backup; после подтверждения очищаются stage/apply/status/temp artifacts;
- PostgreSQL partial unique indexes + advisory transaction lock запрещают параллельные self-update commands одному Agent/Relay;
- version ordering учитывает prerelease (`0.5.8-beta < 0.5.8`); конкурентная загрузка одинакового artifact возвращает `409`;
- Web-раздел `Обновления` показывает Current / Outdated / Updating, поддерживает фильтр Site и массово разворачивает только Outdated-узлы; disabled Relay исключаются;
- старый Relay 0.5.7 совместим с API 0.5.8 через empty heartbeat; после обновления передаёт version/platform/capabilities;
- первый manual upgrade 0.5.7 → 0.5.8 на Windows/Linux выполняется транзакционно: backup → stop service → clean replacement → start/stability → rollback при ошибке; существующие Site/Subnets и DPAPI/root-only bootstrap/SNMP credentials сохраняются;
- Administrator-only `/api/system/config-export` не включает user/node secrets и редактирует аргументы privileged PowerShell/CMD/SSH automation-actions;
- database/package backups получают SHA-256 sidecar files;
- migrations `013` и `014` добавляют update catalog/platform metadata и uniqueness active node updates;
- отдельный `scripts/qa-update-protocol.py` проверяет ключевые свойства двухфазного update-протокола.

Подробности: `docs/CHANGELOG_0.5.8.md`.

### Первый переход 0.5.7 → 0.5.8

Self-update ещё отсутствует в бинарниках 0.5.7, поэтому **один раз** обновите Agent/Relay штатными installer-скриптами 0.5.8. Installer сначала сохраняет rollback copy и останавливает действующую службу, после чего чисто заменяет binaries. Уже сохранённые DPAPI/root-only bootstrap/SNMP credentials и сетевые настройки повторно вводить не требуется, если вы не хотите их изменить. После heartbeat версии 0.5.8 дальнейшие обновления можно ставить из Web.

Для подготовки update artifacts после publish:

```powershell
.\scripts\build-windows.ps1
.\scripts\pack-updates.ps1
```

Linux Relay:

```bash
./scripts/build-relay-linux.sh
./scripts/pack-relay-linux-update.sh
```

## Быстрый запуск server

```bash
cp .env.example .env
# заполнить POSTGRES_PASSWORD, JWT_KEY, AGENT_ENROLLMENT_TOKEN, RELAY_ENROLLMENT_TOKEN, ADMIN_PASSWORD
# для внешних уведомлений также задайте NOTIFICATION_MASTER_KEY (openssl rand -base64 32)

docker compose up -d --build
curl -fsS http://127.0.0.1:5080/health/ready
```

Локальные endpoints:

```text
Web:        http://127.0.0.1:8080
API:        http://127.0.0.1:5080
Liveness:   http://127.0.0.1:5080/health/live
Readiness:  http://127.0.0.1:5080/health/ready
```

Для публикации используйте внешний HTTPS Nginx: `deploy/nginx/infracontrol.conf`. `/api/` и `/health*` идут непосредственно в API, SPA — в Web.

### Reverse proxy

В Compose включено доверие client-IP headers только для явно заданного Docker proxy CIDR:

```text
Proxy__TrustClientIpHeaders=true
Proxy__TrustedProxyCidrs__0=172.31.240.1/32
```

API/Web опубликованы только на `127.0.0.1`. Если topology Docker network изменена, укажите точный адрес/CIDR вашего reverse proxy вместо default Docker gateway и не публикуйте API напрямую в Internet.

## База данных

Standalone 0.5.9 использует versioned `SchemaMigrator`, а не `EnsureCreated()`.

По умолчанию:

```text
Database__AutoMigrate=true
```

- новая пустая DB создаётся из текущей EF model и получает baseline;
- полная standalone schema 0.5.1/0.5.2 может быть adopted без пересоздания;
- partial schema вызывает fail-fast;
- после baseline можно поставить `Database__AutoMigrate=false` для read-only startup schema check.

Подробности и правила слияния с production 0.4.0: `docs/DATABASE_MIGRATIONS.md`.

## Площадки и Relay

Создайте Site в Web `Площадки` или используйте `main`. У каждого Agent/Relay должен быть правильный `SiteCode`.

Пример Relay config для одной площадки:

```json
{
  "SiteCode": "main",
  "Subnets": ["192.0.2.0/24", "198.51.100.0/24"],
  "MaxDiscoveryHosts": 4096,
  "DiscoveryConcurrency": 64
}
```

Для SNMP задайте read-only community. Linux monitoring использует server-side SSH key mapping, например:

```json
"SshKeys": {
  "192.0.2.20": "monitor|/etc/company-monitor/keys/server20_ed25519"
}
```

Linux Relay:

```bash
./scripts/build-relay-linux.sh
sudo SERVER_URL="https://monitor.example.com" \
  ENROLLMENT_TOKEN="<RELAY_ENROLLMENT_TOKEN>" \
  SNMP_COMMUNITY="<READ_ONLY_SNMP_COMMUNITY>" \
  SITE_CODE="main" \
  ./scripts/install-relay-linux.sh
```

Linux installer сохраняет bootstrap credential в `relay-bootstrap.dat` с правами `0600`, а реальный token не остаётся в `appsettings.json`.

Windows Relay:

```powershell
.\scripts\build-windows.ps1
.\scripts\install-relay-windows.ps1 `
  -ServerUrl "https://monitor.example.com" `
  -EnrollmentToken "<RELAY_ENROLLMENT_TOKEN>" `
  -SnmpCommunity "<READ_ONLY_SNMP_COMMUNITY>" `
  -SiteCode "main" `
  -Subnets "192.0.2.0/24","198.51.100.0/24"
```

Windows Relay identity/state и enrollment bootstrap credential хранятся через DPAPI LocalMachine; installer удаляет plaintext bootstrap token из установленного `appsettings.json`.

## Windows Agent

Сборка и установка:

```powershell
.\scripts\build-windows.ps1
.\scripts\install-agent.ps1 `
  -ServerUrl "https://monitor.example.com" `
  -EnrollmentToken "<AGENT_ENROLLMENT_TOKEN>" `
  -SiteCode "main" `
  -DisplayName "$env:COMPUTERNAME"
```

Installer сохраняет общий enrollment bootstrap token через DPAPI LocalMachine в `C:\ProgramData\CompanyMonitor\InfraControl\bootstrap.dat` и очищает его plaintext-значение из установленного `appsettings.json`. После enrollment рабочие API-запросы подписываются отдельным уникальным per-device secret из DPAPI-protected `identity.dat`; bootstrap credential используется только для enrollment/re-enrollment.

При смене `SiteCode` Agent выполняет authenticated re-enrollment с прежними `AgentId + AgentSecret`; сервер очищает старый Relay/broadcast до discovery новой площадки. Защищённый identity-файл сохраняется до успешной ротации, поэтому временный отказ API не уничтожает proof для следующего запуска службы.

## Wake-on-LAN

См. `docs/WOL.md`. Для двух типовых `/24` сетей broadcast:

```text
192.0.2.255
198.51.100.255
```

Relay сохраняет broadcast из фактической CIDR, поэтому сервер не должен угадывать `.255` для произвольных сетей.

## Software packages

Максимальный файл — 2 GiB. Лимит согласован на трёх уровнях:

- application file validation: 2 GiB;
- Kestrel + ASP.NET multipart: 2 GiB + 64 MiB overhead;
- Nginx: 2200 MiB.

Для production upload большого файла требуется достаточно свободного места для request temp/storage и package volume.

## Периодичность

- Agent heartbeat/metrics: 30 секунд;
- full Windows inventory: 24 часа;
- Relay discovery: 10 минут;
- SNMP poll: 60 секунд;
- Alert/Automation worker: 30 секунд;
- metrics retention: 30 дней;
- snapshots: 180 дней;
- inventory changes: 365 дней.

## Проверка

Artifact regression QA:

```bash
python3 scripts/qa-static.py
python3 scripts/qa-update-protocol.py
```

Полная проверка на Linux/Ubuntu build-host:

```bash
./scripts/verify-release.sh
```

На Windows build-host:

```powershell
.\scripts\verify-release.ps1
```

Verification scripts выполняют static QA + отдельный managed-update protocol QA, `dotnet restore/build` API + Agent + Relay, Web dependency install/build и `docker compose config`, если Docker установлен.

В текущей sandbox-среде настоящий `.NET build` выполнить нельзя: SDK binary download блокируется окружением. Это не маскируется как успешная компиляция. Результаты доступных проверок: `docs/QA_RESULT_0.5.9_2026-08-20.md`.

## Интеграция с CompanyMonitor 0.4.0

В рабочей 0.4.0 уже существуют более зрелые deployment/updater/rollback/HelpDesk/approvals/Vault подсистемы. При слиянии их нужно сохранить, а NMS/multi-site/self-update/notification слой 0.5.9 перенести поверх существующей production EF migration chain.

**Не подключайте standalone 0.5.9 SchemaMigrator к production DB 0.4.0.** См. `docs/INTEGRATION_0.4.md` и `docs/DATABASE_MIGRATIONS.md`.
