/** Presentation-only translations. Protocol fields, command names and user data remain unchanged. */
export type Language = 'ru' | 'en';
const preferenceKey = 'ic_language';
function readLanguage(): Language {
  try {
    const saved = localStorage.getItem(preferenceKey) || sessionStorage.getItem(preferenceKey);
    if (saved === 'ru' || saved === 'en') return saved;
  } catch { try {const saved=sessionStorage.getItem(preferenceKey); if(saved==='ru'||saved==='en')return saved;}catch{/* storage unavailable */} }
  return (navigator.languages?.[0] || navigator.language || 'en').toLowerCase().startsWith('ru') ? 'ru' : 'en';
}
export const language = readLanguage();
export const locale = language === 'ru' ? 'ru-RU' : 'en-US';
export function t(ru: string, en: string): string { return language === 'ru' ? ru : en; }
export function setLanguage(next: Language) {
  if (next === language) return;
  try { localStorage.setItem(preferenceKey, next); }
  catch { /* keep preference for this tab via sessionStorage when possible */ try {sessionStorage.setItem(preferenceKey, next)} catch {return;} }
  location.reload();
}
export function formatDate(value:Date|string|number|null|undefined,dateOnly=false):string {
  if (value == null || value === '') return '—';
  const date = value instanceof Date ? value : new Date(value);
  return Number.isNaN(date.getTime()) ? String(value) : dateOnly ? date.toLocaleDateString(locale) : date.toLocaleString(locale);
}
export function formatNumber(value:number, options?:Intl.NumberFormatOptions):string {
  return Number.isFinite(value) ? value.toLocaleString(locale,options) : '—';
}
const terms: Record<string,[string,string]> = {

  idle:['Ожидание','Idle'],printing:['Печать','Printing'],warmup:['Прогрев','Warmup'],'low paper':['Мало бумаги','Low paper'],'no paper':['Нет бумаги','No paper'],'low toner':['Мало тонера','Low toner'],'no toner':['Нет тонера','No toner'],'door open':['Открыта крышка','Door open'],jammed:['Замятие','Jammed'],'service requested':['Требуется обслуживание','Service requested'],'input tray missing':['Нет входного лотка','Input tray missing'],'output tray missing':['Нет выходного лотка','Output tray missing'],'marker supply missing':['Нет расходного материала','Marker supply missing'],'output near full':['Выходной лоток почти полон','Output nearly full'],'output full':['Выходной лоток заполнен','Output full'],'input tray empty':['Входной лоток пуст','Input tray empty'],'preventive maintenance overdue':['Просрочено профилактическое обслуживание','Preventive maintenance overdue'],
  updating:['Обновляется','Updating'],outdated:['Требует обновления','Outdated'],current:['Актуально','Current'],reserved:['Зарезервировано','Reserved'],lost:['Утеряно','Lost'],stopped:['Остановлено','Stopped'],
  wakeonlan:['Включить по сети (WakeOnLan)','Wake-on-LAN (WakeOnLan)'],forceinventory:['Инвентаризация (ForceInventory)','Force inventory (ForceInventory)'],restart:['Перезагрузка (Restart)','Restart'],shutdown:['Выключение (Shutdown)','Shutdown'],defenderscan:['Проверка Defender (DefenderScan)','Defender scan (DefenderScan)'],flushdns:['Очистка DNS (FlushDns)','Flush DNS (FlushDns)'],windowsupdatescan:['Проверка Windows Update (WindowsUpdateScan)','Windows Update scan (WindowsUpdateScan)'],configurewakeonlan:['Настроить WOL (ConfigureWakeOnLan)','Configure WOL (ConfigureWakeOnLan)'],ping:['Ping','Ping'],snmprefresh:['Опрос SNMP (SnmpRefresh)','SNMP refresh (SnmpRefresh)'],

  unknown:['Неизвестно','Unknown'], online:['В сети','Online'], offline:['Не в сети','Offline'], warning:['Предупреждение','Warning'],critical:['Критично','Critical'],maintenance:['Обслуживание','Maintenance'],
  queued:['В очереди','Queued'],dispatched:['Отправлено','Dispatched'],running:['Выполняется','Running'],succeeded:['Выполнено','Succeeded'],failed:['Ошибка','Failed'],cancelled:['Отменено','Cancelled'],
  pending:['Ожидает','Pending'],sent:['Отправлено','Sent'],deadletter:['Не доставлено','Dead letter'],
  open:['Открыто','Open'],resolved:['Закрыто','Resolved'],info:['Информация','Info'],checking:['Проверка','Checking'],active:['Активно','Active'],archived:['В архиве','Archived'],enabled:['Включено','Enabled'],disabled:['Отключено','Disabled'],
  true:['Да','Yes'],false:['Нет','No'],yes:['Да','Yes'],no:['Нет','No'],
  windowspc:['ПК Windows','Windows PC'],windowsserver:['Сервер Windows','Windows server'],linuxserver:['Сервер Linux','Linux server'],printer:['Принтер','Printer'],switch:['Коммутатор','Switch'],router:['Маршрутизатор','Router'],accesspoint:['Точка доступа','Access point'],ups:['ИБП','UPS'],nas:['NAS','NAS'],hypervisor:['Гипервизор','Hypervisor'],other:['Другое','Other'],
  administrator:['Администратор','Administrator'],'it engineer':['ИТ-инженер','IT engineer'],agent:['Агент','Agent'],relay:['Ретранслятор','Relay'],
  alertopened:['Открытие инцидента','Alert opened'],alertresolved:['Закрытие инцидента','Alert resolved'],deviceoffline:['Устройство не в сети','Device offline'],deviceonline:['Устройство в сети','Device online'],metricthreshold:['Порог метрики','Metric threshold'],schedule:['Расписание','Schedule'],inventorychanged:['Изменение инвентаризации','Inventory changed'],
  greaterthan:['Больше','Greater than'],greaterorequal:['Больше или равно','Greater or equal'],lessthan:['Меньше','Less than'],lessorequal:['Меньше или равно','Less or equal'],equal:['Равно','Equal'],notequal:['Не равно','Not equal'],
  instock:['На складе','In stock'],inuse:['В эксплуатации','In use'],retired:['Выведено из эксплуатации','Retired'],repair:['В ремонте','In repair'],disposed:['Списано','Disposed'],
  connected:['Подключено','Connected'],disconnected:['Отключено','Disconnected'],success:['Успешно','Success'],error:['Ошибка','Error'],up:['В сети','Up'],down:['Не в сети','Down'],ok:['Норма','OK'],
};
export function statusText(value:string|number|null|undefined):string{
  if(value==null||value==='')return '—';
  const text=String(value), pair=terms[text.toLowerCase()];return pair?t(...pair):text;
}
// Stable known server response phrases. Unknown diagnostics are displayed verbatim, not guessed.
const errors: Record<string,string> = {
 "Unsupported automation trigger":"Неподдерживаемый триггер автоматизации.",
 "Automation name is required":"Введите название автоматизации.",
 "Automation name is too long":"Название автоматизации слишком длинное.",
 "TriggerJson is too large":"TriggerJson слишком велик.",
 "ActionsJson is too large":"ActionsJson слишком велик.",
 "TriggerJson must be a JSON object":"TriggerJson должен быть объектом JSON.",
 "MetricThreshold requires metricKey":"Для MetricThreshold требуется metricKey.",
 "MetricThreshold requires numeric threshold":"Для MetricThreshold нужен числовой порог.",
 "MetricThreshold operator must be one of >, >=, <, <=, ==, !=":"Оператор MetricThreshold: >, >=, <, <=, == или !=.",
 "Schedule requires hour between 0 and 23":"Час расписания должен быть от 0 до 23.",
 "Schedule requires minute between 0 and 59":"Минуты расписания должны быть от 0 до 59.",
 "Schedule days must be an array":"Дни расписания должны быть массивом.",
 "Schedule days must contain integers 0..6":"Дни расписания должны содержать целые числа 0..6.",
 "Unknown alert severity":"Неизвестный уровень оповещения.",
 "alertRuleId must be a GUID":"alertRuleId должен быть GUID.",
 "ActionsJson must be a JSON array":"ActionsJson должен быть массивом JSON.",
 "Automation must contain at least one action":"Автоматизация должна содержать минимум одно действие.",
 "Automation cannot contain more than 50 actions":"Не более 50 действий автоматизации.",
 "Each automation action must be an object":"Каждое действие должно быть объектом.",
 "Each automation action requires type":"Каждое действие должно иметь поле type.",
 "Automation action args must be an object":"Аргументы действия должны быть объектом.",
 "Automation action args are too large":"Аргументы действия слишком велики.",
 "Invalid automation JSON or field type":"Некорректный JSON или тип поля автоматизации.",
 "Unknown deviceKind":"Неизвестный тип устройства.",
 "deviceId must be a GUID":"deviceId должен быть GUID.",
 "siteId must be a GUID":"siteId должен быть GUID.",
 "Command type is required":"Укажите тип команды.",
 "Package/update commands must be created through their dedicated deployment API":"Команды установки и обновления создаются через отдельный API развёртывания.",
 "Command arguments must be a JSON object":"Аргументы команды должны быть объектом JSON.",

 'Username must contain 3 to 128 characters':'Логин должен содержать от 3 до 128 символов.',
 'Role must be Administrator or IT Engineer':'Выберите роль Administrator или IT Engineer.',
 'Password must contain at least 12 characters and must not be a placeholder':'Пароль должен содержать минимум 12 символов и не быть заглушкой.',
 'Username already exists':'Такой логин уже существует.',
 'Site name is required and must be <= 160 characters':'Введите название площадки (до 160 символов).',
 'Site code must be 2-64 characters: a-z, 0-9, _ or -':'Код площадки: 2–64 символа, a-z, 0-9, _ или -.',
 'Site code already exists':'Такой код площадки уже существует.',
 'Site is still referenced by relays, devices, alert rules or automations':'Площадка всё ещё используется ретрансляторами, устройствами, правилами или автоматизацией.',
 'Relay name must be 1-200 characters':'Название ретранслятора должно содержать 1–200 символов.',
 'Relay name already exists on this site':'На площадке уже есть ретранслятор с таким именем.',
 'Relay still has assigned devices':'К ретранслятору всё ещё привязаны устройства.',
 'Device name must be 1-200 characters':'Название устройства должно содержать 1–200 символов.',
 'BroadcastAddress must be a valid IPv4 address':'Широковещательный адрес должен быть корректным IPv4.',
 'MetadataJson is too large':'Метаданные слишком велики.',
 'MetadataJson must contain a JSON object':'MetadataJson должен содержать объект JSON.',
 'MetadataJson must contain valid JSON':'MetadataJson должен содержать корректный JSON.',
 'maintenanceUntil/maintenanceReason require maintenance=true':'Срок и причина обслуживания требуют maintenance=true.',
 'deviceIds required':'Выберите устройства.',
 'Maintenance limit is 500 devices':'Лимит обслуживания — 500 устройств.',
 'At least one metric key is required':'Укажите минимум один ключ метрики.',
 'Archived devices cannot receive commands':'Архивные устройства не могут получать команды.',
 'Command arguments are too large':'Аргументы команды слишком велики.',
 'Bulk command limit is 500 devices':'Лимит массовой команды — 500 устройств.',
 'Command is no longer queued and cannot be cancelled safely':'Команда уже не в очереди; безопасная отмена невозможна.',
 'Site not found':'Площадка не найдена.',
 'Channel name is required and must be <= 200 characters':'Введите название канала (до 200 символов).',
 'Channel name must be 1-200 characters':'Название канала должно содержать 1–200 символов.',
 'kind must be Webhook or Telegram':'Тип должен быть Webhook или Telegram.',
 'config is required':'Нужна конфигурация.',
 'config is required when changing channel kind':'При изменении типа канала требуется конфигурация.',
 'Channel is still bound to alert rules':'Канал всё ещё используется правилами оповещений.',
 'At most 50 notification channels may be bound to one alert rule':'К одному правилу можно привязать не более 50 каналов.',
 'One or more notification channels do not exist':'Один или несколько каналов не существуют.',
 'Sent notification cannot be retried':'Уже отправленное уведомление нельзя повторить.',
 'multipart/form-data required':'Требуется multipart/form-data.',
 'file required':'Выберите файл.',
 'update package too large (maximum 512 MiB)':'Пакет обновления слишком велик (максимум 512 МиБ).',
 'target must be Agent or Relay':'Цель должна быть Agent или Relay.',
 'platform must be win-x64 or linux-x64':'Платформа должна быть win-x64 или linux-x64.',
 'Agent updates currently support win-x64 only':'Обновление агента поддерживает только win-x64.',
 'version must be a numeric dotted version, e.g. 0.5.9':'Версия должна состоять из чисел через точку, например 0.5.9.',
 'A .zip update artifact is required':'Выберите ZIP-архив обновления.',
 'An update artifact for this target/platform/version already exists':'Пакет для этой цели, платформы и версии уже существует.',
 'update package not found':'Пакет обновления не найден.',
 'deviceIds required for Agent update':'Выберите устройства для обновления агента.',
 'Update deployment limit is 500 Agents':'Лимит обновления — 500 агентов.',
 'relayIds required for Relay update':'Выберите ретрансляторы для обновления.',
 'Update deployment limit is 100 Relays':'Лимит обновления — 100 ретрансляторов.',
 'Update artifact has active deployment commands':'Для обновления ещё выполняются команды.',
 'package too large':'Пакет слишком велик.',
 'packageType must be MSI or EXE':'Тип пакета должен быть MSI или EXE.',
 'Invalid file name':'Недопустимое имя файла.',
 'Package name or version is too long':'Название пакета или версия слишком длинные.',
 'Deployment limit is 500 devices':'Лимит развёртывания — 500 устройств.',
 'silentArgs must be <= 1000 characters':'Аргументы silentArgs должны содержать не более 1000 символов.',
 'package not found':'Пакет не найден.',
 'Package still has active deployment commands':'Для пакета ещё выполняются команды развёртывания.',
 'Archived assets must be restored before editing':'Сначала восстановите архивный актив.',
 'Archive the asset before permanent deletion':'Перед окончательным удалением архивируйте актив.',
};
const reverseErrors: Record<string,string> = {
 'Нельзя отключить или понизить последнего Administrator':'The last Administrator cannot be disabled or demoted.',
 'На устройстве нет активного CompanyMonitor Agent':'The device has no active CompanyMonitor Agent.',
 'У устройства не назначен Relay':'No Relay is assigned to this device.',
 'Wake-on-LAN не настроен: требуется MAC и включённый WOL в карточке устройства':'Wake-on-LAN is not configured: a MAC address and enabled WOL are required in the device settings.',
};
export function errorText(value:unknown):string{
  const raw=value instanceof Error?value.message:String(value ?? '');
  let diagnostic=raw;
  try {const obj=JSON.parse(raw); if(typeof obj.error==='string') diagnostic=obj.error;else if(typeof obj.title==='string') diagnostic=obj.title;}catch{/* non-JSON */}
  const http:Record<string,[string,string]>={'401':['Вход не выполнен (401).','Authentication required (401).'],'Unauthorized':['Вход не выполнен (401).','Authentication required (401).'],'403':['Недостаточно прав (403).','Permission denied (403).'],'404':['Не найдено (404).','Not found (404).'],'409':['Конфликт данных (409).','Data conflict (409).'],'429':['Слишком много запросов (429).','Too many requests (429).'],'500':['Ошибка сервера (500).','Server error (500).'],'Failed to fetch':['Не удалось подключиться к серверу.','Could not connect to the server.'],'NetworkError when attempting to fetch resource.':['Не удалось подключиться к серверу.','Could not connect to the server.']};
  if(http[diagnostic])return t(...http[diagnostic]);
  const translated=language==='ru'?errors[diagnostic]:reverseErrors[diagnostic];
  return translated && translated!==diagnostic ? translated+' ('+diagnostic+')' : raw||t('Неизвестная ошибка.','Unknown error.');
}
