import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { mkdirSync } from 'node:fs';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const base = process.argv[2] || 'http://127.0.0.1:5173';
const browser = await chromium.launch({channel:process.env.E2E_BROWSER || 'msedge',headless:true});
const page = await browser.newPage({viewport:{width:1440,height:1000}});
const errors=[];page.on('pageerror',e=>errors.push(e.message));
const shots=process.env.E2E_SHOTS;if(shots)mkdirSync(shots,{recursive:true});
async function api(path,method='GET',data){const r=await page.request.fetch(base+path,{method,data});assert.ok(r.ok(),await r.text());return r.json();}
const mode = name => page.getByRole('navigation',{name:'工作模式'}).getByRole('button',{name,exact:true});
try {
 const table=await api('/api/tables','POST',{name:`模式驗收${Date.now()}`,fields:[{fieldKey:'name',label:'名稱',type:'text'},{fieldKey:'qty',label:'數量',type:'number'}]});
 const other=await api('/api/tables','POST',{name:`切換目標${Date.now()}`,fields:[{fieldKey:'name',label:'名稱',type:'text'}]});
 for(let i=0;i<55;i++)await api(`/api/tables/${table.id}/records`,'POST',{data:{name:`項目${i}`,qty:i}});
 await page.goto(`${base}/#table-${table.id}`);await page.locator('.grid-table').waitFor();
 assert.equal(await page.getByRole('navigation',{name:'工作模式'}).getByRole('button').count(),3);
 assert.equal(await page.locator('.grid-help p').isVisible(),false);
 assert.equal(await page.getByRole('button',{name:'刪除資料表',exact:true}).isVisible(),false);
 if(shots)await page.screenshot({path:`${shots}/batch3-after.png`});
 await page.getByRole('button',{name:'下一頁',exact:true}).click();
 await page.waitForFunction(()=>document.querySelector('.grid-table tbody')?.textContent.includes('項目50'));
 await mode('設計').click();await page.getByRole('button',{name:'表單設定',exact:true}).click();
 await page.getByRole('button',{name:'新增群組'}).click();await page.getByLabel('群組名稱',{exact:true}).fill('保留排版');
 await mode('流程').click();await page.getByRole('button',{name:'＋ 新增規則',exact:true}).click();await page.getByLabel('規則名稱',{exact:true}).fill('保留規則');
 const ruleCancel=()=>page.locator('.rule-editor').getByRole('button',{name:'取消',exact:true}).click();
 await ruleCancel();await page.getByText('放棄這條規則的修改？',{exact:true}).waitFor();await page.locator('.modal .btn-link').click();
 assert.equal(await page.getByLabel('規則名稱',{exact:true}).inputValue(),'保留規則');
 await ruleCancel();await page.locator('.modal .btn-danger').click();await page.locator('.rule-editor').waitFor({state:'detached'});
 await mode('資料').click();assert.match(await page.locator('.grid-table tbody').innerText(),/項目50/);
 await mode('設計').click();assert.equal(await page.getByLabel('群組名稱',{exact:true}).inputValue(),'保留排版');
 await mode('流程').click();assert.equal(await page.getByLabel('規則名稱',{exact:true}).count(),0);
 console.log('PASS three modes (no analysis tab), retained page/layout drafts, rule editor asks before discarding');
 await page.getByRole('link',{name:other.name,exact:true}).click();await page.getByText('離開目前資料表？',{exact:true}).waitFor();
 await page.locator('.modal .btn-link').click();assert.ok(page.url().endsWith(table.id));
 let guarded=false;page.once('dialog',async d=>{guarded=d.type()==='beforeunload';await d.dismiss();});
 await page.reload({timeout:1500}).catch(()=>{});assert.ok(guarded);
 await mode('資料').click();await mode('資料').press('ArrowRight');assert.equal(await mode('設計').getAttribute('aria-pressed'),'true');
 await mode('設計').press('End');assert.equal(await mode('流程').getAttribute('aria-pressed'),'true');
 await mode('流程').press('Home');assert.equal(await mode('資料').getAttribute('aria-pressed'),'true');
 console.log('PASS hidden drafts guard table navigation/reload, mode keyboard navigation');
 for(const name of ['資料','設計','流程']) {
   await page.setViewportSize({width:390,height:844});await mode(name).click();
   assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),`${name} overflows mobile`);
   if(shots)await page.screenshot({path:`${shots}/batch3-${name}-390.png`});
 }
 await page.setViewportSize({width:1440,height:1000});await mode('設計').click();await page.getByRole('button',{name:'儲存表單設定',exact:true}).click();await page.getByText('表單設定已儲存。',{exact:true}).waitFor();
  await page.reload();await mode('設計').click();await page.getByRole('button',{name:'表單設定',exact:true}).click();assert.equal(await page.getByLabel('群組名稱',{exact:true}).inputValue(),'保留排版');
 await page.getByLabel('資料表選單').click();await page.getByRole('button',{name:'刪除資料表',exact:true}).click();await page.locator('.modal .btn-link').click();
 assert.ok(await api(`/api/tables/${table.id}`));assert.deepEqual(errors,[]);
 console.log('PASS mobile modes, persisted layout after refresh, delete cancellation, no runtime errors');
} catch(e){if(shots)await page.screenshot({path:`${shots}/batch3-failure.png`});throw e;}
finally{await browser.close();}
