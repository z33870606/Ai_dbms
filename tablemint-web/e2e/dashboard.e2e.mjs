// 儀表板：管理者每個動作直接保存（加卡片、修改、排序、移除、改名、刪除），別人同時改過時以最新版本重做；
// 預覽用伺服器全部資料、失效卡片自己說明、窄畫面。對「免登入＋範例資料」的 API 執行；測試自建資料表。
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const base = process.argv[2] || 'http://127.0.0.1:5080';
const browser = await chromium.launch({ channel: process.env.E2E_BROWSER || 'msedge', headless: true });
const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
const errors = []; page.on('pageerror', e => errors.push(e.message));
async function api(path, method = 'GET', data) { const r = await page.request.fetch(base + path, { method, data }); assert.ok(r.ok(), await r.text()); return r.status() === 204 ? null : r.json(); }
const editor = () => page.locator('.side-panel');
const card = title => page.locator('.dash-card').filter({ has: page.getByRole('heading', { name: title, exact: true }) });
const confirmButton = name => page.locator('.modal').getByRole('button', { name, exact: true });
const titles = () => page.locator('.dash-grid .dash-card-head h3').allInnerTexts();
const savedBoard = async id => api(`/api/dashboards/${id}`);
async function addWidget(setup) {
  await page.getByRole('button', { name: '＋ 新增卡片', exact: true }).first().click();
  await editor().waitFor();
  await setup();
  await editor().getByRole('button', { name: '加到儀表板', exact: true }).click();
  await editor().waitFor({ state: 'detached' });
}
try {
  const stamp = Date.now(), name = `驗收儀表板${stamp}`;
  const table = await api('/api/tables', 'POST', { name: `儀表工單${stamp}`, fields: [
    { fieldKey: 'title', label: '單號', type: 'text' },
    { fieldKey: 'status', label: '狀態', type: 'singleSelect', options: [{ value: 'open', label: '處理中', isActive: true }, { value: 'done', label: '已完成', isActive: true }] },
    { fieldKey: 'fee', label: '費用', type: 'number', numberMode: 'decimal' }] });
  const [, status, fee] = table.fields;
  for (const data of [{ title: 'A', status: 'open', fee: 100 }, { title: 'B', status: 'open', fee: 200 }, { title: 'C', status: 'done', fee: 300 }, { title: 'D', status: 'open' }, { title: 'E', status: 'done', fee: 400 }])
    await api(`/api/tables/${table.id}/records`, 'POST', { data });

  // 入口：側欄「儀表板」→ 建立（已有儀表板時在「⋯ → 新增儀表板」），改名稱。
  await page.goto(base);
  await page.getByRole('button', { name: '儀表板', exact: true }).first().click();
  await page.waitForURL(/#dashboard$/);
  await page.locator('section.dash > p.dash-state').waitFor({ state: 'detached' });
  if (await page.getByRole('button', { name: '建立儀表板' }).count()) await page.getByRole('button', { name: '建立儀表板' }).click();
  else { await page.getByRole('button', { name: '儀表板選單' }).click(); await page.getByRole('menuitem', { name: '新增儀表板' }).click(); }
  await editor().waitFor();
  await editor().getByRole('button', { name: '取消' }).click();
  await editor().waitFor({ state: 'detached' });
  await page.getByRole('button', { name: '儀表板選單' }).click();
  await page.getByRole('menuitem', { name: '改名稱' }).click();
  await page.getByLabel('儀表板名稱').fill(name);
  await page.keyboard.press('Enter');
  await page.waitForFunction(n => [...document.querySelectorAll('.dash-toolbar h2, .dash-toolbar option:checked')].some(e => e.textContent === n), name);
  const board = (await api('/api/dashboards')).find(d => d.name === name);
  assert.ok(board, '改名直接保存');

  await addWidget(async () => {
    await editor().getByLabel('資料表').selectOption(table.id);
    await editor().getByRole('button', { name: '＋ 篩選' }).click();
    await editor().getByLabel('篩選欄位').selectOption(status.id);
    await editor().getByLabel('篩選值').selectOption('open');
    await editor().getByLabel('標題').fill('未完成');
    await editor().locator('.dash-kpi strong').filter({ hasText: /^3$/ }).waitFor();
  });
  await addWidget(async () => {
    assert.equal(await editor().getByLabel('資料表').inputValue(), table.id, '新卡片沿用上一張卡片的資料表');
    await editor().getByLabel('長條圖').check();
    await editor().getByLabel('計算方式').selectOption('sum');
    await editor().getByLabel('數值欄位').selectOption(fee.id);
    assert.equal(await editor().getByLabel('分組欄位').inputValue(), status.id);
    await editor().getByLabel('標題').fill('各狀態費用');
    await editor().locator('.dash-bar-row').filter({ hasText: '已完成' }).filter({ hasText: '700' }).waitFor();
  });
  await addWidget(async () => {
    await editor().getByLabel('計算方式').selectOption('avg');
    await editor().getByLabel('標題').fill('平均費用');
    await editor().locator('.dash-kpi strong').filter({ hasText: /^250$/ }).waitFor(); // 空白那筆不算進平均
  });
  assert.deepEqual((await savedBoard(board.id)).widgets.map(w => w.title), ['未完成', '各狀態費用', '平均費用'], '每加一張就保存');
  console.log('PASS cards preview server totals (filtered count 3, grouped sum 300/700, average 250 skips blanks) and save on add');

  await page.getByRole('button', { name: '將「平均費用」往前移' }).click();
  await page.waitForFunction(() => [...document.querySelectorAll('.dash-grid .dash-card-head h3')].map(h => h.innerText).join() === '未完成,平均費用,各狀態費用');
  // 修改後按 Esc：先確認是否放棄，卡片不變。
  await page.getByRole('button', { name: '修改「未完成」' }).click();
  await editor().getByLabel('標題').fill('改了但不要');
  await page.keyboard.press('Escape');
  await confirmButton('放棄修改').click();
  await editor().waitFor({ state: 'detached' });
  await page.reload();
  await card('平均費用').locator('.dash-kpi strong').filter({ hasText: /^250$/ }).waitFor();
  assert.equal(await card('未完成').locator('.dash-kpi strong').innerText(), '3');
  assert.deepEqual(await titles(), ['未完成', '平均費用', '各狀態費用']);
  console.log('PASS reorder saves immediately; cancelled edits do not; order survives a reload');

  // 別的管理者剛改過：動作以最新版本重做，不會蓋掉對方的修改。
  const before = await savedBoard(board.id);
  await api(`/api/dashboards/${board.id}`, 'PUT', { name: `${name}（同事）`, widgets: before.widgets, expectedVersion: before.version });
  await page.getByRole('button', { name: '移除「平均費用」' }).click();
  await confirmButton('移除').click();
  await card('平均費用').waitFor({ state: 'detached' });
  const merged = await savedBoard(board.id);
  assert.equal(merged.name, `${name}（同事）`, '同事改的名稱保留');
  assert.deepEqual(merged.widgets.map(w => w.title), ['未完成', '各狀態費用']);
  console.log('PASS a concurrent change by another admin is kept and my removal applies on top of it');

  // 欄位被刪：該卡片說明原因，其餘卡片照常。
  const latest = await api(`/api/tables/${table.id}`);
  await api(`/api/tables/${table.id}/fields/${fee.id}?expectedVersion=${latest.version}`, 'DELETE');
  await page.getByRole('button', { name: '重新整理' }).click();
  await card('各狀態費用').getByText('計算用的欄位已刪除').waitFor();
  assert.equal(await card('未完成').locator('.dash-kpi strong').innerText(), '3');
  console.log('PASS a card whose field was deleted explains itself without breaking the others');

  await page.setViewportSize({ width: 390, height: 844 });
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), '390px 無水平溢出');
  await page.setViewportSize({ width: 1280, height: 900 });

  await page.getByRole('button', { name: '儀表板選單' }).click();
  await page.getByRole('menuitem', { name: '刪除這個儀表板' }).click();
  await confirmButton('刪除儀表板').click();
  await page.getByText('已刪除儀表板').waitFor();
  assert.ok(!(await api('/api/dashboards')).some(d => d.id === board.id));
  console.log('PASS 390px has no horizontal overflow; delete asks first and removes the dashboard');
  assert.deepEqual(errors, []);
} finally { await browser.close(); }
