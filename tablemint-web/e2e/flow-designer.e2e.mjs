// 流程設計器第一批：在「流程」模式建立「核准時」規則（同筆設今天＋在另一張表新增一筆並連回本筆），
// 實際在資料詳情送審、核准後驗證結果；失敗規則略過且簽核照常、卡片顯示白話錯誤；開啟目標表；409 保留草稿；窄畫面。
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
const card = name => page.locator('.flow-rule').filter({ has: page.locator('.flow-rule-name', { hasText: new RegExp(`^${name}$`) }) });
const today = new Date(Date.now() + 8 * 3600 * 1000).toISOString().slice(0, 10);
try {
  const stamp = Date.now();
  const orders = await api('/api/tables', 'POST', { name: `維修工單${stamp}`, fields: [
    { fieldKey: 'kind', label: '類型', type: 'singleSelect', options: [{ value: 'repair', label: '維修', isActive: true }, { value: 'check', label: '檢查', isActive: true }] },
    { fieldKey: 'item', label: '品項', type: 'text' },
    { fieldKey: 'closed', label: '結案日期', type: 'date' },
  ] });
  const shipName = `出貨紀錄${stamp}`;
  const ships = await api('/api/tables', 'POST', { name: shipName, fields: [
    { fieldKey: 'order', label: '工單', type: 'link', linkedTableId: orders.id },
    { fieldKey: 'item', label: '品項', type: 'text', required: true },
    { fieldKey: 'date', label: '出貨日', type: 'date', required: true },
    { fieldKey: 'status', label: '狀態', type: 'text' },
  ] });

  // 入口：工單的「流程」模式，鍵盤開新增規則。
  await page.goto(`${base}/#table-${orders.id}`); await button('流程').click();
  await page.getByText('尚未建立規則。', { exact: true }).waitFor();
  assert.match(await page.locator('.flow-approval-lane').innerText(), /草稿或已退回 → 待審[\s\S]*送審時執行：\s*沒有規則[\s\S]*待審 → 已核准[\s\S]*核准時執行：\s*沒有規則[\s\S]*待審 → 已退回/);
  await button('＋ 新增規則').focus(); await page.keyboard.press('Enter');
  assert.equal(await page.evaluate(() => document.activeElement?.getAttribute('aria-label')), '規則名稱');
  await page.keyboard.type('核准後出貨');
  await page.getByLabel('觸發方式').selectOption('approve');
  await page.getByText('在簽核的同一步執行；條件看的是當下已儲存的資料。').waitFor();
  assert.deepEqual(await page.getByLabel('觸發方式').locator('option').allInnerTexts(), ['資料新增', '一般欄位修改', '送審時', '核准時', '退回時']);
  await button('新增規則條件').click();
  await page.getByLabel('規則條件值').selectOption({ label: '維修' });
  await page.getByLabel('動作欄位').selectOption({ label: '結案日期' });
  await page.getByLabel('今天', { exact: true }).check();
  assert.equal(await page.getByLabel('動作值').count(), 0);
  console.log('PASS keyboard entry, approval triggers listed, condition and "today" action');

  // 沒選表就儲存 → 就近提示，不送出。
  await button('新增「在另一張表新增一筆」動作').click();
  await button('儲存規則').click();
  await page.getByRole('alert').getByText('請為每個「新增資料」動作選擇資料表。').waitFor();
  // 選目標表 → 依名稱自動建議：工單＝連到本筆、品項＝本筆「品項」、出貨日（必填日期）＝今天。
  await page.getByLabel('新增到哪張表 1').selectOption({ label: shipName });
  assert.equal(await page.getByText('請為每個「新增資料」動作選擇資料表。').count(), 0);
  const rows = page.locator('.flow-mapping');
  await rows.nth(2).waitFor();
  assert.equal(await rows.count(), 3);
  assert.equal(await rows.nth(0).getByLabel('值的來源').inputValue(), 'record');
  assert.equal(await rows.nth(1).getByLabel('值的來源').inputValue(), 'field');
  assert.equal(await rows.nth(1).getByLabel('來源欄位').locator('option:checked').innerText(), '本筆「品項」');
  assert.equal(await rows.nth(2).getByLabel('值的來源').inputValue(), 'today');
  assert.deepEqual(await rows.nth(0).getByLabel('值的來源').locator('option').allInnerTexts(), ['固定值', '連到本筆']);
  await page.locator('.flow-issue', { hasText: '新增的資料連到本筆' }).waitFor();
  await button('新增欄位值').click();
  assert.equal(await rows.nth(3).getByLabel('目標欄位').locator('option:checked').innerText(), '狀態');
  await rows.nth(3).getByLabel('新增的值').fill('待出貨');
  assert.ok(await button('新增欄位值').isDisabled(), 'all target fields used');
  if (shots) await page.screenshot({ path: `${shots}/flow-designer-editor.png`, fullPage: true });
  await button('儲存規則').click();
  await page.getByRole('status').getByText('規則已儲存').waitFor();
  const rule = card('核准後出貨');
  assert.match(await rule.innerText(), /當\s*核准時[\s\S]*如果\s*「類型」等於「維修」[\s\S]*就\s*把「結案日期」設為今天[\s\S]*在「出貨紀錄\d+」新增一筆：工單＝連到本筆、品項＝本筆「品項」、出貨日＝今天、狀態＝「待出貨」/);
  assert.match(await rule.locator('.flow-notes').innerText(), /新增的資料不會再觸發[\s\S]*跟著鎖定/);
  assert.match(await page.locator('.flow-approval-lane li[data-trigger="approve"]').innerText(), /核准時執行：\s*1\. 核准後出貨/);
  assert.match(await page.locator('.flow-pipeline').innerText(), /寫入[\s\S]*新增其他表資料[\s\S]*更新母表/);
  const saved = (await api(`/api/tables/${orders.id}/automations`))[0];
  assert.deepEqual(saved.definition.actions, [{ fieldId: orders.fields[2].id, value: null, source: 'today' }]);
  assert.equal(saved.definition.creates[0].values.length, 4);
  console.log('PASS required target check, suggested mappings, lock warning, saved card wording and approval lane');

  // 實際操作：資料詳情送審、核准 → 本筆結案日期＝今天，出貨紀錄新增一筆並連回。
  const repair = await api(`/api/tables/${orders.id}/records`, 'POST', { data: { kind: 'repair', item: '壓縮機' } });
  await page.reload();
  await page.locator('.grid-open').first().click();
  await button('提交已儲存版本').click();
  await page.getByRole('heading', { name: '簽核：待審', exact: true }).waitFor();
  await page.getByLabel('簽核意見').fill('同意'); await button('核准').click();
  await page.getByRole('heading', { name: '簽核：已核准', exact: true }).waitFor();
  await page.waitForFunction(day => [...document.querySelectorAll('.side-panel input')].some(i => i.value === day), today);
  const approved = await api(`/api/tables/${orders.id}/records/${repair.id}`);
  assert.equal(approved.data.closed, today); assert.equal(approved.approval.state, 'approved');
  const shipped = (await api(`/api/tables/${ships.id}/records`)).items;
  assert.equal(shipped.length, 1);
  assert.deepEqual({ order: shipped[0].data.order, item: shipped[0].data.item, date: shipped[0].data.date, status: shipped[0].data.status }, { order: repair.id, item: '壓縮機', date: today, status: '待出貨' });
  // 出貨紀錄連到已核准工單 → 跟著鎖定。
  await api(`/api/tables/${ships.id}/records/${shipped[0].id}`, 'PATCH', { data: { status: '已出貨' }, expectedVersion: shipped[0].version }, 409);
  console.log('PASS approve in record panel sets today and creates linked shipment once; shipment follows the lock');

  // 條件不符：檢查類型核准不新增。品項空白的維修工單 → 規則失敗略過，簽核照常成功。
  const check = await api(`/api/tables/${orders.id}/records`, 'POST', { data: { kind: 'check', item: '濾網' } });
  const blank = await api(`/api/tables/${orders.id}/records`, 'POST', { data: { kind: 'repair' } });
  for (const r of [check, blank]) {
    await api(`/api/tables/${orders.id}/records/${r.id}/approval`, 'POST', { action: 'submit', expectedVersion: r.version });
    const approval = await api(`/api/tables/${orders.id}/records/${r.id}/approval`, 'POST', { action: 'approve', expectedVersion: r.version + 1 });
    assert.equal(approval.state, 'approved');
  }
  assert.equal((await api(`/api/tables/${ships.id}/records`)).items.length, 1);
  assert.equal((await api(`/api/tables/${orders.id}/records/${blank.id}`)).data.closed, undefined);
  await page.keyboard.press('Escape'); await page.locator('.side-panel-backdrop').waitFor({ state: 'detached' });
  await button('流程').click(); await button('重新載入規則與紀錄').click();
  await rule.locator('.flow-stats', { hasText: '成功 1' }).waitFor();
  const stats = await rule.locator('.flow-stats').innerText();
  assert.match(stats, /成功 1 · 條件不符 1 · 錯誤 1/);
  assert.match(stats, /最近錯誤：「出貨紀錄\d+」的「品項」必填，但新增時沒有值。/);
  console.log('PASS condition miss and failing creation are logged, approval still succeeds, friendly error on card');

  // 409：別人改了規則 → 儲存時保留草稿，可載入最新並保留修改。
  await rule.getByRole('button', { name: '編輯規則' }).click();
  assert.equal(await page.locator('.flow-mapping').count(), 4);
  assert.ok(await page.getByLabel('今天', { exact: true }).isChecked());
  await api(`/api/tables/${orders.id}/automations/${saved.id}`, 'PUT', { name: '核准後出貨（別人改）', enabled: true, definition: saved.definition, expectedVersion: saved.version });
  await page.locator('.flow-mapping').nth(3).getByLabel('新增的值').fill('待包裝');
  await button('儲存規則').click();
  await page.getByRole('alert').getByText('規則已被其他人修改，草稿仍保留。').waitFor();
  await button('載入最新規則並保留草稿').click();
  await page.getByText('已載入最新版本並保留修改', { exact: false }).waitFor();
  assert.equal(await page.getByLabel('規則名稱', { exact: true }).inputValue(), '核准後出貨（別人改）');
  assert.equal(await page.locator('.flow-mapping').nth(3).getByLabel('新增的值').inputValue(), '待包裝');
  await button('儲存規則').click();
  await page.getByRole('status').getByText('規則已儲存').waitFor();
  assert.equal((await api(`/api/tables/${orders.id}/automations`))[0].definition.creates[0].values[3].value, '待包裝');
  console.log('PASS 409 keeps draft, recover merges the latest name with the edited mapping');

  // 後端仍擋不合法設定（例如新增到同一張表），畫面顯示白話訊息。
  await button('＋ 新增規則').click();
  await page.getByLabel('規則名稱', { exact: true }).fill('壞規則');
  // 新規則的動作列預設「請選擇要設定的欄位」，沒選欄位時不能儲存。
  assert.ok(await button('儲存規則').isDisabled());
  await page.getByLabel('動作欄位').selectOption({ label: '類型' });
  await page.route(`**/api/tables/${orders.id}/automations`, async route => {
    if (route.request().method() !== 'POST') return route.continue();
    const body = route.request().postDataJSON(); body.definition.actions = []; body.definition.creates = [{ tableId: orders.id, values: [{ fieldId: orders.fields[1].id, source: 'value', value: 'x' }] }];
    return route.continue({ postData: JSON.stringify(body) });
  });
  await button('儲存規則').click();
  await page.getByRole('alert').getByText('不能新增到規則所在的同一張表。').waitFor();
  await page.unroute(`**/api/tables/${orders.id}/automations`);
  await button('清空草稿').click(); await button('放棄草稿').click();
  console.log('PASS server rejects own-table creation with a readable message');

  // 從卡片開啟目標表，刷新後規則仍在。
  await card('核准後出貨（別人改）').getByRole('button', { name: /^開啟「出貨紀錄\d+」$/ }).click();
  await page.waitForFunction(id => location.hash === `#table-${id}`, ships.id);
  await page.getByRole('heading', { name: shipName }).first().waitFor();
  await page.goto(`${base}/#table-${orders.id}`); await page.reload(); await button('流程').click();
  await card('核准後出貨（別人改）').waitFor();
  console.log('PASS open target table from the card, rule persists after refresh');

  await page.setViewportSize({ width: 390, height: 844 }); await page.reload(); await button('流程').click(); await card('核准後出貨（別人改）').waitFor();
  await card('核准後出貨（別人改）').getByRole('button', { name: '編輯規則' }).click();
  await page.locator('.flow-mapping').first().waitFor();
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'flow designer overflows mobile page');
  if (shots) await page.screenshot({ path: `${shots}/flow-designer-390.png`, fullPage: true });
  assert.deepEqual(errors, []);
  console.log('PASS 390px without horizontal overflow, no runtime errors');
} finally { await browser.close(); }
