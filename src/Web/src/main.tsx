import {language,t} from './i18n';
import React from 'react';import{createRoot}from'react-dom/client';import{BrowserRouter}from'react-router-dom';import App from'./App';import'./styles.css';
// Do not retain persistent credentials from older browser versions.
localStorage.removeItem('cm_token');localStorage.removeItem('cm_user');
document.documentElement.lang=language;
document.title=t('InfraControl — Управление инфраструктурой','InfraControl — Infrastructure management');
createRoot(document.getElementById('root')!).render(<React.StrictMode><BrowserRouter><App/></BrowserRouter></React.StrictMode>);
