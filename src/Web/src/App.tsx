import { t, language, setLanguage, statusText } from './i18n';
import {useEffect,useState} from 'react';
import {Navigate,NavLink,Outlet,Route,Routes,useLocation} from 'react-router-dom';
import Dashboard from './pages/Dashboard';
import Devices from './pages/Devices';
import DeviceDetails from './pages/DeviceDetails';
import Network from './pages/Network';
import Printers from './pages/Printers';
import Alerts from './pages/Alerts';
import Automations from './pages/Automations';
import Assets from './pages/Assets';
import Software from './pages/Software';
import Audit from './pages/Audit';
import Users from './pages/Users';
import Login from './pages/Login';
import Infrastructure from './pages/Infrastructure';
import Updates from './pages/Updates';
import Notifications from './pages/Notifications';

const baseMenu=[['/',t('Обзор','Overview')],['/devices',t('Устройства','Devices')],['/infrastructure',t('Площадки','Sites')],['/network',t('Сеть','Network')],['/printers',t('Принтеры','Printers')],['/alerts',t('Оповещения','Alerts')],['/automations',t('Автоматизация','Automation')],['/software',t('ПО','Software')],['/assets',t('ITAM','IT assets')],['/audit',t('Аудит','Audit')]];

function Shell(){
  const loc=useLocation();
  const [menuOpen,setMenuOpen]=useState(false);
  useEffect(()=>setMenuOpen(false),[loc.pathname]);
  const[server,setServer]=useState<{state:'checking'|'online'|'offline';version?:string}>({state:'checking'});
  useEffect(()=>{let alive=true;const check=async()=>{try{const r=await fetch('/health/ready',{cache:'no-store'});let version:string|undefined;try{version=(await r.clone().json())?.version}catch{}if(alive)setServer({state:r.ok?'online':'offline',version})}catch{if(alive)setServer({state:'offline'})}};check();const t=setInterval(check,30000);return()=>{alive=false;clearInterval(t)}},[]);
  if(!sessionStorage.getItem('cm_token'))return <Navigate to="/login" replace/>;
  let role='';try{role=JSON.parse(sessionStorage.getItem('cm_user')||'{}').role||''}catch{}
  const menu=role==='Administrator'?[...baseMenu,['/notifications',t('Уведомления','Notifications')],['/updates',t('Обновления','Updates')],['/users',t('Пользователи','Users')]]:baseMenu;
  return <div className="shell"><aside className={menuOpen?"menu-open":""}><div className="brand"><b>IC</b><span>InfraControl<small>{server.version?`CompanyMonitor ${server.version}`:'CompanyMonitor'}</small></span></div><nav aria-label={t("Основная навигация","Main navigation")}>{menu.map(([p,n])=><NavLink key={p} to={p} end={p==='/' } className={({isActive})=>isActive?'active':''}>{n}</NavLink>)}</nav><div className="language-control"><label htmlFor="language-select">{t("Язык","Language")}</label><select id="language-select" value={language} onChange={e=>setLanguage(e.target.value as "en"|"ru")}><option value="ru">Русский</option><option value="en">English</option></select></div><button className="ghost" onClick={()=>{sessionStorage.removeItem('cm_token');sessionStorage.removeItem('cm_user');location.href='/login'}}>{t("Выйти","Sign out")}</button></aside><main><header><button className="mobile-menu ghost" type="button" aria-expanded={menuOpen} aria-label={t("Меню","Menu")} onClick={()=>setMenuOpen(v=>!v)}>☰</button><div><strong>{menu.find(([p])=>p==='/'?loc.pathname==='/':loc.pathname.startsWith(p))?.[1]||'InfraControl'}</strong><small>{t("Управление инфраструктурой офиса","Office infrastructure management")}</small></div><span className={server.state==='online'?'live':'live offline'}>● {t("Сервер","Server")} {statusText(server.state)}{server.version?` · ${server.version}`:''}</span></header><section className="content" id="main-content"><Outlet/></section></main></div>;
}

function AdminRoute({children}:{children:React.ReactNode}){
  let role='';try{role=JSON.parse(sessionStorage.getItem('cm_user')||'{}').role||''}catch{}
  return role==='Administrator'?children:<div className="card" role="alert">{t("Недостаточно прав для этого раздела.","You do not have permission to access this section.")}</div>;
}
export default function App(){return <Routes><Route path="/login" element={<Login/>}/><Route element={<Shell/>}><Route index element={<Dashboard/>}/><Route path="devices" element={<Devices/>}/><Route path="devices/:id" element={<DeviceDetails/>}/><Route path="infrastructure" element={<Infrastructure/>}/><Route path="network" element={<Network/>}/><Route path="printers" element={<Printers/>}/><Route path="alerts" element={<Alerts/>}/><Route path="automations" element={<Automations/>}/><Route path="software" element={<Software/>}/><Route path="assets" element={<Assets/>}/><Route path="audit" element={<Audit/>}/><Route path="notifications" element={<AdminRoute><Notifications/></AdminRoute>}/><Route path="updates" element={<AdminRoute><Updates/></AdminRoute>}/><Route path="users" element={<AdminRoute><Users/></AdminRoute>}/><Route path="*" element={<Navigate to="/" replace/>}/></Route></Routes>}
