import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { mkdirSync } from 'node:fs';
const {chromium}=createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE||'playwright-core');
const base=process.argv[2]||'http://127.0.0.1:5173';
const browser=await chromium.launch({channel:process.env.E2E_BROWSER||'msedge',headless:true});
const page=await browser.newPage({viewport:{width:1440,height:1000}});
const shots=process.env.E2E_SHOTS;if(shots)mkdirSync(shots,{recursive:true});
const errors=[];page.on('pageerror',e=>errors.push(e.message));
async function api(path,method='GET',data){const r=await page.request.fetch(base+path,{method,data});assert.ok(r.ok(),(await r.text()).slice(0,1000));return r.json();}
const mode=name=>page.getByRole('navigation',{name:'工作模式'}).getByRole('button',{name,exact:true});
const total=()=>page.locator('.report-total');
const metric=()=>total().locator('dd').nth(1);
const groupFrom=async label=>{const th=page.locator('.grid-table thead th').filter({has:page.locator('.grid-th-label',{hasText:new RegExp('^'+label+'$')})});await th.locator('.grid-th-menu').click();await page.getByRole('menuitem',{name:'分組統計…'}).click();await page.getByRole('dialog',{name:'分組統計'}).waitFor();};
const closeGroup=()=>page.getByRole('button',{name:'關閉分組統計'}).click();
async function sum(value){await page.waitForFunction(value=>document.querySelectorAll('.report-total dd')[1]?.textContent===String(value),value);}
try{
 const table=await api('/api/tables','POST',{name:`分析驗收${Date.now()}`,fields:[
   {fieldKey:'name',label:'名稱',type:'text'}, {fieldKey:'amount',label:'金額',type:'number'},
   {fieldKey:'category',label:'類別',type:'singleSelect',options:[{value:'pos',label:'收入',isActive:true},{value:'neg',label:'支出',isActive:true},{value:'zero',label:'零額',isActive:true}]},
 ]});
 const values=Array.from({length:205},(_,i)=>({data:{name:`項目${i}`,amount:i===0?-10:i===1?20:i===2?0:i===3?5:1,...(i===3?{}:{category:i===0?'neg':i===2?'zero':'pos'})}}));
 await api(`/api/tables/${table.id}/records/batch`,'POST',{operations:values.slice(0,200)});
 await api(`/api/tables/${table.id}/records/batch`,'POST',{operations:values.slice(200)});
 await page.goto(`${base}/#table-${table.id}`);await page.getByRole('button',{name:'下一頁',exact:true}).click();
 await page.waitForFunction(()=>document.querySelector('.grid-table tbody')?.textContent.includes('項目50'));
 await groupFrom('類別');assert.equal(await page.getByLabel('分組欄位').inputValue(),table.fields[2].id);await page.getByLabel('合計欄位').selectOption(table.fields[1].id);await sum(216);
 assert.equal(await total().locator('dd').first().innerText(),'205');
 const negative=page.locator('.report-panel tbody tr').filter({hasText:'支出'});
 assert.equal(await negative.locator('.report-bar').evaluate(e=>e.classList.contains('negative')),true);
 assert.ok(await negative.locator('.report-bar').evaluate(e=>parseFloat(e.style.left)<50));
 assert.equal(await page.locator('.report-panel tbody tr').filter({hasText:'零額'}).locator('.report-bar').evaluate(e=>e.style.width),'0%');
 await page.locator('.report-panel tbody').getByText('（空白）',{exact:true}).waitFor();
 if(shots)await page.screenshot({path:`${shots}/batch5-groups.png`});
 await closeGroup();assert.match(await page.locator('.grid-table tbody').innerText(),/項目50/);await groupFrom('金額');assert.equal(await page.getByLabel('合計欄位').inputValue(),table.fields[1].id);assert.equal(await page.getByLabel('分組欄位').inputValue(),table.fields[2].id);await sum(216);
 console.log('PASS all 205 rows, server sum 216, single-select labels, blank/zero/negative groups, page retention');

 await page.getByLabel('分組欄位').selectOption(table.fields[0].id);
 await page.getByRole('alert').getByText(/分組超過 200 組/).waitFor();assert.equal(await total().count(),0);
 await page.getByRole('button',{name:'調整篩選',exact:true}).click();await page.getByRole('dialog',{name:'篩選與排序'}).waitFor();assert.equal(await page.getByRole('dialog',{name:'分組統計'}).count(),0);await page.getByRole('button',{name:'關閉篩選與排序'}).click();
 await groupFrom('金額');await sum(216);
 console.log('PASS real 200-group limit, no truncated totals, open existing filter panel and recover');

 const url=`**/api/tables/${table.id}/reports`;
 await page.route(url,r=>r.fulfill({status:403,json:{detail:'Denied'}}));
 await page.getByLabel('分組欄位').selectOption('');await page.getByText('你沒有讀取這份資料的權限。',{exact:true}).waitFor();assert.equal(await total().count(),0);
 assert.equal(await page.getByLabel('分組欄位').inputValue(),'');
 await page.unroute(url);await page.getByRole('button',{name:'重試',exact:true}).click();await sum(216);
 await page.route(url,r=>r.abort());await page.getByLabel('分組欄位').selectOption(table.fields[2].id);await page.getByRole('button',{name:'重試',exact:true}).waitFor();
 await page.unroute(url);await page.getByRole('button',{name:'重試',exact:true}).click();await sum(216);
 console.log('PASS injected permission/network failures clear old results, retain selectors and retry');

 let release, reached;
 const gate=new Promise(resolve=>{release=resolve;}), started=new Promise(resolve=>{reached=resolve;});
 await page.route(url,async route=>{
   if(route.request().postDataJSON().sumFieldId===null){reached();await gate;await route.fulfill({json:{count:999,sum:null,groups:[]}});}
   else await route.continue();
 });
 await page.getByLabel('合計欄位').selectOption('');await started;
 assert.equal(await total().count(),0);await page.getByText('計算中…',{exact:true}).waitFor();
 await page.getByLabel('合計欄位').selectOption(table.fields[1].id);await sum(216);
 const staleResponse=page.waitForResponse(r=>r.url().endsWith('/reports')&&r.request().postDataJSON().sumFieldId===null);
 release();await staleResponse;await page.waitForTimeout(200);assert.equal(await metric().innerText(),'216');assert.equal(await total().locator('dd').first().innerText(),'205');
 await page.unroute(url);
 console.log('PASS out-of-order response cannot replace latest report');

 await closeGroup();await page.getByRole('searchbox').fill('不存在的項目');await page.getByText('共 0 筆',{exact:true}).waitFor();
 await groupFrom('金額');await page.getByText('沒有符合條件的資料。',{exact:true}).waitFor();assert.equal(await total().locator('dd').first().innerText(),'0');
 await page.getByRole('button',{name:'調整篩選',exact:true}).click();await page.getByRole('button',{name:'關閉篩選與排序'}).click();
 await page.getByRole('searchbox').fill('');await page.getByText('共 205 筆',{exact:true}).waitFor();await groupFrom('金額');await sum(216);
 await page.setViewportSize({width:390,height:844});await page.waitForFunction(()=>getComputedStyle(document.querySelector('.sidebar')).transform==='matrix(1, 0, 0, 1, -236, 0)');assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
 await page.getByRole('region',{name:'分組結果'}).focus();assert.ok(await page.getByRole('region',{name:'分組結果'}).evaluate(e=>e===document.activeElement));
 await page.keyboard.press('ArrowRight');
 if(shots)await page.screenshot({path:`${shots}/batch5-groups-390.png`});
 await page.reload();await groupFrom('名稱');await page.getByLabel('分組欄位').selectOption('');await total().waitFor();assert.equal(await total().locator('dd').first().innerText(),'205');
 assert.equal(await page.getByLabel('合計欄位').inputValue(),'');
 const empty=await api('/api/tables','POST',{name:`空分析${Date.now()}`,fields:[{fieldKey:'name',label:'名稱',type:'text'}]});
 await page.goto(`${base}/#table-${empty.id}`);await page.locator('.grid-table').waitFor();await groupFrom('名稱');await page.getByText('還沒有資料。',{exact:true}).waitFor();
 assert.deepEqual(errors,[]);
 console.log('PASS search no-match/clear, mobile horizontal result region, refresh data and explicit unsaved report choices, empty table');
}catch(e){if(shots)await page.screenshot({path:`${shots}/batch5-failure.png`});throw e;}finally{await browser.close();}
