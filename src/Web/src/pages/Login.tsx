import {t, language, setLanguage} from '../i18n';
import {useState} from 'react';
import {post} from '../services/api';
export default function Login(){
  const [username,setUsername]=useState('admin'),[password,setPassword]=useState(''),[error,setError]=useState(''),[busy,setBusy]=useState(false);
  async function submit(event:React.FormEvent){
    event.preventDefault(); if(busy)return;setBusy(true);setError('');
    try{
      const data=await post<{token:string;user:{username:string;role:string}}>('/api/auth/login',{username,password});
      sessionStorage.setItem('cm_token',data.token);sessionStorage.setItem('cm_user',JSON.stringify(data.user));location.replace('/');
    }catch(err){
      setError(err instanceof Error && err.message==='Unauthorized'?t("Неверный логин или пароль.","Invalid username or password."):t("Не удалось подключиться. Проверьте доступность сервера и повторите попытку.","Unable to connect. Check whether the server is available and try again."));
    }finally{setBusy(false)}
  }
  return <div className="login"><form onSubmit={submit}>
    <div className="brand big"><b>IC</b><span>InfraControl<small>{t("Самостоятельное управление инфраструктурой","Self-hosted infrastructure management")}</small></span></div>
    <label htmlFor="login-language">{t("Язык интерфейса","Interface language")}<select id="login-language" value={language} onChange={e=>setLanguage(e.target.value==="ru"?"ru":"en")}><option value="ru">Русский</option><option value="en">English</option></select></label>
    <p className="muted">{t("Войдите в свою панель управления.","Sign in to your management console.")}</p>
    <label htmlFor="username">{t("Логин","Username")}<input id="username" required autoComplete="username" maxLength={128} value={username} onChange={e=>setUsername(e.target.value)}/></label>
    <label htmlFor="password">{t("Пароль","Password")}<input id="password" required type="password" autoComplete="current-password" maxLength={256} value={password} onChange={e=>setPassword(e.target.value)}/></label>
    {error&&<div className="error" role="alert">{error}</div>}
    <button disabled={busy}>{busy?t("Вход…","Signing in…"):t("Войти","Sign in")}</button>
    <small className="login-note">{t("Используйте только доверенное подключение; данные остаются на вашем сервере.","Use only a trusted connection; your data stays on your server.")}</small>
  </form></div>
}
