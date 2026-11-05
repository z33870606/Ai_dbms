import assert from 'node:assert/strict';
import {createRequire} from 'node:module';
import {workbook} from './creation-fixture.mjs';
const {chromium}=createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE||'playwright-core');
const browser=await chromium.launch({channel:process.env.E2E_BROWSER||'msedge',headless:true});
const context=await browser.newContext({viewport:{width:1440,height:1000}}),page=await context.newPage();
const base=process.argv[2]||'http://127.0.0.1:5175',shots=process.env.E2E_SHOTS,stamp=Date.now(),user=`creation-admin-${stamp}`;
const errors=[];page.on('pageerror',e=>errors.push(e.message));
const button=name=>page.getByRole('button',{name,exact:true});
async function api(path,method='GET',data){const r=await context.request.fetch(base+path,{method,data});assert.ok(r.ok(),(await r.text()).slice(0,500));return r.status()===204?null:r.json();}
async function open(){await page.locator('.sidebar').getByRole('button',{name:'建立與範本',exact:true}).click();await page.getByRole('dialog',{name:'建立與範本'}).waitFor();}
try {
 await context.setExtraHTTPHeaders({'X-Test-User':user});const workspace=(await api('/api/workspaces'))[0].id;
 await context.setExtraHTTPHeaders({'X-Test-User':user,'X-Workspace-Id':workspace});await page.route('**/api/auth/config',r=>r.fulfill({json:{enabled:false}}));
 await page.goto(base);await page.getByText('這個工作區還沒有資料表。',{exact:true}).waitFor();
 await button('建立與範本').last().click();await page.getByLabel('資料表名稱').fill('建立草稿');
 let prompted=false;page.once('dialog',async dialog=>{prompted=dialog.type()==='beforeunload';await dialog.dismiss();});await page.reload({timeout:3000}).catch(()=>{});assert.equal(prompted,true);
 await button('Excel／CSV 匯入').click();await button('繼續編輯').click();assert.equal(await page.getByLabel('資料表名稱').inputValue(),'建立草稿');
 await page.keyboard.press('Escape');await button('繼續編輯').click();assert.equal(await page.getByLabel('資料表名稱').inputValue(),'建立草稿');
 await button('Excel／CSV 匯入').click();await button('放棄並切換').click();await button('空白資料表').click();
 await page.getByLabel('資料表名稱').fill(`新表${stamp}`);await page.getByLabel('顯示名稱',{exact:true}).fill('標題');
 await page.route('**/api/tables',r=>r.request().method()==='POST'?r.fulfill({status:403,json:{detail:'Denied'}}):r.continue());
 await button('建立資料表').click();await page.getByText('你目前沒有建立資料表的權限。',{exact:true}).waitFor();assert.equal(await page.getByLabel('資料表名稱').inputValue(),`新表${stamp}`);await page.unroute('**/api/tables');
 await button('建立資料表').click();await page.locator('.grid-table').waitFor();assert.match(page.url(),/#table-/);await page.reload();await page.getByRole('heading',{name:`新表${stamp}`,exact:true}).waitFor();
 console.log('PASS shared entry, empty home, mode/close draft protection, injected permission retry, create and persisted hash');

 await open();await page.route('**/api/field-presets',r=>r.fulfill({status:503,json:{detail:'範本讀取失敗'}}));await button('範本與常用欄位').click();await page.getByRole('alert').getByText('範本讀取失敗',{exact:false}).waitFor();assert.equal(await page.getByText('還沒有常用欄位。',{exact:true}).count(),0);await page.unroute('**/api/field-presets');await button('重新載入常用欄位').click();await page.getByText('還沒有常用欄位。',{exact:true}).waitFor();await page.getByLabel('顯示名稱',{exact:true}).fill('常用電話');await button('加入常用欄位').click();await page.locator('.preset-list').getByText('常用電話',{exact:true}).waitFor();
 await button('空白資料表').click();await page.getByText('套用常用欄位',{exact:true}).click();await button('匯入').click();assert.equal(await page.getByLabel('顯示名稱',{exact:true}).inputValue(),'常用電話');
 await button('關閉建立與範本').click();await button('放棄草稿並關閉').click();
 await open();await button('Excel／CSV 匯入').click();await page.locator('input[type=file]').setInputFiles({name:'驗收.xlsx',mimeType:'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',buffer:workbook});
 await page.getByLabel('資料表名稱').waitFor();await page.getByLabel('資料表名稱').fill(`Excel${stamp}`);
 await page.route('**/api/imports/preview',r=>r.fulfill({status:503,json:{detail:'檔案讀取失敗'}}));await page.locator('input[type=file]').setInputFiles({name:'另選.xlsx',mimeType:'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',buffer:workbook});await page.getByText('另選.xlsx：檔案讀取失敗',{exact:false}).waitFor();assert.equal(await page.getByLabel('資料表名稱').inputValue(),`Excel${stamp}`);await page.unroute('**/api/imports/preview');
 await page.route('**/api/tables/import',r=>r.fulfill({status:503,json:{detail:'匯入暫時失敗'}}));await button('建立資料表').click();await page.getByText('匯入暫時失敗',{exact:true}).waitFor();assert.equal(await page.getByLabel('資料表名稱').inputValue(),`Excel${stamp}`);await page.unroute('**/api/tables/import');
 // 503 may hide a committed import, so the form locks and only the same-operation retry is offered.
 assert.equal(await button('建立資料表').isDisabled(),true);await button('重試確認匯入結果').click();await button('開啟資料表').click();await page.locator('.grid-table').getByText('匯入內容',{exact:true}).waitFor();await page.reload();await page.locator('.grid-table').getByText('匯入內容',{exact:true}).waitFor();
 console.log('PASS preset create/apply, real xlsx preview and import, failure preserves draft, refresh persistence');

 await open();await button('範本與常用欄位').click();await button('匯入訂單範例').click();await page.getByRole('heading',{name:'訂單主檔',exact:true}).waitFor();
 await open();await button('範本與常用欄位').click();await button('匯入訂單範例').click();await page.getByText('工作區已有訂單範例，未重複建立。',{exact:true}).waitFor();assert.equal((await api('/api/tables')).filter(t=>t.name==='訂單主檔').length,1);
 await button('關閉建立與範本').click();await page.getByRole('link',{name:'T TableMint'}).click();
 await page.getByRole('searchbox',{name:'尋找資料表'}).fill('不存在');await page.getByText('沒有符合名稱的資料表。',{exact:true}).waitFor();await page.getByRole('searchbox',{name:'尋找資料表'}).fill('');
 await page.setViewportSize({width:390,height:844});await page.waitForFunction(()=>getComputedStyle(document.querySelector('.sidebar')).transform==='matrix(1, 0, 0, 1, -236, 0)');
 assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));if(shots)await page.screenshot({path:`${shots}/batch7-home-mobile.png`});
 await button('建立與範本').last().click();await button('範本與常用欄位').click();if(shots)await page.screenshot({path:`${shots}/batch7-templates-mobile.png`});
 assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));assert.deepEqual(errors,[]);
 console.log('PASS real demo creation/409, home search, mobile home and templates, no runtime errors');
} finally {await browser.close();}
