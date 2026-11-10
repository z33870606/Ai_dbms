// 第 8 階段歷程與復原第一批：格線修改 → 資料詳情「修改紀錄」（逐欄前後值、來源、簽核事件、儲存後即時更新）；
// 刪除移到回收區 → 回收區列出、連到已刪除資料時白話擋下 → 先還原上層再還原 → 母表計數更新；409、鍵盤、刷新保存、窄畫面。
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { mkdirSync } from 'node:fs';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const base = process.argv[2] || 'http://localhost:5080';
const browser = await chromium.launch({ channel: process.env.E2E_BROWSER || 'msedge', headless: true });
const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
const errors = []; page.on('pageerror', e => errors.push(e.message));
const shots = process.env.E2E_SHOTS; if (shots) mkdirSync(shots, { recursive: true });
async function api(path, method = 'GET', data, status) {
  const r = await page.request.fetch(base + path, { method, data });
  if (status) assert.equal(r.status(), status, await r.text()); else assert.ok(r.ok(), await r.text());
  return r.status() === 204 ? null : r.json();
}
const button = name => page.getByRole('button', { name, exact: true });
const detail = () => page.locator('.record-detail-entry:visible');
const row = text => page.locator('.grid-table tbody tr').filter({ hasText: text });
async function cellOf(text, header) {
  const headers = await page.locator('.grid-table thead th').allInnerTexts();
  const col = headers.findIndex(h => h.includes(header)) - 1;
  assert.ok(col >= 0, `找不到欄位 ${header}`);
  return row(text).first().locator('td').nth(col);
}
const toastText = () => page.locator('.toast, [role="status"].toast-message, .app-toast').last();
const noOverflow = () => page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth);
try {
  const stamp = Date.now();
  const customerName = `客戶${stamp}`;
  const customers = await api('/api/tables', 'POST', { name: customerName, fields: [{ fieldKey: 'name', label: '名稱', type: 'text', required: true }] });
  const orders0 = await api('/api/tables', 'POST', { name: `訂單${stamp}`, fields: [
    { fieldKey: 'title', label: '品名', type: 'text' },
    { fieldKey: 'customer', label: '客戶', type: 'link', linkedTableId: customers.id },
    { fieldKey: 'qty', label: '數量', type: 'number', numberMode: 'integer' },
    { fieldKey: 'status', label: '狀態', type: 'singleSelect', options: [{ value: 'open', label: '處理中', isActive: true }, { value: 'done', label: '完成', isActive: true }] },
  ] });
  await api(`/api/tables/${orders0.id}`, 'PATCH', { expectedVersion: orders0.version, approvalEnabled: true });
  const link = orders0.fields.find(f => f.fieldKey === 'customer').id;
  const custTable = await api(`/api/tables/${customers.id}`);
  await api(`/api/tables/${customers.id}/fields`, 'POST', { fieldKey: 'count', label: '訂單筆數', type: 'formula', expectedVersion: custTable.version, rollupLinkFieldId: link, rollupSourceFieldId: link });
  const company = await api(`/api/tables/${customers.id}/records`, 'POST', { data: { name: '甲公司' } });
  await api(`/api/tables/${orders0.id}/records`, 'POST', { data: { title: '壓縮機', customer: company.id, qty: 2, status: 'open' } });
  await api(`/api/tables/${orders0.id}/records`, 'POST', { data: { title: '濾網', customer: company.id, qty: 1, status: 'open' } });

  // 格線修改數量，接著從詳情打開「修改紀錄」（鍵盤展開）。
  await page.goto(`${base}/#table-${orders0.id}`);
  await row('壓縮機').waitFor();
  const qty = await cellOf('壓縮機', '數量');
  await qty.dblclick(); await qty.locator('input').fill('5'); await qty.locator('input').press('Enter');
  await page.waitForFunction(() => !document.querySelector('.grid-table td.is-saving'));
  await row('壓縮機').locator('.grid-open').click();
  const summary = detail().locator('.record-history summary');
  await summary.waitFor();
  await summary.focus(); await page.keyboard.press('Enter');
  const list = detail().locator('.history-list');
  await list.waitFor();
  const first = list.locator('.history-item').first();
  assert.match(await first.innerText(), /修改\s*本機使用者\s*· 手動修改/);
  assert.match(await first.innerText(), /數量：\s*2\s*→\s*5/);
  const created = list.locator('.history-item').last();
  assert.match(await created.innerText(), /新增[\s\S]*品名：壓縮機[\s\S]*客戶：甲公司[\s\S]*狀態：處理中/);
  console.log('PASS grid edit appears in record history with before → after, link and option names, keyboard expand');

  // 在詳情改狀態並儲存 → 已展開的紀錄自動更新；送審後簽核事件併入時間線。
  await detail().locator('label.form-field').filter({ hasText: '狀態' }).locator('select').selectOption({ label: '完成' });
  await detail().getByRole('button', { name: '儲存變更', exact: true }).click();
  await detail().getByText('資料已儲存', { exact: true }).waitFor();
  await page.waitForFunction(() => /狀態：\s*處理中\s*→\s*完成/.test(document.querySelector('.record-detail-entry .history-item')?.innerText || ''));
  await detail().getByRole('button', { name: '送審', exact: true }).click();
  await page.locator('.toast').getByText('已送審', { exact: true }).waitFor();
  await page.waitForFunction(() => /送審/.test(document.querySelector('.record-detail-entry .history-item')?.innerText || ''));
  if (shots) await page.screenshot({ path: `${shots}/history-detail.png`, fullPage: false });
  console.log('PASS saving refreshes the open history, approval submit merged into the timeline');
  await page.keyboard.press('Escape');
  await page.locator('.side-panel').waitFor({ state: 'detached' });

  // 刪除濾網 → 確認文字說明回收區；客戶計數 2 → 1。
  await row('濾網').locator('.grid-delete').click();
  await page.getByText('可從回收區還原。', { exact: true }).waitFor();
  await page.locator('.modal .btn-danger').click();
  await page.getByText('已移到回收區', { exact: true }).first().waitFor();
  await row('濾網').waitFor({ state: 'detached' });
  assert.equal((await api(`/api/tables/${customers.id}/records/${company.id}`)).data.count, 1);

  // 回收區入口 → 列出、Esc 關閉後焦點回到入口。
  // 回收區收在資料表「⋯」選單；關閉後焦點回到「⋯」。
  const openBin = async () => { await page.locator('summary[aria-label="資料表選單"]').click(); await page.locator('.table-actions-menu').getByRole('button', { name: '回收區', exact: true }).click(); };
  await openBin();
  const bin = page.locator('.side-panel');
  await bin.getByText('濾網', { exact: true }).waitFor();
  // 連結名稱在列表出現後才補上，先等它。
  await bin.locator('.recycle-item').first().getByText('甲公司').waitFor();
  assert.match(await bin.locator('.recycle-item').first().innerText(), /刪除於[\s\S]*客戶\s*甲公司[\s\S]*數量\s*1/);
  await page.keyboard.press('Escape');
  await bin.waitFor({ state: 'detached' });
  assert.ok(await page.locator('summary[aria-label="資料表選單"]').evaluate(e => e === document.activeElement));
  console.log('PASS delete moves to recycle bin with clear confirmation, bin lists values, Esc returns focus');

  // 刪掉客戶（先刪剩下的訂單「壓縮機」需先退回？壓縮機待審中不能刪 → 用另一筆客戶示範擋下）。
  const other = await api(`/api/tables/${customers.id}/records`, 'POST', { data: { name: '乙公司' } });
  const lone = await api(`/api/tables/${orders0.id}/records`, 'POST', { data: { title: '馬達', customer: other.id, qty: 3 } });
  await api(`/api/tables/${orders0.id}/records/${lone.id}?expectedVersion=${lone.version}`, 'DELETE', undefined, 204);
  const otherNow = await api(`/api/tables/${customers.id}/records/${other.id}`);
  await api(`/api/tables/${customers.id}/records/${otherNow.id}?expectedVersion=${otherNow.version}`, 'DELETE', undefined, 204);
  await page.reload(); await row('壓縮機').waitFor();
  await openBin();
  const motor = bin.locator('.recycle-item').filter({ hasText: '馬達' });
  await motor.waitFor();
  await motor.getByRole('button', { name: '還原「馬達」' }).focus(); await page.keyboard.press('Enter');
  await motor.getByRole('alert').getByText(`無法還原：連到的「客戶」已刪除，請先到「${customerName}」回收區還原`).waitFor();
  assert.equal(await bin.locator('.recycle-item').count(), 2);
  console.log('PASS restore blocked in plain language when the linked record is deleted; record stays in the bin');
  await page.keyboard.press('Escape');

  // 到客戶表回收區還原乙公司 → 回訂單還原馬達 → 格線出現、乙公司計數＝1。
  await page.goto(`${base}/#table-${customers.id}`); await row('甲公司').waitFor();
  await openBin();
  await bin.locator('.recycle-item').filter({ hasText: '乙公司' }).getByRole('button', { name: '還原「乙公司」' }).click();
  await page.getByText('已還原「乙公司」').first().waitFor();
  await row('乙公司').waitFor();
  await bin.getByText('回收區是空的。').waitFor();
  await page.keyboard.press('Escape');
  await page.goto(`${base}/#table-${orders0.id}`); await row('壓縮機').waitFor();
  await openBin();
  await bin.locator('.recycle-item').filter({ hasText: '馬達' }).getByRole('button', { name: '還原「馬達」' }).click();
  await page.getByText('已還原「馬達」').first().waitFor();
  await row('馬達').waitFor();
  assert.equal((await api(`/api/tables/${customers.id}/records/${other.id}`)).data.count, 1);
  console.log('PASS restore parent first, then child; grid refreshes and parent count recalculated');

  // 409：畫面開著時別人已還原濾網 → 按還原顯示白話訊息並重新整理清單。
  const filter = (await api(`/api/tables/${orders0.id}/records/deleted`)).items.find(i => i.data.title === '濾網');
  await api(`/api/tables/${orders0.id}/records/${filter.id}/restore`, 'POST', { expectedVersion: filter.version });
  await bin.locator('.recycle-item').filter({ hasText: '濾網' }).getByRole('button', { name: '還原「濾網」' }).click();
  await page.getByText('這筆已經被還原了。').first().waitFor();
  await bin.getByText('回收區是空的。').waitFor();
  console.log('PASS 409 when someone else restored first: plain message and list refresh');
  await page.keyboard.press('Escape');

  // 刷新保存：還原的資料仍在，紀錄最上面是「還原 · 從回收區還原」。
  await page.reload(); await row('濾網').waitFor();
  await row('馬達').locator('.grid-open').click();
  await detail().locator('.record-history summary').click();
  const top = detail().locator('.history-item').first();
  await top.waitFor();
  assert.match(await top.innerText(), /還原\s*本機使用者\s*· 從回收區還原/);
  assert.match(await detail().locator('.history-list').innerText(), /刪除[\s\S]*資料移到回收區/);
  console.log('PASS refresh keeps restored data; history shows restored and deleted entries');
  await page.keyboard.press('Escape');

  // 窄畫面：回收區與紀錄都不水平溢出。
  await page.setViewportSize({ width: 390, height: 844 });
  await api(`/api/tables/${orders0.id}/records/${(await api(`/api/tables/${orders0.id}/records/${lone.id}`)).id}?expectedVersion=${(await api(`/api/tables/${orders0.id}/records/${lone.id}`)).version}`, 'DELETE', undefined, 204);
  await page.reload(); await page.locator('.grid-table').waitFor();
  await openBin();
  await bin.locator('.recycle-item').first().waitFor();
  assert.ok(await noOverflow(), '回收區在 390px 水平溢出');
  if (shots) await page.screenshot({ path: `${shots}/history-recycle-390.png` });
  await page.keyboard.press('Escape');
  await row('壓縮機').locator('.grid-open').click();
  await detail().locator('.record-history summary').click();
  await detail().locator('.history-item').first().waitFor();
  assert.ok(await noOverflow(), '修改紀錄在 390px 水平溢出');
  console.log('PASS 390px recycle bin and history without horizontal overflow');

  assert.deepEqual(errors, []);
  console.log('ALL PASS history.e2e');
} catch (error) {
  if (shots) await page.screenshot({ path: `${shots}/history-failure.png`, fullPage: true }).catch(() => {});
  console.error(error); process.exitCode = 1;
} finally { await browser.close(); }
