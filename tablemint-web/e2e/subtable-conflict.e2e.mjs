import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const browser=await chromium.launch({channel:process.env.E2E_BROWSER || 'msedge',headless:true});const page=await browser.newPage({viewport:{width:1440,height:1000}});const base=process.argv[2]||'http://localhost:5080';
async function api(path,method='GET',data){const r=await page.request.fetch(base+path,{method,data});assert.ok(r.ok(),await r.text());return r.json();}
try{
 const parent=await api('/api/tables','POST',{name:`衝突母表${Date.now()}`,fields:[{fieldKey:'name',label:'名稱',type:'text'}]});
 const child=await api('/api/tables','POST',{name:`衝突明細${Date.now()}`,fields:[{fieldKey:'parent',label:'母表',type:'link',isDetail:true,linkedTableId:parent.id},{fieldKey:'name',label:'項目',type:'text'},{fieldKey:'n',label:'數量',type:'number',numberMode:'integer'}]});
 const p=await api(`/api/tables/${parent.id}/records`,'POST',{data:{name:'母資料'}});
 let c=await api(`/api/tables/${child.id}/records`,'POST',{data:{parent:p.id,name:'原項目',n:1}});
 await page.goto(base);await page.getByRole('link',{name:parent.name,exact:true}).click();await page.locator('.grid-open').first().click();
 const panel=page.locator('.subtable');await panel.locator('tbody tr').first().waitFor();
 c=await api(`/api/tables/${child.id}/records/${c.id}`,'PATCH',{data:{n:8},expectedVersion:c.version});
 await panel.locator('tbody td').first().dblclick();await panel.locator('.inline-input').fill('保留輸入');await panel.locator('.inline-input').press('Enter');
 await panel.locator('.subtable-conflict').getByText(/保留輸入/).waitFor();
 await panel.getByRole('button',{name:'載入最新版本並重新套用此格',exact:true}).click();
 await page.waitForFunction(()=>document.querySelectorAll('.subtable-conflict').length===0);
 c=await api(`/api/tables/${child.id}/records/${c.id}`);assert.equal(c.data.name,'保留輸入');assert.equal(c.data.n,8);
 console.log('PASS inline 409 keeps raw input and reapplies only one cell');
 await panel.getByRole('button',{name:'編輯',exact:true}).click();
 await panel.locator('.subtable-editor input[type="text"]').fill('明細表單輸入');
 c=await api(`/api/tables/${child.id}/records/${c.id}`,'PATCH',{data:{n:9},expectedVersion:c.version});
 await panel.getByRole('button',{name:'儲存這一列',exact:true}).click();
 await panel.getByRole('button',{name:'載入最新版本並重新套用我的修改'}).waitFor();
 assert.equal(await panel.locator('.subtable-editor input[type="text"]').inputValue(),'明細表單輸入');
 await panel.getByRole('button',{name:'載入最新版本並重新套用我的修改'}).click();
 await page.waitForFunction(()=>!document.querySelector('.subtable-editor'));
 c=await api(`/api/tables/${child.id}/records/${c.id}`);assert.equal(c.data.name,'明細表單輸入');assert.equal(c.data.n,9);
 console.log('PASS full detail form conflict preserves edits without overwriting other fields');
}finally{await browser.close();}
