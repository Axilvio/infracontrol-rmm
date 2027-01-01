import { chromium } from 'playwright';
import assert from 'node:assert/strict';
import { mkdir } from 'node:fs/promises';

// This test is intentionally read-only except for authenticating against a
// disposable local database. No commands, scans, enrollment, or device writes.
const base = new URL(process.env.SMOKE_WEB_URL || 'http://127.0.0.1:4173');
assert(['127.0.0.1','[::1]'].includes(base.hostname) && ['http:','https:'].includes(base.protocol),
  'Use a disposable local browser target');
assert(process.env.SMOKE_DISPOSABLE_DB === 'yes', 'Only use disposable test data');
const password = process.env.SMOKE_ADMIN_PASSWORD;
assert(password, 'Provide local test credentials');
const printer = process.env.SMOKE_PRINTER_DEVICE || 'QA-PRINTER';
const managed = process.env.SMOKE_MANAGED_DEVICE || 'QA-NODE-2';
const output = process.env.SMOKE_SCREENSHOT_DIR;
if (output) await mkdir(output,{recursive:true});
const browser = await chromium.launch({
  headless: true,
  ...(process.env.CHROMIUM_EXECUTABLE ? {executablePath:process.env.CHROMIUM_EXECUTABLE} : {})
});

const locales = {
  ru: { browser:'ru-RU', opposite:'en', nav:'Основная навигация', menu:'Меню', login:'Войти',
    password:'Пароль', invalid:/Неверный логин или пароль/, overview:'Ваша инфраструктура',
    search:'Поиск…', logout:'Выйти', archive:'Архивировать устройство', warning:'Произвольная команда выполняется от имени службы Agent (SYSTEM)',
    prompt:/Архивировать устройство\?.*Незавершённые команды/, details:'История команд',
    screens: [
      ['Обзор','heading','Ваша инфраструктура'], ['Устройства','columnheader','Устройство'],
      ['Площадки','heading','Новая площадка'], ['Сеть','heading','Автоматическая карта сети'],
      ['Принтеры','heading',printer], ['Оповещения','heading','Новое правило'],
      ['Автоматизация','heading','Последние выполнения'], ['ПО','heading','Загрузить пакет'],
      ['ITAM','columnheader','Инв. №'], ['Аудит','columnheader','Время'],
      ['Уведомления','heading','Каналы уведомлений'], ['Обновления','heading','Каталог обновлений'],
      ['Пользователи','heading','Новый пользователь'],
    ]},
  en: { browser:'en-US', opposite:'ru', nav:'Main navigation', menu:'Menu', login:'Sign in',
    password:'Password', invalid:/Invalid username or password/, overview:'Your infrastructure',
    search:'Search…', logout:'Sign out', archive:'Archive device', warning:'Arbitrary commands run as the Agent service account (SYSTEM)',
    prompt:/Archive this device\?.*Pending commands/, details:'Command history',
    screens: [
      ['Overview','heading','Your infrastructure'], ['Devices','columnheader','Device'],
      ['Sites','heading','New site'], ['Network','heading','Automatic network map'],
      ['Printers','heading',printer], ['Alerts','heading','New rule'],
      ['Automation','heading','Recent runs'], ['Software','heading','Upload package'],
      ['IT assets','columnheader','Inventory #'], ['Audit','columnheader','Time'],
      ['Notifications','heading','Notification channels'], ['Updates','heading','Update catalog'],
      ['Users','heading','New user'],
    ]}
};
let checks=0;
const pass=(label,msg)=>{checks++;console.log('PASS '+label+' '+msg)};
const wait=async (page,role,name)=>page.getByRole(role,{name,exact:true}).first().waitFor();
const noOverflow=async page=>page.evaluate(()=>document.documentElement.scrollWidth <= window.innerWidth + 1);
const screenshot=async (page,name)=>{if(output)await page.screenshot({path:output+'/'+name+'.png',fullPage:true})};

try {
  for (const [lang,L] of Object.entries(locales)) {
    const context=await browser.newContext({locale:L.browser,viewport:{width:1440,height:900},serviceWorkers:'block'});
    const blocked=[];
    const errors=[];
    // Block all accidental outbound requests and all writes other than local login.
    await context.route('**/*',async (route)=>{
      const req=route.request(), url=new URL(req.url());
      const read=['GET','HEAD','OPTIONS'].includes(req.method());
      const login=req.method()==='POST'&&url.pathname==='/api/auth/login';
      if(url.origin!==base.origin||(!read&&!login)){
        blocked.push(req.method()+' '+url.pathname); await route.abort();return;
      }
      await route.continue();
    });
    try {
      const page=await context.newPage();
      page.on('pageerror',e=>errors.push(e.message));
      await page.goto(base.href);
      await page.getByLabel(L.password,{exact:true}).waitFor();
      assert.equal(await page.locator('html').getAttribute('lang'),lang);
      assert.equal(await page.locator('#login-language').inputValue(),lang);
      assert.equal(await page.evaluate(()=>localStorage.getItem('ic_language')),null);
      pass(lang,'fresh browser locale selects correct login and document language');

      await page.setViewportSize({width:390,height:844});
      assert(await noOverflow(page),'mobile login overflow: '+lang);
      pass(lang,'390px login has no horizontal overflow');
      await screenshot(page,'login-mobile-'+lang);
      await page.setViewportSize({width:1440,height:900});
      await page.getByLabel(L.password,{exact:true}).fill('incorrect');
      await page.getByRole('button',{name:L.login,exact:true}).click();
      await page.getByRole('alert').waitFor();
      assert.match(await page.getByRole('alert').innerText(),L.invalid);
      pass(lang,'actual invalid credentials show localized error');
      await page.getByLabel(L.password,{exact:true}).fill(password);
      await page.getByRole('button',{name:L.login,exact:true}).click();
      await wait(page,'heading',L.overview);
      assert(await page.evaluate(()=>!!sessionStorage.getItem('cm_token')&&!localStorage.getItem('cm_token')));
      pass(lang,'actual authenticated dashboard, token stays in tab');
      await screenshot(page,'dashboard-desktop-'+lang);
      const nav=page.getByRole('navigation',{name:L.nav,exact:true});
      assert.equal(await nav.getByRole('link').count(),L.screens.length);
      pass(lang,'all expected navigation sections');
      for (const [label,role,expected] of L.screens){
        await nav.getByRole('link',{name:label,exact:true}).click();
        await wait(page,role,expected);
        pass(lang,'actual page: '+label);
      }

      await nav.getByRole('link',{name:L.screens[1][0],exact:true}).click();
      await page.getByPlaceholder(L.search,{exact:true}).fill(printer);
      await page.getByRole('link',{name:printer,exact:true}).waitFor();
      assert.equal(await page.getByRole('link',{name:managed,exact:true}).count(),0);
      pass(lang,'actual synthetic device registry filters without translating names');
      await page.getByPlaceholder(L.search,{exact:true}).fill('');
      await page.getByRole('link',{name:managed,exact:true}).waitFor();
      await screenshot(page,'devices-desktop-'+lang);
      await page.getByRole('link',{name:managed,exact:true}).click();
      await wait(page,'heading',L.details);
      await page.getByText(L.warning,{exact:true}).waitFor();
      pass(lang,'managed-device details and administrator SYSTEM warning');

      const capturedDialog=page.waitForEvent('dialog').then(async dialog=>{
        const msg=dialog.message();
        await dialog.dismiss(); // no device mutation
        return msg;
      });
      await page.getByRole('button',{name:L.archive,exact:true}).click();
      assert.match(await capturedDialog,L.prompt);
      pass(lang,'destructive device archive confirmation localized and dismissed');
      // Keep canonical payload values in localized dropdowns.
      await nav.getByRole('link',{name:L.screens[6][0],exact:true}).click();
      const triggerSelect=page.locator('select').filter({has:page.locator('option[value="DeviceOffline"]')});
      const actionSelect=page.locator('select').filter({has:page.locator('option[value="WakeOnLan"]')});
      await triggerSelect.waitFor();
      assert.equal(await triggerSelect.inputValue(),'DeviceOffline');
      assert.equal(await actionSelect.inputValue(),'WakeOnLan');
      pass(lang,'localized dropdowns retain canonical trigger/command identifiers');

      await nav.getByRole('link',{name:L.screens[0][0],exact:true}).click();
      await wait(page,'heading',L.overview);
      await page.locator('#language-select').selectOption(L.opposite);
      const O=locales[L.opposite];
      await wait(page,'heading',O.overview);
      assert.equal(await page.locator('html').getAttribute('lang'),L.opposite);
      assert.equal(await page.evaluate(()=>localStorage.getItem('ic_language')),L.opposite);
      assert(await page.evaluate(()=>!!sessionStorage.getItem('cm_token')));
      await page.reload();
      await wait(page,'heading',O.overview);
      pass(lang,'switch persists through authenticated reload and preserves tab session');
      const otherTab=await context.newPage();
      otherTab.on('pageerror',e=>errors.push(e.message));
      await otherTab.goto(base.href);
      await otherTab.getByLabel(O.password,{exact:true}).waitFor();
      assert.equal(await otherTab.locator('html').getAttribute('lang'),L.opposite);
      assert.equal(await otherTab.evaluate(()=>sessionStorage.getItem('cm_token')),null);
      await otherTab.close();
      pass(lang,'language preference persists in separate unauthenticated tab');
      await page.locator('#language-select').selectOption(lang);
      await wait(page,'heading',L.overview);

      await page.setViewportSize({width:390,height:844});
      assert(await noOverflow(page),'mobile dashboard overflow: '+lang);
      await screenshot(page,'dashboard-mobile-'+lang);
      await page.getByRole('button',{name:L.menu,exact:true}).click();
      await nav.waitFor();
      assert(await noOverflow(page),'mobile menu overflow: '+lang);
      await screenshot(page,'navigation-mobile-'+lang);
      pass(lang,'390px dashboard and expanded nav have no horizontal overflow');
      await page.getByRole('button',{name:L.logout,exact:true}).click();
      await page.getByLabel(L.password,{exact:true}).waitFor();
      assert.equal(await page.evaluate(()=>sessionStorage.getItem('cm_token')),null);
      await page.goto(base.href);
      await page.getByLabel(L.password,{exact:true}).waitFor();
      pass(lang,'localized sign out prevents reopening dashboard');
      assert.deepEqual(blocked,[],'unexpected outbound request or write attempt');
      assert.deepEqual(errors,[],'unhandled browser errors');
      pass(lang,'no unexpected writes, outbound requests or unhandled browser errors');
    } finally {await context.close()}
  }
  console.log(`Bilingual browser smoke PASS: ${checks} checks (real UI + local API, synthetic records only).`);
} finally { await browser.close() }
