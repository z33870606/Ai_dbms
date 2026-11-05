import assert from 'node:assert/strict';
import {createRequire} from 'node:module';
// 範本中心：需要測試身分 API（Development + BypassAuth），每次用新使用者的個人工作區。
const {chromium}=createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE||'playwright-core');
const browser=await chromium.launch({channel:process.env.E2E_BROWSER||'msedge',headless:true});
const context=await browser.newContext({viewport:{width:1440,height:1000}}),page=await context.newPage();
const base=process.argv[2]||'http://127.0.0.1:5091',shots=process.env.E2E_SHOTS,user=`template-admin-${Date.now()}`;
const errors=[];page.on('pageerror',e=>errors.push(e.message));
const button=name=>page.getByRole('button',{name,exact:true});
const dialog=()=>page.getByRole('dialog',{name:'建立與範本'});
async function api(path){const r=await context.request.fetch(base+path);assert.ok(r.ok(),(await r.text()).slice(0,500));return r.json();}
async function rows(name){const t=(await api('/api/tables')).find(x=>x.name===name);assert.ok(t,`missing ${name}`);return (await api(`/api/tables/${t.id}/records?pageSize=50`)).items;}
async function openTemplates(){await page.locator('.sidebar').getByRole('button',{name:'建立與範本',exact:true}).click();await dialog().waitFor();await button('應用範本').click();await page.locator('.template-card').first().waitFor();}
try {
 await context.setExtraHTTPHeaders({'X-Test-User':user});const workspace=(await api('/api/workspaces'))[0].id;
 await context.setExtraHTTPHeaders({'X-Test-User':user,'X-Workspace-Id':workspace});await page.route('**/api/auth/config',r=>r.fulfill({json:{enabled:false}}));
 await page.goto(base);await page.getByText('這個工作區還沒有資料表。',{exact:true}).waitFor();

 // 載入失敗顯示可重試的錯誤，而不是空白
 await page.route('**/api/templates',r=>r.fulfill({status:503,json:{detail:'暫時無法讀取'}}));
 await button('建立與範本').last().click();await button('應用範本').click();await page.getByRole('alert').getByText('範本載入失敗',{exact:false}).waitFor();
 await page.unroute('**/api/templates');await dialog().getByRole('button',{name:'重試',exact:true}).click();
 const cards=page.locator('.template-card');await cards.first().waitFor();assert.equal(await cards.count(),3);
 assert.equal(await cards.first().getAttribute('aria-pressed'),'true');
 await page.locator('.template-table h5',{hasText:'訂單主檔'}).getByText('主表',{exact:true}).waitFor();
 // 鍵盤選擇第二張卡片
 await cards.nth(1).focus();await page.keyboard.press('Enter');assert.equal(await cards.nth(1).getAttribute('aria-pressed'),'true');
 await page.locator('.template-table',{hasText:'維修工單主表'}).getByText('加總 維修項目．小計',{exact:false}).waitFor();
 await dialog().getByText('預設檢視：',{exact:false}).waitFor();assert.ok(await page.getByLabel(/加入範例資料/).isChecked());
 if(shots)await page.screenshot({path:`${shots}/templates-preview.png`});
 console.log('PASS load failure retry, three cards, keyboard select, preview with main table, rollup and views');

 // 403：清楚說明，不進入「結果不明」
 await page.route('**/api/templates/*/apply',r=>r.fulfill({status:403,json:{detail:'Denied'}}));
 await button('建立「維修工單」').click();await page.getByText('你目前沒有建立資料表的權限。',{exact:true}).waitFor();
 assert.equal(await button('重試建立').count(),0);await page.unroute('**/api/templates/*/apply');

 // 結果不明：鎖定選項，重試沿用同一 operationId，只建立一套
 const sent=[];let fail=true;
 await page.route('**/api/templates/*/apply',async r=>{sent.push(r.request().postDataJSON());if(fail){fail=false;const real=await r.fetch();assert.equal(real.status(),200);await r.fulfill({status:503,json:{detail:'gateway'}});}else await r.continue();});
 await button('建立「維修工單」').click();await page.getByText('無法確認範本是否已建立',{exact:false}).waitFor();
 assert.equal(await cards.nth(0).isDisabled(),true);assert.equal(await page.getByLabel(/加入範例資料/).isDisabled(),true);
 await button('重試建立').click();await page.getByRole('heading',{name:'維修工單',exact:true}).waitFor();
 assert.equal(sent.length,2);assert.equal(sent[0].operationId,sent[1].operationId);assert.equal(sent[1].includeSampleData,true);await page.unroute('**/api/templates/*/apply');
 assert.equal((await api('/api/tables')).filter(t=>t.name.startsWith('維修工單')).length,1);
 const ticket=(await rows('維修工單')).find(r=>r.data.ticket_no==='WO-2026-001');assert.equal(ticket.data.total_cost,2000);assert.equal(ticket.lookups.equipment_model,'商用冷藏櫃 RC-500');
 await page.locator('.grid-table').getByText('WO-2026-001',{exact:true}).waitFor();
 const tickets=(await api('/api/tables')).find(t=>t.name==='維修工單');assert.deepEqual((await api(`/api/tables/${tickets.id}/views`)).map(v=>v.name).sort(),['未完修工單','高優先待處理'].sort());
 await page.reload();await page.getByRole('heading',{name:'維修工單',exact:true}).waitFor();await page.locator('.grid-table').getByText('WO-2026-001',{exact:true}).waitFor();
 console.log('PASS 403 message, ambiguous 503 locks choices and retries same operation once, samples/rollup/lookup/views, refresh');

 // 再建同一範本：預覽提示加編號，不含範例資料
 await openTemplates();await cards.nth(1).click();await page.getByRole('note').getByText('「維修工單 2」',{exact:false}).waitFor();
 await page.getByLabel(/加入範例資料/).uncheck();await button('建立「維修工單」').click();await page.getByRole('heading',{name:'維修工單 2',exact:true}).waitFor();
 assert.equal((await rows('維修工單 2')).length,0);assert.equal((await rows('維修項目 2')).length,0);
 console.log('PASS duplicate apply previews and creates suffixed set without samples');

 // 活動報名：計數、剩餘名額、已收金額
 await openTemplates();await cards.nth(2).click();await button('建立「活動報名」').click();await page.getByRole('heading',{name:'報名紀錄',exact:true}).waitFor();
 const workshop=(await rows('活動')).find(r=>r.data.title==='資料整理工作坊');assert.equal(workshop.data.registered,3);assert.equal(workshop.data.remaining,17);assert.equal(workshop.data.paid_total,1000);
 await page.locator('.grid-table').getByText('REG-001',{exact:true}).waitFor();
 console.log('PASS events template counts, remaining seats and paid total');

 // 關聯圖可看到新建的整組表
 await page.goto(`${base}/#relations`);await page.locator('.rg').getByText('維修項目',{exact:true}).first().waitFor();await page.locator('.rg').getByText('報名紀錄',{exact:true}).first().waitFor();

 // 窄畫面
 await page.setViewportSize({width:390,height:844});await page.goto(base);await page.locator('.sidebar').waitFor({state:'attached'});
 await button('建立與範本').last().click();await button('應用範本').click();await cards.first().waitFor();
 assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));if(shots)await page.screenshot({path:`${shots}/templates-mobile.png`,fullPage:true});
 assert.deepEqual(errors,[]);
 console.log('PASS relation graph shows new tables, 390px without horizontal overflow, no runtime errors');
} finally {await browser.close();}
