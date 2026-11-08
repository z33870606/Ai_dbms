import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { mkdirSync } from 'node:fs';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const base = process.argv[2] || 'http://127.0.0.1:5173';
const browser = await chromium.launch({ channel: process.env.E2E_BROWSER || 'msedge', headless: true });
const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
const shots = process.env.E2E_SHOTS || 'e2e-shots'; mkdirSync(shots, { recursive: true });
const errors = []; page.on('pageerror', error => errors.push(error.message));
async function api(path, method = 'GET', data, status = 200) {
  const response = await page.request.fetch(base + path, { method, data });
  assert.equal(response.status(), status, await response.text()); return response.json();
}
const detail = () => page.locator('.record-detail-entry:visible');
const input = name => detail().locator('label.form-field').filter({ hasText: name }).locator('input').first();
const close = () => page.getByRole('button', { name: '關閉資料詳情' }).click();
const save = () => detail().getByRole('button', { name: '儲存變更', exact: true }).click();
try {
  const stamp = Date.now();
  const table = await api('/api/tables', 'POST', { name: `詳情驗收${stamp}`, fields: [{fieldKey:'name',label:'名稱',type:'text'},{fieldKey:'qty',label:'數量',type:'number'}] }, 201);
  const row = await api(`/api/tables/${table.id}/records`, 'POST', { data: { name:'原始資料',qty:1 } }, 201);
  await page.goto(`${base}/#table-${table.id}`);
  await page.locator('.grid-open').first().click(); await input('名稱').waitFor();
  await page.keyboard.press('Tab');
  assert.ok(await page.locator('.side-panel').evaluate(e => e.contains(document.activeElement)));
  await input('名稱').fill('保留草稿'); await close();
  await page.getByRole('button', { name:'繼續編輯',exact:true }).click(); assert.equal(await input('名稱').inputValue(),'保留草稿');
  await page.keyboard.press('Escape'); await page.getByRole('button',{name:'不儲存，關閉'}).click();
  assert.ok(await page.locator('.grid-open').first().evaluate(e=>e===document.activeElement));
  console.log('PASS keyboard, dirty close/Escape/cancel, return focus');

  await page.locator('.grid-open').first().click(); await input('名稱').fill('我的修改');
  await api(`/api/tables/${table.id}/records/${row.id}`, 'PATCH', {data:{qty:9},expectedVersion:row.version});
  await save(); await detail().getByRole('button',{name:'載入最新版本並重新套用修改'}).waitFor();
  assert.equal(await input('名稱').inputValue(),'我的修改');
  await detail().getByRole('button',{name:'載入最新版本並重新套用修改'}).click();
  await detail().getByText('資料已儲存',{exact:true}).waitFor();
  let fresh = await api(`/api/tables/${table.id}/records/${row.id}`); assert.equal(fresh.data.name,'我的修改');assert.equal(fresh.data.qty,9);
  await input('名稱').fill(''); await save(); await page.waitForFunction(async url=>(await fetch(url).then(r=>r.json())).data.name==null,`/api/tables/${table.id}/records/${row.id}`);
  await close(); await page.locator('.side-panel').waitFor({state:'detached'});
  await page.reload();await page.locator('.grid-open').first().click();assert.equal(await input('名稱').inputValue(),'');
  console.log('PASS real 409, explicit reapply only changed fields, clearing and reload persistence');
  await page.screenshot({path:`${shots}/batch2-after.png`});
  await page.getByRole('button',{name:'展開全幅'}).click(); assert.equal(Math.round((await page.locator('.side-panel').boundingBox()).width),1440);
  await page.getByRole('button',{name:'還原寬度'}).click();
  await page.setViewportSize({width:390,height:844});
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
  await page.screenshot({path:`${shots}/batch2-390.png`});await page.setViewportSize({width:1440,height:1000});await close();
  console.log('PASS expanded and mobile panel');

  const child = await api('/api/tables','POST',{name:`明細驗收${stamp}`,fields:[{fieldKey:'parent',label:'主筆',type:'link',isDetail:true,linkedTableId:table.id},{fieldKey:'item',label:'品項',type:'text'}]},201);
  await page.reload();await page.getByRole('button',{name:'＋ 用表單新增',exact:true}).click();await input('名稱').fill('新主筆');
  await detail().getByRole('button',{name:'＋ 新增',exact:true}).click();
  await detail().locator('.subtable-editor input').fill('失敗後保留');
  await close();await page.getByRole('button',{name:'繼續編輯',exact:true}).click();
  await page.route(`**/api/tables/${child.id}/records`,route=>route.request().method()==='POST'?route.fulfill({status:503,json:{detail:'驗收模擬暫時失敗'}}):route.continue());
  await detail().getByRole('button',{name:'儲存資料',exact:true}).click();await detail().getByLabel('未儲存的子表格資料').waitFor();
  let parents=await api(`/api/tables/${table.id}/records?page=1&pageSize=50`);assert.equal(parents.totalCount,2);
  await page.unroute(`**/api/tables/${child.id}/records`);
  await detail().getByRole('button',{name:'重試未儲存的子表格資料'}).click();await detail().getByText('保留的子表格資料已儲存',{exact:true}).waitFor();
  assert.equal((await api(`/api/tables/${child.id}/records?page=1&pageSize=50`)).totalCount,1);
  assert.equal((await api(`/api/tables/${table.id}/records?page=1&pageSize=50`)).totalCount,2);
  await close();await page.locator('.side-panel').waitFor({state:'detached'});
  console.log('PASS new parent + child draft guard, partial failure retained, retry without duplicate parent');

  await page.goto(`${base}/#table-${child.id}`); await page.locator('.grid-open').first().click();await input('品項').fill('母層草稿');
  await detail().locator('.link-badge').click();await input('名稱').waitFor();
  assert.equal(await page.locator('.side-panel').count(),1);
  await input('名稱').fill('來源草稿');await page.getByRole('button',{name:'← 返回'}).click();
  await page.getByRole('button',{name:'不儲存，返回'}).click();assert.equal(await input('品項').inputValue(),'母層草稿');
  await detail().locator('.link-badge').click();await input('名稱').fill('來源已改');await save();await detail().getByText('資料已儲存',{exact:true}).waitFor();
  await page.getByRole('button',{name:'← 返回'}).click();assert.equal(await input('品項').inputValue(),'母層草稿');
  await save();await detail().getByText('資料已儲存',{exact:true}).waitFor();await close();
  console.log('PASS nested source navigation, source save, retained parent draft and return');

  await page.route(`**/api/tables/${child.id}/records/*`,route=>route.fulfill({status:403,json:{detail:'沒有讀取權限'}}));
  await page.locator('.grid-open').first().click();await detail().getByRole('alert').waitFor();
  assert.equal(await detail().locator('.record-fields').count(),0);
  await page.unroute(`**/api/tables/${child.id}/records/*`);await detail().getByRole('button',{name:'重新讀取'}).click();await input('品項').waitFor();
  await close();
  console.log('PASS load failure/403, retry, no browser runtime errors');

  await page.goto(`${base}/#table-${table.id}`);
  await page.locator('.grid-table tbody tr').filter({hasText:'來源已改'}).locator('.grid-open').click();
  await detail().locator('.subtable').getByRole('button',{name:'刪除',exact:true}).click();
  await page.locator('.modal .btn-link').waitFor();
  assert.ok(await page.locator('.modal .btn-link').evaluate(e=>e===document.activeElement));
  await page.keyboard.press('Shift+Tab');assert.ok(await page.locator('.modal .btn-danger').evaluate(e=>e===document.activeElement));
  await page.keyboard.press('Escape');await page.locator('.modal').waitFor({state:'detached'});
  assert.equal((await api(`/api/tables/${child.id}/records?page=1&pageSize=50`)).totalCount,1);
  await input('名稱').fill('離開保護');
  await page.evaluate(id=>{location.hash=`table-${id}`;},child.id);
  await page.getByText('還沒儲存，確定離開？',{exact:true}).waitFor();await page.locator('.modal .btn-link').click();
  assert.equal(await input('名稱').inputValue(),'離開保護');assert.ok(page.url().endsWith(table.id));
  let unload=false;page.once('dialog',async dialog=>{unload=dialog.type()==='beforeunload';await dialog.dismiss();});
  await page.reload({timeout:1500}).catch(()=>{});assert.ok(unload);assert.equal(await input('名稱').inputValue(),'離開保護');
  await close();await page.getByRole('button',{name:'不儲存，關閉'}).click();
  console.log('PASS nested delete confirmation keyboard, hash navigation cancellation, browser reload draft guard');

  for(let index=0;index<55;index++) await api(`/api/tables/${table.id}/records`,'POST',{data:{name:`位置${index}`,qty:index}},201);
  await page.reload();await page.getByRole('button',{name:'下一頁',exact:true}).click();
  await page.locator('.grid-open').last().click();await input('名稱').waitFor();
  const position=await page.locator('.grid-scroll').evaluate(e=>({top:e.scrollTop,left:e.scrollLeft}));
  const opener=await page.locator('.grid-table tbody tr:not(.grid-draft)').last().innerText();
  await close();assert.deepEqual(await page.locator('.grid-scroll').evaluate(e=>({top:e.scrollTop,left:e.scrollLeft})),position);
  assert.equal(await page.locator('.grid-table tbody tr:not(.grid-draft)').last().innerText(),opener);
  assert.ok(await page.locator('.grid-open').last().evaluate(e=>e===document.activeElement));
  console.log('PASS page 2 grid context and scroll/focus return');
  assert.deepEqual(errors,[]);
} catch(error) { await page.screenshot({path:`${shots}/batch2-failure.png`});throw error; }
finally { await browser.close(); }
