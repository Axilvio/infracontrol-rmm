import { chromium } from 'playwright';
import assert from 'node:assert/strict';
import { mkdir } from 'node:fs/promises';
const base = new URL(process.env.SMOKE_WEB_URL || 'http://127.0.0.1:4173');
assert(['127.0.0.1','[::1]'].includes(base.hostname),'Use a disposable local browser target');
assert(process.env.SMOKE_DISPOSABLE_DB === 'yes', 'Only use disposable test data');
const password = process.env.SMOKE_ADMIN_PASSWORD;
assert(password,'Provide local test credentials');
const browser=await chromium.launch({
  headless:true,
  ...(process.env.CHROMIUM_EXECUTABLE ? {executablePath:process.env.CHROMIUM_EXECUTABLE} : {})
});
let checks=0; const pass=(s)=>{checks++;console.log('PASS '+s)};
const output=process.env.SMOKE_SCREENSHOT_DIR;
try {
  const page=await browser.newPage({locale:"ru-RU",viewport:{width:1440,height:900}});
  const errors=[];page.on('pageerror',e=>errors.push(e.message));
  await page.goto(base.href); await page.getByLabel('Пароль').waitFor();
  pass('unauthenticated browser is sent to login');
  await page.getByLabel('Пароль').fill('incorrect');
  await page.getByRole('button',{name:'Войти'}).click();await page.getByRole('alert').waitFor();
  assert.match(await page.getByRole('alert').innerText(),/Неверный/);pass('invalid password error visible');
  await page.getByLabel('Пароль').fill(password);await page.getByRole('button',{name:'Войти'}).click();
  await page.getByRole('heading',{name:'Ваша инфраструктура'}).waitFor();
  pass('actual admin session and dashboard loaded');
  const storage=await page.evaluate(()=>({hasTab:!!sessionStorage.getItem('cm_token'),hasPersistent:!!localStorage.getItem('cm_token')}));
  assert(storage.hasTab&&!storage.hasPersistent);pass('bearer is limited to tab storage');
  if(output){await mkdir(output,{recursive:true});await page.screenshot({path:output+'/dashboard-desktop.png',fullPage:true})}
  await page.getByRole('link',{name:'К устройствам'}).click();await page.getByPlaceholder('Поиск…').waitFor();
  await page.getByPlaceholder('Поиск…').fill('QA-PRINTER');await page.getByText('QA-PRINTER',{exact:true}).first().waitFor();
  assert.equal(await page.getByText('QA-NODE-2',{exact:true}).count(),0);pass('real synthetic registry filters by device');
  if(output){await page.getByPlaceholder('Поиск…').fill('');await page.getByText('QA-NODE-2',{exact:true}).first().waitFor();await page.screenshot({path:output+'/devices-desktop.png',fullPage:true})}
  await page.setViewportSize({width:390,height:844});await page.getByRole('button',{name:'Меню'}).click();
  await page.getByRole('navigation',{name:'Основная навигация'}).getByRole('link',{name:'Обзор'}).click();
  await page.getByRole('heading',{name:'Ваша инфраструктура'}).waitFor();
  assert(await page.evaluate(()=>document.documentElement.scrollWidth<=window.innerWidth+1));pass('390px mobile dashboard has no horizontal overflow');
  if(output)await page.screenshot({path:output+'/dashboard-mobile.png',fullPage:true});
  await page.getByRole('button',{name:'Меню'}).click();await page.getByRole('button',{name:'Выйти'}).click();
  await page.getByLabel('Пароль').waitFor();pass('logout returns to login');
  assert.equal(await page.evaluate(()=>sessionStorage.getItem('cm_token')),null);pass('logout clears tab credential');
  await page.goto(base.href);await page.getByLabel('Пароль').waitFor();pass('dashboard cannot reopen after logout');
  assert.deepEqual(errors,[]);pass('no unhandled browser page errors');
  console.log(`Browser smoke PASS: ${checks} checks (real UI + local API, synthetic records only).`);
}finally{await browser.close()}
