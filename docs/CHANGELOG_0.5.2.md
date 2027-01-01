> Архивная документация предыдущих версий. Не является инструкцией или доказательством тестирования текущего релиза. / Historical documentation, not current-release instructions or test evidence. [Актуальная документация](../README.ru.md)

# CompanyMonitor InfraControl 0.5.2

## База данных и запуск

- Убран `EnsureCreatedAsync()` из API startup.
- Добавлен `SchemaMigrator` с baseline `20260820_001_Baseline_0_5_2` и таблицей `InfraSchemaMigrations`.
- Пустая standalone-БД может быть создана автоматически через текущую EF-модель при `Database:AutoMigrate=true`.
- Полная существующая standalone-схема 0.5.1 может быть принята как baseline без пересоздания таблиц.
- Частично совпадающая схема считается опасной и останавливает запуск вместо попытки автоматически «доделать» БД.
- Добавлены `/health/live`, `/health/ready` и schema readiness check.
- Удалён fallback PostgreSQL `Password=change_me`; connection string обязателен, placeholder/короткий DB password отклоняется до запуска API.
- Исправлена compile-ошибка CSV ITAM с экранированием кавычек.

## Несколько площадок и Relay

- Agent enrollment получил `SiteCode`; ПК больше не привязывается автоматически к первой площадке.
- Поиск Agent при enrollment сначала использует `ExistingAgentId`, затем MAC внутри площадки; hostname/IP fallback не может захватить другой managed Agent.
- При переносе Agent между площадками сбрасываются старые Relay/broadcast/WOL данные до нового local discovery.
- Discovery dedup теперь учитывает площадку и избегает склеивания разных известных MAC после DHCP reuse.
- Добавлен Web-раздел `Площадки`: создание/переименование/удаление площадок, включение/отключение и удаление Relay, фактический online status.
- Device list показывает площадку и фильтруется по ней; API поддерживает `siteId`.
- Dashboard показывает число площадок и online Relay.

## Maintenance и эксплуатация

- Добавлен управляемый `Maintenance` mode в API и карточку устройства.
- Presence worker не превращает устройство в Offline во время планового обслуживания.
- Web header больше не показывает фиктивный `SERVER ONLINE`: состояние берётся из `/health/ready` каждые 30 секунд.

## Reverse proxy и безопасность IP

- Убрано безусловное доверие `X-Real-IP` / `X-Forwarded-For`.
- Proxy headers обрабатываются только если непосредственный peer входит в `Proxy:TrustedProxyCidrs`.
- Для `X-Forwarded-For` используется ближайший к доверенному proxy (правый) адрес, поэтому пользователь не может подменить client IP первым элементом цепочки.
- Rate limiting и Audit используют один и тот же `ClientAddressResolver`.
- Docker compose задаёт доверенный Docker proxy CIDR и оставляет API/Web опубликованными только на loopback host.

## Software deployment / 413

- Kestrel `MaxRequestBodySize` и ASP.NET `MultipartBodyLengthLimit` увеличены согласованно с максимальным package size 2 GiB.
- Nginx лимит увеличен до 2200 MiB для multipart overhead; request buffering отключён на API upload path.
- Deployment валидирует до 500 targets, пропускает unmanaged/agentless устройства с отчётом `skipped`.
- Добавлено Administrator-only удаление пакета с блокировкой удаления при активных `InstallPackage` командах.
- Package download остаётся привязанным к конкретным `packageId + commandId`.

## Relay discovery

- Добавлены `MaxDiscoveryHosts` и `DiscoveryConcurrency`.
- Случайный слишком широкий CIDR останавливается до запуска массового scan; стандартные две `/24` сети укладываются в default 4096 адресов.
- Расширена классификация AP/UPS/router/switch/printer/NAS/hypervisor/Linux/Windows.
- Topology API показывает только свежие LLDP links (не старше 5 минут).
- Topology включает NAS, Hypervisor и UPS.

## Alerts, API и ITAM

- Administrator может удалять alert rules; Web получил соответствующее действие.
- Публичный enrollment корректно возвращает 4xx на отсутствующий/пустой secret вместо `NullReferenceException`/500.
- Nullable списки в bulk/deployment DTO обрабатываются безопасно.
- Исправлено экранирование CSV полей ITAM.

## Docker/backup

- Полностью переписан `docker-compose.yml` в валидный block YAML; устранён синтаксически неверный flow-map с `${POSTGRES_PASSWORD}`.
- Удалён неиспользуемый Redis service/volume.
- PostgreSQL и package backups пишутся через временный файл, проверяются (`gzip -t` / `tar -tzf`) и публикуются атомарным rename.
- Добавлена retention очистка package backups и stale `.tmp`.
- Добавлены `.dockerignore` для root и Web build context.
- `/health`, `/health/live`, `/health/ready` корректно маршрутизируются в API через оба Nginx слоя.

## Installer/Agent

- `install-agent.ps1` принимает `ServerUrl`, `EnrollmentToken`, `SiteCode`, `DisplayName`, DPAPI-защищает общий bootstrap token (`LocalMachine`) в `bootstrap.dat` и удаляет plaintext token из установленного `appsettings.json`.
- Agent использует защищённый bootstrap credential только для enrollment/re-enrollment; per-device Agent secret остаётся в отдельном DPAPI-protected identity store.
- Windows Relay installer аналогично защищает bootstrap token DPAPI LocalMachine и очищает plaintext config; Linux installer кладёт token в отдельный root-only `0600` файл.
- Relay state write сделан атомарным через temporary file + rename, чтобы аварийное завершение не оставляло половину identity JSON.
- Agent identity хранит `SiteCode`; изменение площадки инициирует controlled re-enrollment с прежним AgentId.

## QA

- `qa-static.py` дополнен regressions для SchemaMigrator, trusted proxy CIDR, multi-site enrollment, maintenance mode, package deletion, fresh topology links, health routing, Agent installer и ранее найденной C# CSV compile-ошибки.
- Docker Compose проходит YAML parsing в доступной среде.
- Полный `dotnet build` всё ещё требует .NET 10 SDK на build host; SDK отсутствует в текущей artifact-среде.
