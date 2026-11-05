// 儀表板（第 6 階段第一批）：管理者建立、預覽、排序、保存、刷新、離開保護、409、失效元件、窄畫面與刪除。
// 對「免登入＋範例資料」的 API 執行；測試自建資料表，不依賴範例資料內容。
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
async function addWidget(setup) {
  await page.getByRole('button', { name: '新增元件', exact: true }).click();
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

  // 入口：側欄「儀表板」→ 新增儀表板。
  await page.goto(base);
  await page.getByRole('button', { name: '儀表板', exact: true }).first().click();
  await page.waitForURL(/#dashboard$/);
  const start = page.getByRole('button', { name: /^(新增儀表板|建立第一個儀表板)$/ }).first();
  await start.click();
  await page.getByLabel('儀表板名稱').fill(name);

  await addWidget(async () => {
    await editor().getByLabel('資料表').selectOption(table.id);
    await editor().getByRole('button', { name: '新增篩選條件' }).click();
    await editor().getByLabel('篩選欄位').selectOption(status.id);
    await editor().getByLabel('篩選值').selectOption('open');
    await editor().getByLabel('標題').fill('未完成');
    await editor().locator('.dash-kpi strong').filter({ hasText: /^3$/ }).waitFor();
  });
  await addWidget(async () => {
    assert.equal(await editor().getByLabel('資料表').inputValue(), table.id, '新元件沿用上一個元件的資料表');
    await editor().getByLabel('長條圖（依欄位分組比較）').check();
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
  console.log('PASS widgets preview server totals: filtered count 3, grouped sum 300/700, average 250 skips blanks');

  await page.getByRole('button', { name: '將「平均費用」上移' }).click();
  assert.deepEqual(await titles(), ['未完成', '平均費用', '各狀態費用']);
  // 修改後按 Esc：先確認是否放棄，元件不變。
  await page.getByRole('button', { name: '修改「未完成」' }).click();
  await editor().getByLabel('標題').fill('改了但不要');
  await page.keyboard.press('Escape');
  await confirmButton('放棄修改').click();
  await editor().waitFor({ state: 'detached' });
  assert.deepEqual(await titles(), ['未完成', '平均費用', '各狀態費用']);

  await page.getByRole('button', { name: '儲存儀表板', exact: true }).click();
  await page.getByText('已儲存儀表板').waitFor();
  await page.reload();
  await card('平均費用').locator('.dash-kpi strong').filter({ hasText: /^250$/ }).waitFor();
  assert.equal(await card('未完成').locator('.dash-kpi strong').innerText(), '3');
  assert.deepEqual(await titles(), ['未完成', '平均費用', '各狀態費用']);
  console.log('PASS saved dashboard and order survive a page reload');

  // 未儲存修改時離開，要先確認；取消留在原處。
  await page.getByRole('button', { name: '編輯儀表板' }).click();
  await page.getByRole('button', { name: '將「各狀態費用」上移' }).click();
  await page.getByRole('link', { name: table.name, exact: true }).click();
  await confirmButton('取消').click();
  assert.match(page.url(), /#dashboard$/);
  await page.getByRole('button', { name: '取消', exact: true }).first().click();
  await confirmButton('放棄修改').click();
  assert.deepEqual(await titles(), ['未完成', '平均費用', '各狀態費用']);
  console.log('PASS leaving or cancelling with unsaved changes asks first and keeps the saved version');

  // 409：別的管理者先存，畫面保留草稿並提供另存或載入最新。
  const saved = (await api('/api/dashboards')).find(d => d.name === name);
  await page.getByRole('button', { name: '編輯儀表板' }).click();
  await page.getByRole('button', { name: '移除「平均費用」' }).click();
  await confirmButton('移除元件').click();
  await api(`/api/dashboards/${saved.id}`, 'PUT', { name: `${name}（同事）`, widgets: saved.widgets, expectedVersion: saved.version });
  await page.getByRole('button', { name: '儲存儀表板', exact: true }).click();
  await page.getByRole('alert').filter({ hasText: '其他管理者剛修改' }).waitFor();
  assert.ok(await page.getByRole('button', { name: '儲存儀表板', exact: true }).isDisabled());
  assert.deepEqual(await titles(), ['未完成', '各狀態費用'], '409 後草稿仍在');
  await page.getByRole('button', { name: '放棄我的修改並載入最新' }).click();
  await confirmButton('放棄修改並載入').click();
  await card('平均費用').waitFor();
  console.log('PASS 409 keeps the draft and loads the latest version only after confirmation');

  // 欄位被刪：該元件說明原因，其餘元件照常。
  const latest = await api(`/api/tables/${table.id}`);
  await api(`/api/tables/${table.id}/fields/${fee.id}?expectedVersion=${latest.version}`, 'DELETE');
  await page.getByRole('button', { name: '重新整理' }).click();
  await card('平均費用').getByText('計算用的欄位已刪除').waitFor();
  await card('各狀態費用').getByText('計算用的欄位已刪除').waitFor();
  assert.equal(await card('未完成').locator('.dash-kpi strong').innerText(), '3');
  console.log('PASS a widget whose field was deleted explains itself without breaking the others');

  await page.setViewportSize({ width: 390, height: 844 });
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), '390px 無水平溢出');
  await page.setViewportSize({ width: 1280, height: 900 });

  await page.getByRole('button', { name: '編輯儀表板' }).click();
  await page.getByRole('button', { name: '刪除這個儀表板' }).click();
  await confirmButton('刪除儀表板').click();
  await page.getByText('已刪除儀表板').waitFor();
  assert.ok(!(await api('/api/dashboards')).some(d => d.id === saved.id));
  console.log('PASS 390px has no horizontal overflow; delete asks first and removes the dashboard');
  assert.deepEqual(errors, []);
} finally { await browser.close(); }
