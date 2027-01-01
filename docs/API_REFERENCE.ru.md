[English version](API_REFERENCE.md)

# Справочник API

Индекс построен по текущим регистрациям маршрутов минимального API. Пользовательские маршруты группы /api требуют JWT; ниже приведены явные политики ролей. Дополнительные проверки владения устройством, классификации привилегированных команд/действий и валидации находятся в Program.cs и службах. Секреты узлов не являются пользовательскими JWT. Данные реальной установки не включены.

| HTTP | Путь | Аутентификация / политика |
|---|---|---|
| GET | `/health/live` | эндпоинт состояния |
| GET | `/health/ready` | эндпоинт состояния |
| GET | `/health` | эндпоинт состояния |
| POST | `/api/auth/login` | имя/пароль, ограничение частоты входа |
| GET | `/api/dashboard` | JWT · аутентифицированный пользователь; см. обработчик |
| GET | `/api/users` | JWT · Administrator |
| POST | `/api/users` | JWT · Administrator |
| PUT | `/api/users/{id:guid}` | JWT · Administrator |
| GET | `/api/system/status` | JWT · Administrator |
| GET | `/api/system/config-export` | JWT · Administrator |
| GET | `/api/sites` | JWT · аутентифицированный пользователь; см. обработчик |
| POST | `/api/sites` | JWT · Administrator |
| PUT | `/api/sites/{id:guid}` | JWT · Administrator |
| DELETE | `/api/sites/{id:guid}` | JWT · Administrator |
| GET | `/api/relays` | JWT · аутентифицированный пользователь; см. обработчик |
| PUT | `/api/relays/{id:guid}` | JWT · Administrator |
| DELETE | `/api/relays/{id:guid}` | JWT · Administrator |
| GET | `/api/devices` | JWT · аутентифицированный пользователь; см. обработчик |
| GET | `/api/devices/{id:guid}` | JWT · аутентифицированный пользователь; см. обработчик |
| PUT | `/api/devices/{id:guid}` | JWT · Operator |
| POST | `/api/devices/maintenance/bulk` | JWT · Operator |
| POST | `/api/devices/{id:guid}/archive` | JWT · Administrator |
| POST | `/api/devices/{id:guid}/restore` | JWT · Administrator |
| GET | `/api/devices/{id:guid}/metrics/history` | JWT · аутентифицированный пользователь; см. обработчик |
| POST | `/api/devices/{id:guid}/commands` | JWT · Operator |
| POST | `/api/commands/bulk` | JWT · Operator |
| GET | `/api/commands/{id:guid}` | JWT · аутентифицированный пользователь; см. обработчик |
| POST | `/api/commands/{id:guid}/cancel` | JWT · Operator |
| GET | `/api/devices/{id:guid}/rdp` | JWT · аутентифицированный пользователь; см. обработчик |
| GET | `/api/alerts` | JWT · аутентифицированный пользователь; см. обработчик |
| GET | `/api/alert-rules` | JWT · аутентифицированный пользователь; см. обработчик |
| POST | `/api/alert-rules` | JWT · Operator |
| PUT | `/api/alert-rules/{id:guid}` | JWT · Operator |
| POST | `/api/alerts/{id:guid}/ack` | JWT · Operator |
| DELETE | `/api/alert-rules/{id:guid}` | JWT · Administrator |
| GET | `/api/notification-channels` | JWT · Administrator |
| POST | `/api/notification-channels` | JWT · Administrator |
| PUT | `/api/notification-channels/{id:guid}` | JWT · Administrator |
| POST | `/api/notification-channels/rekey` | JWT · Administrator |
| DELETE | `/api/notification-channels/{id:guid}` | JWT · Administrator |
| POST | `/api/notification-channels/{id:guid}/test` | JWT · Administrator |
| GET | `/api/alert-rules/{id:guid}/notifications` | JWT · Administrator |
| PUT | `/api/alert-rules/{id:guid}/notifications` | JWT · Administrator |
| GET | `/api/notifications/deliveries` | JWT · Administrator |
| POST | `/api/notifications/deliveries/{id:guid}/retry` | JWT · Administrator |
| GET | `/api/automations` | JWT · аутентифицированный пользователь; см. обработчик |
| POST | `/api/automations` | JWT · Operator |
| PUT | `/api/automations/{id:guid}` | JWT · Operator |
| DELETE | `/api/automations/{id:guid}` | JWT · Administrator |
| GET | `/api/automation-runs` | JWT · аутентифицированный пользователь; см. обработчик |
| GET | `/api/updates/packages` | JWT · Administrator |
| GET | `/api/updates/status` | JWT · Administrator |
| POST | `/api/updates/packages` | JWT · Administrator |
| POST | `/api/updates/deploy` | JWT · Administrator |
| DELETE | `/api/updates/packages/{id:guid}` | JWT · Administrator |
| GET | `/api/software/packages` | JWT · аутентифицированный пользователь; см. обработчик |
| POST | `/api/software/packages` | JWT · Administrator |
| POST | `/api/software/deploy` | JWT · Administrator |
| DELETE | `/api/software/packages/{id:guid}` | JWT · Administrator |
| GET | `/api/assets` | JWT · аутентифицированный пользователь; см. обработчик |
| POST | `/api/assets` | JWT · Operator |
| PUT | `/api/assets/{id:guid}` | JWT · Operator |
| POST | `/api/assets/{id:guid}/archive` | JWT · Administrator |
| POST | `/api/assets/{id:guid}/restore` | JWT · Administrator |
| DELETE | `/api/assets/{id:guid}` | JWT · Administrator |
| GET | `/api/network/topology` | JWT · аутентифицированный пользователь; см. обработчик |
| GET | `/api/printers` | JWT · аутентифицированный пользователь; см. обработчик |
| GET | `/api/audit` | JWT · аутентифицированный пользователь; см. обработчик |
| GET | `/api/reports/devices.csv` | JWT · аутентифицированный пользователь; см. обработчик |
| GET | `/api/reports/assets.csv` | JWT · аутентифицированный пользователь; см. обработчик |
| POST | `/api/agent/enroll` | отдельный bootstrap-токен, ограничение частоты регистрации |
| POST | `/api/relay/enroll` | отдельный bootstrap-токен, ограничение частоты регистрации |
| POST | `/api/agent/{agentId}/heartbeat` | секрет конкретного агента + проверки эндпоинта |
| POST | `/api/agent/{agentId}/snapshot` | секрет конкретного агента + проверки эндпоинта |
| GET | `/api/agent/{agentId}/packages/{packageId:guid}` | секрет конкретного агента + проверки эндпоинта |
| GET | `/api/agent/{agentId}/updates/{packageId:guid}` | секрет конкретного агента + проверки эндпоинта |
| GET | `/api/agent/{agentId}/commands` | секрет конкретного агента + проверки эндпоинта |
| POST | `/api/agent/{agentId}/commands/{commandId:guid}/heartbeat` | секрет конкретного агента + проверки эндпоинта |
| POST | `/api/agent/{agentId}/commands/{commandId:guid}/staged` | секрет конкретного агента + проверки эндпоинта |
| POST | `/api/agent/{agentId}/commands/result` | секрет конкретного агента + проверки эндпоинта |
| POST | `/api/relay/{relayId:guid}/heartbeat` | секрет конкретного Relay + проверки эндпоинта |
| GET | `/api/relay/{relayId:guid}/devices` | секрет конкретного Relay + проверки эндпоинта |
| GET | `/api/relay/{relayId:guid}/updates/{packageId:guid}` | секрет конкретного Relay + проверки эндпоинта |
| GET | `/api/relay/{relayId:guid}/commands` | секрет конкретного Relay + проверки эндпоинта |
| POST | `/api/relay/{relayId:guid}/commands/{commandId:guid}/heartbeat` | секрет конкретного Relay + проверки эндпоинта |
| POST | `/api/relay/{relayId:guid}/commands/{commandId:guid}/staged` | секрет конкретного Relay + проверки эндпоинта |
| POST | `/api/relay/{relayId:guid}/commands/result` | секрет конкретного Relay + проверки эндпоинта |
| POST | `/api/relay/{relayId:guid}/discovery` | секрет конкретного Relay + проверки эндпоинта |
| POST | `/api/relay/{relayId:guid}/presence` | секрет конкретного Relay + проверки эндпоинта |
| POST | `/api/relay/{relayId:guid}/printer` | секрет конкретного Relay + проверки эндпоинта |
| POST | `/api/relay/{relayId:guid}/metrics` | секрет конкретного Relay + проверки эндпоинта |
| POST | `/api/relay/{relayId:guid}/links` | секрет конкретного Relay + проверки эндпоинта |
| POST | `/api/relay/{relayId:guid}/interfaces` | секрет конкретного Relay + проверки эндпоинта |

## Контракты и ошибки

DTO объявлены в src/Server/CompanyMonitor.InfraControl.Api/Models/Entities.cs и в конце Program.cs. Команды классифицирует Services/CommandCatalog.cs; внутри обработчиков также проверяются авторизация и входные данные. Типичные ответы: 200 успех, 201 создано, 202 поставлено в очередь, 204 нет содержимого, 400 неверные входные данные, 401 отсутствует/неверна аутентификация, 403 недостаточно прав, 404 ресурс отсутствует, 409 конфликт, 410 архивный узел, 413 запрос слишком большой, 422 некорректный результат жизненного цикла, 503 неготовность. Не каждый эндпоинт использует все статусы.

В локальном одноразовом API получите токен через /api/auth/login и передавайте Authorization: Bearer для пользовательских маршрутов. Храните секреты в защищённых локальных переменных оболочки; не используйте примеры как данные доступа и не включайте токены в отчёты об ошибках. Проверенный синтетический контракт: scripts/smoke-api.py.
