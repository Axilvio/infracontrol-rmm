[English version](SECURITY.md)

# Security model — InfraControl 0.5.9

- Web operator traffic: HTTPS + JWT; API validates issuer, audience, signature, lifetime and a 30-second clock skew.
- JWT на каждом authenticated request сверяется с текущими `Enabled`/`Role`/`AuthVersion`; блокировка, смена роли или пароля немедленно инвалидирует ранее выданный token.
- Agent и Relay используют **раздельные** bootstrap credentials (`AGENT_ENROLLMENT_TOKEN` / `RELAY_ENROLLMENT_TOKEN`) только для enrollment/re-enrollment; штатный polling/commands использует уникальный secret конкретного узла.
- Windows Agent: bootstrap token и per-device identity защищены DPAPI LocalMachine в отдельных файлах; installer удаляет plaintext bootstrap token из deployed `appsettings.json`.
- Windows Relay: bootstrap token, SNMP community и Relay identity защищены DPAPI LocalMachine; state writes атомарны.
- Linux Relay: bootstrap credential, SNMP community и state находятся вне публичной конфигурации с owner-only `0600`; systemd service ограничен `NoNewPrivileges`, `ProtectSystem`, `ProtectHome`, `PrivateTmp`.
- Rotation/перенос существующего managed Agent требует сохранённых `ExistingAgentId + current AgentSecret`; bootstrap token + MAC/hostname недостаточны. Первая установка по-прежнему может усыновить discovered Device без Agent identity.
- Rotation/перенос существующего Relay требует сохранённых `RelayId + current RelaySecret`; после proof разрешается осознанное изменение Site/Name. Один bootstrap token + известный ID/имя Relay не может перехватить существующую identity. Disabled Relay не может re-enroll до явного включения администратором.
- Agent/Relay не удаляют защищённую старую identity до успешного re-enrollment; это сохраняет per-node proof при временной недоступности API/перезапуске службы.
- Agent/Relay требуют HTTPS по умолчанию. `AllowInsecureHttp=true` предназначен только для изолированного тестового стенда.
- Central API/Web в Docker Compose публикуются только на host loopback; внешний доступ должен идти через HTTPS reverse proxy.
- `X-Real-IP` / `X-Forwarded-For` учитываются только от peer, входящего в `Proxy:TrustedProxyCidrs`; rate limiting и Audit используют общий resolver.
- Не публикуйте наружу WinRM, SMB, RDP, SSH или SNMP только ради InfraControl.
- Remote commands проходят server-side allowlist/RBAC. Queue lease захватывается атомарно, каждая доставка получает отдельный `DispatchToken`, long-running execution продлевает lease heartbeat, а stale result старой попытки не может закрыть новую. Явная потеря lease отменяет локальное выполнение. Потенциально опасные at-most-once команды не requeue после неизвестного результата.
- Privileged PowerShell/CMD/SSH/deployment command arguments/results redacted для `IT Engineer`; отмена queued privileged commands также требует `Administrator`.
- Software package download привязан к конкретным `device/agent + packageId + commandId + dispatchToken`; файл проверяется SHA-256 на Agent.
- Managed self-update download также привязан к конкретным `Agent/Relay + packageId + commandId + dispatchToken`; update artifact проверяется SHA-256 перед extraction. ZIP ограничен 512 MiB compressed / 1 GiB expanded, запрещает traversal, `appsettings*.json`, Relay identity/bootstrap/SNMP/known-host state и требует executable в archive root.
- Self-update использует staged two-phase confirmation: сервер переводит command в Running, внешний updater выполняет replacement/rollback и пишет apply-status marker; после restart Agent/Relay сначала отправляет heartbeat с фактически запущенной версией и продлевает staged lease до появления stability marker. API завершает command как Succeeded только если heartbeat совпадает с target version. Update recovery window — 3 часа, поэтому потерянный staged/final HTTP response и штатный restart не создают ложный success/преждевременный recovery.
- PostgreSQL partial unique indexes + advisory transaction lock допускают только одну active self-update command на Agent/Relay. Update commands остаются at-most-once и не auto-requeue.
- SNMP write не реализован: сетевое оборудование опрашивается read-only. SNMPv2c community хранится вне plaintext appsettings (DPAPI на Windows Relay / `0600` credential file на Linux); для недоверенных сетей предпочтителен отдельный management VLAN/VPN.
- SSH Relay использует `BatchMode`, server-side key mapping и `StrictHostKeyChecking=accept-new`; Web-команда не может передать произвольный путь к private key.
- Audit фиксирует оператора, действие, объект и validated client IP.
- Soft archive — отдельное административное состояние: только `Administrator` может archive/restore; archive отменяет active commands, закрывает incidents и блокирует operational Agent ingest/new command dispatch, но не удаляет forensic/history данные. Enrollment/discovery не могут автоматически захватить архивную identity.
- Startup отклоняет placeholder/короткие JWT, enrollment, admin и PostgreSQL credentials.

Следующий отдельный security-hardening слой для production merge: per-site enrollment credentials (сейчас tokens разделены по trust domain, но не по Site) и mTLS Agent/Relay certificates. Они не заявлены как реализованные в standalone 0.5.9.

## Maintenance и incident integrity — 0.5.7

Maintenance — подавление мониторинговых реакций, а не средство обхода authorization. Вход/выход требует роли `Operator`; архивирование остаётся `Administrator`-only. Timed maintenance автоматически завершается singleton PresenceWorker. Открытые incidents закрываются транзакционно при входе в обслуживание, а actor/reason/time сохраняются в Audit. Alert acknowledgement сохраняет первоначальные `AcknowledgedBy/AcknowledgedAt` и не перезаписывает их повторным ACK.

Отключение Office Relay выполняется как административная lifecycle-операция: outstanding Relay-команды отменяются в той же транзакции, чтобы disabled executor не оставлял вечные leased/queued задания.


## Notification credentials и outbound webhook — 0.5.9

Notification channel credentials шифруются AES-256-GCM ключом `NOTIFICATION_MASTER_KEY`, который не хранится в PostgreSQL. API не возвращает `SecretConfigEncrypted`, bot tokens, bearer/HMAC secrets и не включает их в config export. Для planned rotation поддерживается временный `NOTIFICATION_PREVIOUS_MASTER_KEY` и транзакционный rekey всех channels. Database backup без master key недостаточен для восстановления notification credentials.

Generic Webhook разрешает только HTTPS. Redirects отключены. `SocketsHttpHandler.ConnectCallback` выполняет DNS resolution перед соединением и по умолчанию блокирует loopback, link-local, RFC1918, CGNAT, IPv6 ULA, multicast/unspecified и IPv4-mapped варианты локальных адресов. Private targets требуют явного `ALLOW_PRIVATE_NOTIFICATION_TARGETS=true`. Пользовательские webhook headers не могут переопределять authorization, proxy, framing/hop-by-hop и `X-InfraControl-*` security headers.

Webhook может иметь отдельный HMAC secret. В этом случае `X-InfraControl-Signature` содержит HMAC-SHA256 от точных UTF-8 bytes JSON body. Доставка transactional-outbox имеет at-least-once semantics, поэтому consumer должен дедуплицировать по стабильному `X-InfraControl-Event-Id`. Подробности: [Уведомления](NOTIFICATIONS.ru.md).

## Update trust и first-upgrade — 0.5.8

Update catalog требует Administrator. Artifact hash защищает от повреждения/подмены в storage относительно записанного server metadata; TLS + per-node command-bound authorization защищают доставку. Это **не отдельная offline code-signing PKI**: если нужен независимый supply-chain root of trust, следующим hardening слоем должен быть pinned signing public key в Agent/Relay и detached signature artifacts. 0.5.9 не заявляет такую PKI как реализованную.

Manual installers при upgrade не перезаписывают старые Site/Subnet значения default-параметрами и переиспользуют существующие DPAPI/root-only bootstrap/SNMP credential files. Первый переход 0.5.7 → 0.5.8 использует rollback copy и останавливает службу до clean replacement; при ошибке старое дерево/unit/service восстанавливаются. Update ZIP никогда не должен содержать runtime appsettings или identity/trust files. Administrator config export дополнительно редактирует arguments privileged automation actions, чтобы произвольный PowerShell/CMD/SSH script не оказался в non-secret export.
