// 子表格（上層已存檔時是格線）：別人先改了同一列，我的輸入保留，明確「載入最新版本並重新套用」只送那一格。
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const browser=await chromium.launch({channel:process.env.E2E_BROWSER || 'msedge',headless:true});const page=await browser.newPage({viewport:{width:1440,height:1000}});const base=process.argv[2]||'http://localhost:5080';
async function api(path,method='GET',data){const r=await page.request.fetch(base+path,{method,data});assert.ok(r.ok(),await r.text());return r.json();}
// 提示消失時儲存可能還在送；等伺服器上的值到位再比對。
async function settled(path,check){for(let i=0;i<40;i++){const c=await api(path);if(check(c))return c;await page.waitForTimeout(250);}return api(path);}
try{
 const parent=await api('/api/tables','POST',{name:`衝突母表${Date.now()}`,fields:[{fieldKey:'name',label:'名稱',type:'text'}]});
 const child=await api('/api/tables','POST',{name:`衝突明細${Date.now()}`,fields:[{fieldKey:'parent',label:'母表',type:'link',isDetail:true,linkedTableId:parent.id},{fieldKey:'name',label:'項目',type:'text'},{fieldKey:'n',label:'數量',type:'number',numberMode:'integer'}]});
 const p=await api(`/api/tables/${parent.id}/records`,'POST',{data:{name:'母資料'}});
 let c=await api(`/api/tables/${child.id}/records`,'POST',{data:{parent:p.id,name:'原項目',n:1}});
 await page.goto(base);await page.getByRole('link',{name:parent.name,exact:true}).click();await page.locator('.grid-open').first().click();
 const panel=page.locator('.subtable');const grid=panel.locator('[role=grid]');await grid.locator('tbody tr',{hasText:'原項目'}).waitFor();
 c=await api(`/api/tables/${child.id}/records/${c.id}`,'PATCH',{data:{n:8},expectedVersion:c.version});
 await grid.locator('tbody tr',{hasText:'原項目'}).locator('td').first().dblclick();
 await panel.locator('.grid-editor input').fill('保留輸入');await panel.locator('.grid-editor input').press('Enter');
 await panel.locator('.grid-issue.conflict').waitFor();
 assert.equal(await page.locator('.side-panel').count(),1,'衝突不應關閉詳情');
 await panel.getByRole('button',{name:'載入最新版本並重新套用我的輸入'}).click();
 await page.waitForFunction(()=>document.querySelectorAll('.subtable .grid-issue').length===0);
 c=await settled(`/api/tables/${child.id}/records/${c.id}`,r=>r.data.name==='保留輸入');assert.equal(c.data.name,'保留輸入');assert.equal(c.data.n,8);
 console.log('PASS subtable grid 409 keeps raw input and reapplies only one cell');
 c=await api(`/api/tables/${child.id}/records/${c.id}`,'PATCH',{data:{n:9},expectedVersion:c.version});
 await grid.locator('tbody tr').first().locator('td').first().dblclick();
 await panel.locator('.grid-editor input').fill('放棄的輸入');await panel.locator('.grid-editor input').press('Enter');
 await panel.locator('.grid-issue.conflict').waitFor();
 await panel.getByRole('button',{name:'放棄我的輸入'}).click();
 await page.waitForFunction(()=>document.querySelectorAll('.subtable .grid-issue').length===0);
 c=await api(`/api/tables/${child.id}/records/${c.id}`);assert.equal(c.data.name,'保留輸入');assert.equal(c.data.n,9);
 await grid.locator('tbody tr',{hasText:'保留輸入'}).waitFor();
 console.log('PASS discarding a conflicted cell keeps the other person\'s change');
}finally{await browser.close();}
