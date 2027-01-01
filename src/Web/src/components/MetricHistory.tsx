import { t, locale, errorText } from '../i18n';
import {useEffect,useMemo,useState} from 'react';
import {api} from '../services/api';

type Point={at:string;value:number;unit?:string};
type Response={hours:number;series:Record<string,Point[]>};
const labels:Record<string,string>={
  'cpu.load':t('Загрузка ЦП','CPU load'),'memory.used_percent':t('Использование ОЗУ','RAM used'),'disk.free_percent_min':t('Свободно на диске','Disk free'),'network.ping_ms':t('Задержка ping','Ping latency'),
  'printer.toner.black_percent':t('Чёрный тонер','Black toner'),'printer.error_count':t('Ошибки принтера','Printer errors')
};

function Sparkline({rows}:{rows:Point[]}){
  const {points,min,max}=useMemo(()=>{
    if(!rows.length)return{points:'',min:0,max:0};
    const values=rows.map(x=>x.value),min=Math.min(...values),max=Math.max(...values),span=Math.max(0.0001,max-min);
    const pts=rows.map((x,i)=>`${(i/Math.max(1,rows.length-1))*100},${36-((x.value-min)/span)*32}`).join(' ');
    return{points:pts,min,max};
  },[rows]);
  if(!rows.length)return <div className="metric-empty">{t("Нет данных","No data")}</div>;
  return <svg className="spark" viewBox="0 0 100 40" preserveAspectRatio="none" role="img" aria-label={t("История метрики","Metric history")}><polyline points={points}/></svg>;
}

export default function MetricHistory({deviceId,keys=['cpu.load','memory.used_percent','disk.free_percent_min','network.ping_ms']}:{deviceId:string;keys?:string[]}){
  const[hours,setHours]=useState(24),[data,setData]=useState<Response|null>(null),[error,setError]=useState('');
  useEffect(()=>{let active=true;setError('');api<Response>(`/api/devices/${deviceId}/metrics/history?hours=${hours}&points=240&keys=${encodeURIComponent(keys.join(','))}`).then(x=>{if(active)setData(x)}).catch(e=>{if(active)setError(errorText(e))});return()=>{active=false}},[deviceId,hours,keys.join(',')]);
  return <div className="card"><div className="toolbar"><h3>{t("История метрик","Metric history")}</h3><select value={hours} onChange={e=>setHours(Number(e.target.value))}><option value={6}>{t("6 часов","6 hours")}</option><option value={24}>{t("24 часа","24 hours")}</option><option value={72}>{t("3 дня","3 days")}</option><option value={168}>{t("7 дней","7 days")}</option></select></div>{error&&<div className="notice">{error}</div>}<div className="history-grid">{keys.map(key=>{const rows=data?.series?.[key]||[],last=rows.at(-1),values=rows.map(x=>x.value),min=values.length?Math.min(...values):undefined,max=values.length?Math.max(...values):undefined;return <div className="history-card" key={key}><div className="history-head"><span>{labels[key]||key}</span><b>{last?`${last.value.toLocaleString(locale,{maximumFractionDigits:1})} ${last.unit||''}`:'—'}</b></div><Sparkline rows={rows}/><small>{rows.length?`min ${min?.toLocaleString(locale,{maximumFractionDigits:1})} · max ${max?.toLocaleString(locale,{maximumFractionDigits:1})} · ${rows.length} ${t("точек","points")}`:t('Нет данных за период','No data for this period')}</small></div>})}</div></div>;
}
