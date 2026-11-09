import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const browser=await chromium.launch({channel:process.env.E2E_BROWSER || 'msedge',headless:true});
const page=await browser.newPage({viewport:{width:1440,height:1000}});const base=process.argv[2]||'http://localhost:5080';
async function api(path,method='GET',data){const response=await page.request.fetch(base+path,{method,data});assert.ok(response.ok(),await response.text());return response.json();}
try{
 const table=await api('/api/tables','POST',{name:`E2驗收${Date.now()}`,fields:[{fieldKey:'name',label:'名稱',type:'text'},{fieldKey:'n',label:'數量',type:'number',numberMode:'integer'}]});
 await page.goto(base);await page.getByRole('link',{name:table.name,exact:true}).click();await page.getByRole('button',{name:'流程',exact:true}).click();
 assert.equal(await page.getByLabel('規則名稱',{exact:true}).count(),0,'editor stays closed until 新增規則');await page.getByRole('button',{name:'＋ 新增規則',exact:true}).click();
 await page.getByLabel('規則名稱',{exact:true}).fill('新增時標記');await page.getByLabel('要設定的欄位',{exact:true}).selectOption(table.fields[0].id);await page.getByLabel('設定的值',{exact:true}).fill('已自動標記');
 await page.getByRole('button',{name:'儲存規則',exact:true}).click();await page.getByText('規則已儲存',{exact:true}).waitFor();assert.equal(await page.getByLabel('規則名稱',{exact:true}).count(),0,'editor closes after saving');
 await page.getByRole('button',{name:'資料',exact:true}).click();await page.getByRole('button',{name:'＋ 用表單新增',exact:true}).click();
 await page.locator('.side-panel .record-fields input[type="text"]').fill('原值');await page.locator('.side-panel .record-fields input[type="number"]').fill('2');await page.getByRole('button',{name:'儲存資料',exact:true}).click();
 await page.locator('.side-panel').getByText('資料已儲存。規則填入：名稱＝已自動標記',{exact:true}).waitFor();
 await page.locator('.grid-table').getByText('已自動標記',{exact:true}).waitFor();
 await page.getByRole('button',{name:'關閉資料詳情'}).click();
 await page.getByRole('button',{name:'流程',exact:true}).click();await page.getByRole('button',{name:'查看紀錄',exact:true}).click();await page.locator('.automation-logs').getByText(/成功/).waitFor();
 await page.getByRole('button',{name:'停用',exact:true}).click();await page.getByRole('button',{name:'啟用',exact:true}).waitFor();
 const record=await api(`/api/tables/${table.id}/records`,'POST',{data:{name:'保持原值',n:3}});assert.equal(record.data.name,'保持原值');
 await page.reload();await page.getByRole('button',{name:'流程',exact:true}).click();await page.getByRole('button',{name:'啟用',exact:true}).waitFor();
 await page.getByRole('button',{name:'查看紀錄',exact:true}).click();assert.equal(await page.locator('.automation-logs li').count(),1);
 console.log('PASS create rule in UI, trigger via record form, inspect success log, disable and persist after refresh');
}finally{await browser.close();}
