import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { mkdirSync } from 'node:fs';
const {chromium}=createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const base=process.argv[2]||'http://127.0.0.1:5173';
const browser=await chromium.launch({channel:process.env.E2E_BROWSER||'msedge',headless:true});
const page=await browser.newPage({viewport:{width:1440,height:1000}});
const shots=process.env.E2E_SHOTS;if(shots)mkdirSync(shots,{recursive:true});
const errors=[];page.on('pageerror',e=>errors.push(e.message));
async function api(path,method='GET',data){const r=await page.request.fetch(base+path,{method,data});assert.ok(r.ok(),await r.text());return r.json();}
const panel=()=>page.locator('.side-panel');
const open=async()=>{await page.locator('.grid-addcol button').click();await page.getByRole('menuitem',{name:/^其他欄位/}).click();};
const close=()=>page.getByRole('button',{name:'關閉新增欄位',exact:true}).click();
try{
 const stamp=Date.now();
 const table=await api('/api/tables','POST',{name:`建模驗收${stamp}`,fields:[{fieldKey:'name',label:'名稱',type:'text'}]});
 const target=await api('/api/tables','POST',{name:`來源驗收${stamp}`,fields:[{fieldKey:'name',label:'名稱',type:'text'},{fieldKey:'city',label:'城市',type:'text'}]});
 await page.goto(`${base}/#table-${table.id}`);await open();await panel().locator('.draft-rows').waitFor();assert.equal(await panel().locator('.draft-problem').count(),0);await page.getByLabel('第 1 個欄位名稱').fill('保留欄位');
 await panel().getByRole('button',{name:'子表格',exact:true}).click();await panel().getByRole('button',{name:'繼續編輯',exact:true}).click();
 assert.equal(await page.getByLabel('第 1 個欄位名稱').inputValue(),'保留欄位');
 await page.keyboard.press('Escape');await panel().getByRole('button',{name:'繼續編輯',exact:true}).click();
 let guarded=false;page.once('dialog',async d=>{guarded=d.type()==='beforeunload';await d.dismiss();});await page.reload({timeout:1500}).catch(()=>{});assert.ok(guarded);
 await close();await page.getByRole('button',{name:'放棄草稿並關閉'}).click();assert.ok(await page.locator('.grid-addcol button').evaluate(e=>e===document.activeElement));
 console.log('PASS mode/close/reload draft guards and focus return');

 await open();await page.getByLabel('第 1 個欄位名稱').fill('新欄一');await page.getByLabel('第 2 個欄位名稱').fill('新欄二');
 await api(`/api/tables/${table.id}/fields`,'POST',{fieldKey:'other',label:'他人欄位',type:'text',expectedVersion:table.version});
 await panel().getByRole('button',{name:'建立 2 個欄位',exact:true}).click();await page.getByRole('button',{name:'載入最新結構並保留草稿'}).click();
 assert.equal(await page.getByLabel('第 1 個欄位名稱').inputValue(),'新欄一');
 await panel().getByRole('button',{name:'建立 2 個欄位',exact:true}).click();await panel().waitFor({state:'detached'});
 let fresh=await api(`/api/tables/${table.id}`);assert.equal(fresh.fields.length,4);
 await page.reload();await page.locator('.grid-table thead').getByText('新欄二',{exact:true}).waitFor();
 console.log('PASS real schema 409, explicit reload retains draft, retry and refresh persistence');

 await page.getByRole('button',{name:'設計',exact:true}).click();await page.locator('.field-item').filter({hasText:'新欄一'}).getByRole('button',{name:'欄位設定',exact:true}).click();
 await page.getByLabel('欄位名稱',{exact:true}).fill('名稱草稿');
 await page.getByRole('button',{name:'用這欄代表一筆資料',exact:true}).click();
 await page.getByText('名稱或算式還沒儲存，會被放棄。',{exact:true}).waitFor();
 await page.getByRole('button',{name:'繼續編輯',exact:true}).click();
 await page.keyboard.press('Escape');await page.getByRole('button',{name:'繼續編輯',exact:true}).click();
 const field=fresh.fields.find(f=>f.label==='新欄一');
 fresh=await api(`/api/tables/${table.id}/fields/${field.id}`,'PATCH',{label:'他人命名',expectedVersion:fresh.version});
 await page.getByRole('button',{name:'改名稱',exact:true}).click();await page.getByRole('button',{name:'載入最新結構並保留草稿'}).click();
 assert.equal(await page.getByLabel('欄位名稱',{exact:true}).inputValue(),'名稱草稿');await page.getByRole('button',{name:'改名稱',exact:true}).click();await panel().waitFor({state:'detached'});
 assert.ok(await page.locator('.field-item').filter({hasText:'名稱草稿'}).count());
 console.log('PASS field-list shared settings, rename conflict retains edits');

 await page.getByRole('button',{name:'資料',exact:true}).click();await open();await panel().getByRole('button',{name:'連結其他資料表',exact:true}).click();
 await page.route(`**/api/tables/${target.id}`,r=>r.fulfill({status:503,json:{detail:'來源暫時無法讀取'}}));
 await panel().locator('select').first().selectOption(target.id);await page.getByRole('button',{name:'重試讀取資料表'}).waitFor();
 await page.unroute(`**/api/tables/${target.id}`);await page.getByRole('button',{name:'重試讀取資料表'}).click();
 await panel().getByRole('button',{name:'下一步'}).click();await panel().getByRole('button',{name:'下一步'}).click();
 await page.route(`**/api/tables/${target.id}/records?*`,r=>r.fulfill({status:403,json:{detail:'無法讀取預覽'}}));
 await panel().getByRole('button',{name:'下一步'}).click();await page.getByRole('button',{name:'重試預覽'}).waitFor();
 assert.equal(await panel().getByText(/目前沒有資料，建立後/).count(),0);
 assert.ok(await panel().getByRole('button',{name:'建立連結',exact:true}).isDisabled());
 await page.unroute(`**/api/tables/${target.id}/records?*`);await page.getByRole('button',{name:'重試預覽'}).click();await panel().getByText(/目前沒有資料，建立後/).waitFor();
 if(shots)await page.screenshot({path:`${shots}/batch4-relation.png`});
 await page.setViewportSize({width:390,height:844});assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
 if(shots)await page.screenshot({path:`${shots}/batch4-relation-390.png`});
 await close();await page.getByRole('button',{name:'放棄草稿並關閉'}).click();
 await open();await panel().getByRole('button',{name:'子表格',exact:true}).click();await panel().locator('input').first().fill('明細草稿');
 assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
 assert.ok(await panel().locator('.draft-actions').first().evaluate(e=>e.getBoundingClientRect().right<=innerWidth));
 if(shots)await page.screenshot({path:`${shots}/batch4-detail-390.png`});
 await close();await page.getByRole('button',{name:'放棄草稿並關閉'}).click();assert.deepEqual(errors,[]);
 console.log('PASS source-load and preview 403 recovery, honest empty state, mobile relation/detail, no runtime errors');
}catch(e){if(shots)await page.screenshot({path:`${shots}/batch4-failure.png`});throw e;}finally{await browser.close();}
