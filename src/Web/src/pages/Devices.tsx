import {t, statusText, formatDate, errorText} from '../i18n';
import {useEffect,useMemo,useState} from 'react';
import {Link} from 'react-router-dom';
import {api,download,post} from '../services/api';
import type {Device} from '../types/models';
import Status from '../components/Status';

export default function Devices(){
  let role='';try{role=JSON.parse(sessionStorage.getItem('cm_user')||'{}').role||''}catch{}
  const admin=role==='Administrator';
  const[d,setD]=useState<Device[]>([]),[sites,setSites]=useState<any[]>([]),[site,setSite]=useState(''),[q,setQ]=useState(''),[sel,setSel]=useState<string[]>([]),[msg,setMsg]=useState(''),[busy,setBusy]=useState(false),[archived,setArchived]=useState(false),[maintenanceHours,setMaintenanceHours]=useState('4'),[maintenanceReason,setMaintenanceReason]=useState('');
  const load=()=>api<Device[]>(`/api/devices?archived=${archived}`).then(setD);
  useEffect(()=>{api<any[]>('/api/sites').then(setSites).catch(()=>{});load();const t=setInterval(load,30000);return()=>clearInterval(t)},[archived]);
  const siteNames=useMemo(()=>Object.fromEntries(sites.map(x=>[x.id,x.name])),[sites]);
  const rows=useMemo(()=>d.filter(x=>(!site||x.siteId===site)&&(x.name+' '+(x.ipAddress||'')+' '+(x.hostname||'')).toLowerCase().includes(q.toLowerCase())),[d,q,site]);
  const selected=rows.filter(x=>sel.includes(x.id));

  async function bulk(type:string,ids=selected.map(x=>x.id)){
    if(!ids.length||archived)return;setBusy(true);
    try{const r=await post<any>('/api/commands/bulk',{type,deviceIds:ids,arguments:{}});setMsg(t(`Команда ${type}: в очереди ${r.queued?.length??0}, пропущено ${r.skipped?.length??0}`,`Command ${type}: queued ${r.queued?.length??0}, skipped ${r.skipped?.length??0}`));setTimeout(load,1000)}catch(e:any){setMsg(errorText(e))}finally{setBusy(false)}
  }
  async function bulkMaintenance(enabled:boolean){
    const ids=selected.map(x=>x.id);if(!ids.length||archived)return;setBusy(true);setMsg('');
    try{
      const hours=maintenanceHours==='indefinite'?null:Number(maintenanceHours);
      const maintenanceUntil=enabled&&hours!==null?new Date(Date.now()+hours*3600000).toISOString():null;
      const r=await post<any>('/api/devices/maintenance/bulk',{deviceIds:ids,maintenance:enabled,maintenanceUntil,maintenanceReason:enabled?(maintenanceReason.trim()||null):null});
      setMsg(`${enabled?t("Обслуживание включено","Maintenance started"):t("Обслуживание завершено","Maintenance ended")}: ${r.changed?.length??0}, ${t("пропущено","skipped")} ${r.skipped?.length??0}`);await load();
    }catch(e:any){setMsg(errorText(e))}finally{setBusy(false)}
  }
  async function lifecycle(id:string,restore=false){
    if(!admin)return;if(!restore&&!confirm(t("Архивировать устройство? Незавершённые команды будут отменены, мониторинг остановлен до восстановления.","Archive this device? Unfinished commands will be cancelled and monitoring will stop until it is restored.")))return;setBusy(true);setMsg('');
    try{await post(`/api/devices/${id}/${restore?'restore':'archive'}`,{});setMsg(restore?t("Устройство восстановлено из архива","Device restored from archive"):t("Устройство перемещено в архив","Device archived"));setSel([]);await load()}catch(e:any){setMsg(errorText(e))}finally{setBusy(false)}
  }

  const offlineWol=archived?[]:d.filter(x=>x.state==='Offline'&&x.wakeOnLanEnabled&&x.relayId).map(x=>x.id);
  return <><div className="card"><div className="toolbar"><h3>{archived?t("Архив устройств","Device archive"):t("Все устройства","All devices")}</h3><select value={site} onChange={e=>{setSite(e.target.value);setSel([])}}><option value="">{t("Все площадки","All sites")}</option>{sites.map(x=><option key={x.id} value={x.id}>{x.name}</option>)}</select><input placeholder={t("Поиск…","Search…")} value={q} onChange={e=>setQ(e.target.value)}/>{admin&&<button className="ghost" onClick={()=>{setArchived(!archived);setSel([]);setMsg('')}}>{archived?t("Вернуться к активным","Back to active devices"):t("Открыть архив","Open archive")}</button>}{archived&&<button className="ghost" onClick={()=>download('/api/reports/devices.csv?archived=true','devices-archive.csv')}>{t("CSV архива","Archive CSV")}</button>}{!archived&&<button className="ghost" disabled={busy||!offlineWol.length} onClick={()=>bulk('WakeOnLan',offlineWol)}>{t("Включить все отключённые ПК по WOL","Wake all offline WOL devices")} ({offlineWol.length})</button>}</div>
    {!archived&&<><div className="actions"><button disabled={busy||!sel.length} onClick={()=>bulk('WakeOnLan')}>{t("WOL выбранным","Wake selected devices")}</button><button disabled={busy||!sel.length} onClick={()=>bulk('ForceInventory')}>{t("Обновить инвентаризацию выбранных ПК","Refresh selected inventory")}</button><button disabled={busy||!sel.length} onClick={()=>bulk('ConfigureWakeOnLan')}>{t("Настроить WOL выбранным","Configure WOL for selected devices")}</button><button className="ghost" disabled={busy||!sel.length} onClick={()=>bulk('Restart')}>{t("Перезагрузить выбранные ПК","Restart selected devices")}</button><button className="ghost" onClick={()=>setSel(sel.length===rows.length?[]:rows.map(x=>x.id))}>{sel.length===rows.length&&rows.length?t("Снять выбор","Clear selection"):t("Выбрать все","Select all")}</button></div><div className="actions"><select value={maintenanceHours} onChange={e=>setMaintenanceHours(e.target.value)}><option value="1">{t("Обслуживание: 1 час","Maintenance: 1 hour")}</option><option value="4">{t("4 часа","4 hours")}</option><option value="8">{t("8 часов","8 hours")}</option><option value="24">{t("24 часа","24 hours")}</option><option value="72">{t("3 дня","3 days")}</option><option value="168">{t("7 дней","7 days")}</option><option value="indefinite">{t("Без срока","Indefinitely")}</option></select><input maxLength={512} placeholder={t("Причина обслуживания","Maintenance reason")} value={maintenanceReason} onChange={e=>setMaintenanceReason(e.target.value)}/><button className="ghost" disabled={busy||!sel.length} onClick={()=>bulkMaintenance(true)}>{t("В обслуживание","Start maintenance")}</button><button className="ghost" disabled={busy||!sel.length} onClick={()=>bulkMaintenance(false)}>{t("Завершить обслуживание","End maintenance")}</button></div></>}
    {msg&&<div className="notice">{msg}</div>}
    <table><thead><tr>{!archived&&<th></th>}<th>{t("Устройство","Device")}</th><th>{t("Площадка","Site")}</th><th>{t("Тип","Type")}</th><th>IP</th><th>MAC</th><th>{t("Модель","Model")}</th><th>WOL</th><th>{t("Состояние","Status")}</th><th>{archived?t("Архивировано","Archived"):t("Последний контакт","Last seen")}</th>{admin&&<th></th>}</tr></thead><tbody>{rows.map(x=><tr key={x.id}>{!archived&&<td><input type="checkbox" checked={sel.includes(x.id)} onChange={e=>setSel(e.target.checked?[...sel,x.id]:sel.filter(v=>v!==x.id))}/></td>}<td><Link to={'/devices/'+x.id}>{x.name}</Link><small>{x.hostname}</small></td><td>{siteNames[x.siteId]||'—'}</td><td>{statusText(x.kind)}</td><td>{x.ipAddress||'—'}</td><td>{x.macAddress||'—'}</td><td>{[x.vendor,x.model].filter(Boolean).join(' ')||'—'}</td><td>{x.wakeOnLanEnabled?t("Да","Yes"):t("Нет","No")}</td><td><Status state={x.state}/>{x.state==='Maintenance'&&<small>{x.maintenanceUntil?`${t("до","until")} ${formatDate(x.maintenanceUntil)}`:t("без срока","indefinitely")}</small>}</td><td>{archived?(x.archivedAt?formatDate(x.archivedAt):'—'):(x.lastSeenAt&&new Date(x.lastSeenAt).getFullYear()>2000?formatDate(x.lastSeenAt):'—')}</td>{admin&&<td><button className="ghost" disabled={busy} onClick={()=>lifecycle(x.id,archived)}>{archived?t("Восстановить","Restore"):t("Архивировать","Archive")}</button></td>}</tr>)}</tbody></table>
    {!rows.length&&<div className="empty">{archived?t("Архив пуст.","Archive is empty."):t("Устройства не найдены.","No devices found.")}</div>}</div></>;
}
