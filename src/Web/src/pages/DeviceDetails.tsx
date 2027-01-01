import { t, statusText, formatDate, errorText } from '../i18n';
import {useEffect,useMemo,useState} from 'react';
import {useParams} from 'react-router-dom';
import {api,download,post,put} from '../services/api';
import Status from '../components/Status';
import MetricHistory from '../components/MetricHistory';

const fmt=(n:any)=>typeof n==='number'?new Intl.NumberFormat(t("ru-RU","en-US"),{maximumFractionDigits:1}).format(n):String(n??'—');

function Inventory({value}:{value:any}){
  if(!value)return <p className="muted">{t("Полный snapshot ещё не получен.","A full inventory snapshot has not been received yet.")}</p>;
  const win=value.windows||{};
  const rows=[
    [t("Производитель","Manufacturer"),win.computer?.Manufacturer],[t("Модель","Model"),win.computer?.Model],
    [t("Серийный номер BIOS","BIOS serial number"),win.bios?.SerialNumber],['BIOS',win.bios?.SMBIOSBIOSVersion],
    [t("Материнская плата","Motherboard"),win.baseboard?.Product],[t("ОЗУ, байт","RAM (bytes)"),win.computer?.TotalPhysicalMemory],
    [t("Архитектура","Architecture"),value.architecture],['.NET',value.framework]
  ];
  return <>
    <div className="kv">{rows.filter(x=>x[1]!=null).map(([k,v])=><div key={String(k)}><span>{k}</span><b>{fmt(v)}</b></div>)}</div>
    {win.cpu?.length>0&&<><h4>CPU</h4><div className="inventory-list">{win.cpu.map((c:any,i:number)=><div key={i}><b>{c.Name}</b><small>{c.NumberOfCores} {t("ядер","cores")} / {c.NumberOfLogicalProcessors} {t("потоков","threads")} · {c.MaxClockSpeed} MHz</small></div>)}</div></>}
    {win.physicalDisks?.length>0&&<><h4>{t("Физические диски","Physical disks")}</h4><table><thead><tr><th>{t("Диск","Disk")}</th><th>{t("Состояние","Health")}</th><th>{t("Тип","Type")}</th><th>{t("Температура","Temperature")}</th><th>{t("Износ","Wear")}</th></tr></thead><tbody>{win.physicalDisks.map((d:any,i:number)=><tr key={i}><td>{d.friendlyName||'—'}<small>{d.serial||''}</small></td><td>{d.health?statusText(d.health):'—'}</td><td>{d.media||d.bus||'—'}</td><td>{d.temperature!=null?`${d.temperature} °C`:'—'}</td><td>{d.wear!=null?`${d.wear}%`:'—'}</td></tr>)}</tbody></table></>}
    {win.defender&&<><h4>{t("Безопасность Windows","Windows security")}</h4><div className="kv"><div><span>Defender</span><b>{win.defender.antivirusEnabled?t("Включён","Enabled"):t("Выключен","Disabled")}</b></div><div><span>{t("Защита в реальном времени","Real-time protection")}</span><b>{win.defender.realTimeProtectionEnabled?t("Включён","Enabled"):t("Выключен","Disabled")}</b></div><div><span>{t("Сигнатуры","Signatures")}</span><b>{win.defender.signatureVersion||'—'}</b></div></div></>}
    <details><summary>{t("Полный JSON inventory","Full inventory JSON")}</summary><pre className="json">{JSON.stringify(value,null,2)}</pre></details>
  </>;
}

export default function DeviceDetails(){
  const {id}=useParams();
  const [x,setX]=useState<any>();
  const [msg,setMsg]=useState('');
  const [busy,setBusy]=useState('');
  const [serviceName,setServiceName]=useState('');
  const [pid,setPid]=useState('');
  const [shellType,setShellType]=useState<'PowerShell'|'Cmd'>('PowerShell');
  const [shellText,setShellText]=useState('');
  const [serviceFilter,setServiceFilter]=useState('');
  const [processFilter,setProcessFilter]=useState('');
  const [maintenanceHours,setMaintenanceHours]=useState('4');
  const [maintenanceReason,setMaintenanceReason]=useState('');
  let role='';try{role=JSON.parse(sessionStorage.getItem('cm_user')||'{}').role||''}catch{}
  const admin=role==='Administrator';
  const load=()=>api('/api/devices/'+id).then(setX).catch(e=>setMsg(errorText(e)));
  useEffect(()=>{load();const t=setInterval(load,15000);return()=>clearInterval(t)},[id]);
  const latest=useMemo(()=>{const a=(x?.metrics||[]) as any[];const m=new Map<string,any>();for(const v of a)if(!m.has(v.key))m.set(v.key,v);return [...m.values()]},[x]);
  const commandRows=useMemo(()=>{
    const parse=(type:string)=>{const c=(x?.commands||[]).find((v:any)=>v.type===type&&v.state==='Succeeded'&&v.resultText);if(!c)return[];try{const rows=JSON.parse(c.resultText);return Array.isArray(rows)?rows:[]}catch{return[]}};
    return {services:parse('ServiceList'),processes:parse('ProcessList')};
  },[x]);
  if(!x)return <div className="card" role={msg?"alert":"status"}>{msg||t("Загрузка…","Loading…")}</div>;
  const d=x.device;

  async function cmd(type:string,args:any={}){
    setBusy(type);setMsg('');
    try{await post(`/api/devices/${id}/commands`,{type,arguments:args});setMsg(t(`Команда ${type} поставлена в очередь`,`Command ${type} queued`));setTimeout(load,1200)}
    catch(e:any){setMsg(errorText(e))}finally{setBusy('')}
  }
  async function toggleWol(){
    try{await put(`/api/devices/${id}`,{wakeOnLanEnabled:!d.wakeOnLanEnabled});await load();setMsg(!d.wakeOnLanEnabled?t("WOL разрешён для устройства","WOL enabled for device"):t("WOL отключён","WOL disabled"))}
    catch(e:any){setMsg(errorText(e))}
  }
  async function runService(type:'ServiceStart'|'ServiceStop'){
    const name=serviceName.trim();if(!name){setMsg(t("Укажите имя Windows-службы","Enter the Windows service name"));return}await cmd(type,{name});
  }
  async function killProcess(){
    if(!/^\d+$/.test(pid)||Number(pid)<=0){setMsg(t("Укажите корректный PID","Enter a valid PID"));return}await cmd('ProcessKill',{pid});
  }
  async function runShell(){
    const text=shellText.trim();if(!text){setMsg(t("Введите команду или скрипт","Enter a command or script"));return}
    await cmd(shellType,shellType==='PowerShell'?{script:text}:{command:text});
  }
  async function startMaintenance(){
    const hours=maintenanceHours==='indefinite'?null:Number(maintenanceHours);
    if(hours!==null&&(!Number.isFinite(hours)||hours<=0)){setMsg(t("Некорректная длительность обслуживания","Invalid maintenance duration"));return}
    const maintenanceUntil=hours===null?null:new Date(Date.now()+hours*3600000).toISOString();
    try{await put(`/api/devices/${id}`,{maintenance:true,maintenanceUntil,maintenanceReason:maintenanceReason.trim()||null});await load();setMsg(hours===null?t("Режим обслуживания включён без срока","Maintenance enabled indefinitely"):t(`Режим обслуживания включён на ${hours} ч`,`Maintenance enabled for ${hours} h`))}catch(e:any){setMsg(errorText(e))}
  }
  async function endMaintenance(){
    try{await put(`/api/devices/${id}`,{maintenance:false});await load();setMsg(t("Режим обслуживания завершён","Maintenance ended"))}catch(e:any){setMsg(errorText(e))}
  }

  return <>
    <div className="card hero"><div><small>{statusText(d.kind)}</small><h2>{d.name}</h2><p>{d.ipAddress||'—'} · {d.macAddress||'—'} · {d.osName||''} {d.osVersion||''}</p><small className="muted">{t("Последний контакт:","Last contact:")} {d.lastSeenAt?formatDate(d.lastSeenAt):'—'} · Agent {d.agentVersion||'—'}</small></div><Status state={d.state}/></div>
    {d.archivedAt&&<div className="notice">{t("Устройство архивировано","Device archived")} {formatDate(d.archivedAt)}{d.archivedBy?` ${t("пользователем","by")} ${d.archivedBy}`:''}. {t("Мониторинг и команды приостановлены.","Monitoring and commands are paused.")}</div>}
    {!d.archivedAt&&d.state==='Maintenance'&&<div className="notice"><b>{t("Режим обслуживания активен.","Maintenance mode is active.")}</b>{d.maintenanceReason?` ${d.maintenanceReason}`:''}<br/><small>{d.maintenanceUntil?t(`Автоматическое завершение: ${formatDate(d.maintenanceUntil)}`,`Automatic end: ${formatDate(d.maintenanceUntil)}`):t("Без автоматического завершения","No automatic end")}{d.maintenanceBy?t(` · включил ${d.maintenanceBy}`,` · enabled by ${d.maintenanceBy}`):''}</small></div>}
    {msg&&<div className="notice">{msg}</div>}
    <div className="actions">
      {!d.archivedAt&&d.relayId&&<button disabled={!!busy||!d.wakeOnLanEnabled} onClick={()=>cmd('WakeOnLan')}>{t("Включить WOL","Wake via WOL")}</button>}
      {!d.archivedAt&&d.managed&&<><button disabled={!!busy} onClick={()=>cmd('Restart')}>{t("Перезагрузить","Restart")}</button><button disabled={!!busy} onClick={()=>cmd('Shutdown')}>{t("Выключить","Shutdown")}</button><button disabled={!!busy} onClick={()=>cmd('ForceInventory')}>{t("Обновить inventory","Refresh inventory")}</button><button disabled={!!busy} onClick={()=>cmd('ConfigureWakeOnLan')}>{t("Настроить WOL в Windows","Configure WOL in Windows")}</button></>}
      {!d.archivedAt&&d.relayId&&<button disabled={!!busy} onClick={()=>cmd('Ping')}>{t("Ping через Relay","Ping via Relay")}</button>}
      {!d.archivedAt&&<><button className="ghost" onClick={toggleWol}>{d.wakeOnLanEnabled?t("Отключить WOL","Disable WOL"):t("Разрешить WOL","Enable WOL")}</button>{d.state==='Maintenance'&&<button className="ghost" onClick={endMaintenance}>{t("Завершить обслуживание","End maintenance")}</button>}</>}
      {!d.archivedAt&&d.ipAddress&&<button className="ghost" onClick={()=>download(`/api/devices/${id}/rdp`,`${d.name}.rdp`)}>RDP</button>}
      {admin&&<button className="ghost" onClick={async()=>{if(!d.archivedAt&&!confirm(t("Архивировать устройство? Незавершённые команды будут отменены, мониторинг остановлен до восстановления.","Archive this device? Pending commands will be cancelled and monitoring will stop until restored.")))return;try{await post(`/api/devices/${id}/${d.archivedAt?'restore':'archive'}`,{});await load();setMsg(d.archivedAt?t("Устройство восстановлено из архива","Device restored from archive"):t("Устройство перемещено в архив","Device moved to archive"))}catch(e:any){setMsg(errorText(e))}}}>{d.archivedAt?t("Восстановить из архива","Restore from archive"):t("Архивировать устройство","Archive device")}</button>}
    </div>

    {!d.archivedAt&&d.state!=='Maintenance'&&<div className="card"><div className="toolbar"><h3>{t("Режим обслуживания","Maintenance mode")}</h3><small className="muted">{t("Алерты и автоматизации для устройства временно подавляются","Alerts and automations for this device are temporarily suppressed")}</small></div><div className="rule-grid"><label>{t("Длительность","Duration")}<select value={maintenanceHours} onChange={e=>setMaintenanceHours(e.target.value)}><option value="1">{t("1 час","1 hour")}</option><option value="4">{t("4 часа","4 hours")}</option><option value="8">{t("8 часов","8 hours")}</option><option value="24">{t("24 часа","24 hours")}</option><option value="72">{t("3 дня","3 days")}</option><option value="168">{t("7 дней","7 days")}</option><option value="indefinite">{t("Без срока","Indefinite")}</option></select></label><label>{t("Причина","Reason")}<input maxLength={512} placeholder={t("Например: замена SSD","Example: SSD replacement")} value={maintenanceReason} onChange={e=>setMaintenanceReason(e.target.value)}/></label></div><button className="ghost" onClick={startMaintenance}>{t("Начать обслуживание","Start maintenance")}</button></div>}

    {!d.archivedAt&&d.managed&&<div className="card"><div className="toolbar"><h3>{t("Управление Windows","Windows management")}</h3><small className="muted">{t("Оперативные команды выполняются службой Agent","Commands are executed by the Agent service")}</small></div>
      <div className="actions">
        <button className="ghost" disabled={!!busy} onClick={()=>cmd('Lock')}>{t("Заблокировать сеанс","Lock session")}</button>
        <button className="ghost" disabled={!!busy} onClick={()=>cmd('DefenderScan')}>{t("Быстрая проверка Defender","Defender quick scan")}</button>
        <button className="ghost" disabled={!!busy} onClick={()=>cmd('WindowsUpdateScan')}>{t("Проверить Windows Update","Check Windows Update")}</button>
        <button className="ghost" disabled={!!busy} onClick={()=>cmd('GpUpdate')}>gpupdate /force</button>
        <button className="ghost" disabled={!!busy} onClick={()=>cmd('FlushDns')}>{t("Очистить DNS","Flush DNS")}</button>
      </div>
      <div className="grid two compact-grid">
        <div className="form"><div className="toolbar"><h4>{t("Windows-служба","Windows service")}</h4><button className="ghost" disabled={!!busy} onClick={()=>cmd('ServiceList')}>{t("Обновить список","Refresh list")}</button></div><label>{t("Имя службы","Service name")}<input maxLength={256} placeholder={t("Например: Spooler","Example: Spooler")} value={serviceName} onChange={e=>setServiceName(e.target.value)}/></label><div className="actions"><button disabled={!!busy||!serviceName.trim()} onClick={()=>runService('ServiceStart')}>{t("Запустить","Start")}</button><button className="ghost" disabled={!!busy||!serviceName.trim()} onClick={()=>runService('ServiceStop')}>{t("Остановить","Stop")}</button></div>{commandRows.services.length>0&&<><input className="list-filter" placeholder={t("Фильтр служб","Filter services")} value={serviceFilter} onChange={e=>setServiceFilter(e.target.value)}/><div className="runtime-list">{commandRows.services.filter((v:any)=>`${v.name} ${v.displayName} ${v.status}`.toLowerCase().includes(serviceFilter.toLowerCase())).slice(0,200).map((v:any)=><button type="button" className="runtime-row" key={v.name} onClick={()=>setServiceName(v.name)}><span><b>{v.displayName||v.name}</b><small>{v.name}</small></span><span className={'status '+(v.status==='Running'?'online':'maintenance')}>{statusText(v.status)}</span></button>)}</div></>}</div>
        <div className="form"><div className="toolbar"><h4>{t("Процессы","Processes")}</h4><button className="ghost" disabled={!!busy} onClick={()=>cmd('ProcessList')}>{t("Обновить список","Refresh list")}</button></div><label>PID<input inputMode="numeric" placeholder={t("Например: 4242","Example: 4242")} value={pid} onChange={e=>setPid(e.target.value)}/></label><div className="actions"><button className="ghost" disabled={!!busy||!pid} onClick={killProcess}>{t("Завершить процесс","Kill process")}</button></div>{commandRows.processes.length>0&&<><input className="list-filter" placeholder={t("Фильтр процессов","Filter processes")} value={processFilter} onChange={e=>setProcessFilter(e.target.value)}/><div className="runtime-list">{commandRows.processes.filter((v:any)=>`${v.pid} ${v.name}`.toLowerCase().includes(processFilter.toLowerCase())).slice(0,200).map((v:any)=><button type="button" className="runtime-row" key={v.pid} onClick={()=>setPid(String(v.pid))}><span><b>{v.name}</b><small>PID {v.pid}</small></span><span>{v.memoryBytes?`${fmt(v.memoryBytes/1048576)} MB`:'—'}</span></button>)}</div></>}</div>
      </div>
      {admin&&<div className="admin-console"><div className="toolbar"><h4>{t("Администраторская консоль","Administrator console")}</h4><small className="muted">{t("Произвольная команда выполняется от имени службы Agent (SYSTEM)","Arbitrary commands run as the Agent service account (SYSTEM)")}</small></div><div className="row"><select value={shellType} onChange={e=>setShellType(e.target.value as 'PowerShell'|'Cmd')}><option>PowerShell</option><option>Cmd</option></select><button disabled={!!busy||!shellText.trim()} onClick={runShell}>{t("Выполнить","Run")}</button></div><textarea className="mono" rows={6} maxLength={60000} placeholder={shellType==='PowerShell'?'Get-Service | Where-Object Status -eq Running':'whoami && ipconfig /all'} value={shellText} onChange={e=>setShellText(e.target.value)}/><small className="muted">{t("Результат появится в истории команд ниже. Доступно только Administrator.","Results will appear in the command history below. Administrators only.")}</small></div>}
    </div>}

    <MetricHistory deviceId={id!} keys={d.kind==='Printer'?['printer.toner.black_percent','printer.error_count','network.ping_ms']:['cpu.load','memory.used_percent','disk.free_percent_min','network.ping_ms']}/>
    <div className="grid two"><div className="card"><h3>{t("Текущие метрики","Current metrics")}</h3>{latest.length?latest.map((m:any)=><div className="barrow" key={m.key}><span>{m.key}</span><b>{fmt(m.value)} {m.unit||''}</b></div>):<p className="muted">{t("Нет метрик","No metrics")}</p>}</div><div className="card"><h3>{t("Сеть / WOL","Network / WOL")}</h3><div className="kv"><div><span>IP</span><b>{d.ipAddress||'—'}</b></div><div><span>MAC</span><b>{d.macAddress||'—'}</b></div><div><span>{t("Широковещательный адрес","Broadcast")}</span><b>{d.broadcastAddress||'—'}</b></div><div><span>WOL</span><b>{d.wakeOnLanEnabled?t("Разрешён","Enabled"):t("Отключён","Disabled")}</b></div></div>{(x.interfaces||[]).length>0&&<table><thead><tr><th>{t("Интерфейс","Interface")}</th><th>MAC</th><th>{t("Соединение","Link")}</th><th>{t("Скорость","Speed")}</th></tr></thead><tbody>{x.interfaces.map((n:any)=><tr key={n.id}><td>{n.name}<small>ifIndex {n.ifIndex}</small></td><td>{n.macAddress||'—'}</td><td>{n.isUp?t('В сети','UP'):t('Не в сети','DOWN')}</td><td>{n.speedBps?`${fmt(n.speedBps/1e6)} Mbps`:'—'}</td></tr>)}</tbody></table>}</div></div>
    <div className="card"><h3>{t("Последний inventory snapshot","Latest inventory snapshot")}</h3><small className="muted">{x.latestSnapshot?.capturedAt?formatDate(x.latestSnapshot.capturedAt):'—'}</small><Inventory value={x.latestSnapshot?.payload}/></div>
    <div className="grid two"><div className="card"><h3>{t("Изменения","Changes")}</h3>{(x.changes||[]).slice(0,30).map((c:any)=><div className="event" key={c.id}><b>{statusText(c.category)}</b><span>{c.path}</span><small>{formatDate(c.detectedAt)}</small></div>)}</div><div className="card"><h3>{t("Активные и прошлые алерты","Active and past alerts")}</h3>{(x.alerts||[]).slice(0,30).map((a:any)=><div className="event" key={a.id}><b>{statusText(a.severity)}: {a.title}</b><span>{a.description}</span><small>{a.resolvedAt?t("Закрыт","Resolved"):t("Активен","Active")} · {formatDate(a.openedAt)}</small></div>)}</div></div>
    <div className="card"><h3>{t("История команд","Command history")}</h3><table><thead><tr><th>{t("Команда","Command")}</th><th>{t("Статус","Status")}</th><th>{t("Когда","When")}</th><th>{t("Результат","Result")}</th><th></th></tr></thead><tbody>{(x.commands||[]).map((c:any)=><tr key={c.id}><td>{c.type}</td><td>{statusText(c.state)}</td><td>{formatDate(c.createdAt)}</td><td className="mono">{c.resultText||'—'}</td><td>{c.state==='Queued'&&<button className="ghost" onClick={async()=>{try{await post(`/api/commands/${c.id}/cancel`,{});setMsg(t("Команда отменена","Command cancelled"));await load()}catch(e:any){setMsg(errorText(e))}}}>{t("Отменить","Cancel")}</button>}</td></tr>)}</tbody></table>{!(x.commands||[]).length&&<div className="empty">{t("Команд пока нет.","No commands yet.")}</div>}</div>
  </>;
}
