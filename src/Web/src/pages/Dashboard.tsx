import { t, statusText, formatDate } from '../i18n';
import {useEffect,useState} from 'react';
import {Link} from 'react-router-dom';
import {api} from '../services/api';
type DashboardData={total:number;online:number;offline:number;warning:number;maintenance:number;activeAlerts:number;criticalAlerts:number;relaysOnline:number;relaysTotal:number;sites:number;archivedDevices:number;byKind:Record<string,number>;lastChanges:{id:number;category:string;path:string;detectedAt:string}[];generatedAt:string};
export default function Dashboard(){
  const [data,setData]=useState<DashboardData>(),[error,setError]=useState(false),[reload,setReload]=useState(0);
  useEffect(()=>{
    let active=true; const load=()=>api<DashboardData>('/api/dashboard').then(d=>{if(active){setData(d);setError(false)}}).catch(()=>{if(active)setError(true)});
    load();const timer=setInterval(load,30000);return()=>{active=false;clearInterval(timer)}
  },[reload]);
  if(!data)return <div className="card" role={error?'alert':'status'}>{error?<><h3>{t("Не удалось загрузить обзор","Unable to load overview")}</h3><p className="muted">{t("Проверьте соединение с сервером.","Check your connection to the server.")}</p><button onClick={()=>setReload(x=>x+1)}>{t("Повторить","Try again")}</button></>:<>{t("Загрузка…","Loading…")}</>}</div>;
  const cards=[[t("Устройства","Devices"),data.total,''],[t("В сети","Online"),data.online,'good'],[t("Не в сети","Offline"),data.offline,'bad'],[t("Предупреждения","Warnings"),data.warning,'warn'],[t("Обслуживание","Maintenance"),data.maintenance,'muted-value'],[t("Активные оповещения","Active alerts"),data.activeAlerts,'warn'],[t("Критические","Critical"),data.criticalAlerts,'bad'],[t("Relay в сети","Relays online"),`${data.relaysOnline}/${data.relaysTotal}`,'good'],[t("Площадки","Sites"),data.sites,''],[t("В архиве","Archived"),data.archivedDevices,'muted-value']];
  return <>
    <div className="dashboard-hero"><div><p className="eyebrow">{t("ОБЗОР ИНФРАСТРУКТУРЫ","INFRASTRUCTURE OVERVIEW")}</p><h1>{t("Ваша инфраструктура","Your infrastructure")}</h1><p className="muted">{t("Устройства, события и состояние площадок в одном месте.","Devices, events and site health in one place.")}</p></div><Link className="button ghost" to="/devices">{t("К устройствам →","Go to devices →")}</Link></div>
    {error&&<div className="notice" role="alert">{t("Связь с сервером потеряна. Показаны последние полученные данные.","Connection to the server lost. Showing the most recent data.")} <button className="ghost" onClick={()=>setReload(x=>x+1)}>{t("Обновить","Refresh")}</button></div>}
    <div className="grid metrics">{cards.map(([name,value,tone])=><div className={`card metric ${tone}`} key={name}><small>{name}</small><strong>{value}</strong></div>)}</div>
    {!data.total&&<div className="card onboarding"><h3>{t("Подключите первое устройство","Connect your first device")}</h3><p className="muted">{t("Установите Windows Agent или добавьте Office Relay на разрешённой площадке. Перед установкой настройте HTTPS и ключи регистрации.","Install the Windows Agent or add an Office Relay at an authorized site. Configure HTTPS and enrollment keys before installation.")}</p><Link className="button" to="/infrastructure">{t("Перейти к площадкам →","Go to sites →")}</Link></div>}
    <div className="grid two"><div className="card"><h3>{t("Типы устройств","Device types")}</h3>{Object.entries(data.byKind||{}).map(([k,v])=><div className="barrow" key={k}><span>{statusText(k)}</span><b>{v}</b></div>)}{!Object.keys(data.byKind||{}).length&&<p className="muted">{t("Пока нет зарегистрированных устройств.","No devices enrolled yet.")}</p>}</div>
    <div className="card"><h3>{t("Последние изменения","Recent changes")}</h3>{(data.lastChanges||[]).map(x=><div className="event" key={x.id}><b>{statusText(x.category)}</b><span>{x.path}</span><small>{formatDate(x.detectedAt)}</small></div>)}{!data.lastChanges.length&&<p className="muted">{t("Здесь появятся изменения после получения и сравнения снимков инвентаризации.","Changes will appear when inventory snapshots are received and compared.")}</p>}</div></div>
    <p className="muted dashboard-stamp">{t("Обновлено:","Updated:")} {formatDate(data.generatedAt)}</p>
  </>;
}
