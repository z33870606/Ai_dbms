// 流程一～六走查修正：建欄 Enter 換下一個、表頭「＋」一步到位、選取格子直接打中文、新增列 Enter 建立、
// 新增列沒存就離開要確認、換表捲回第一欄、連結清單點了才展開、存檔後寫出規則填的欄位。
// 執行：node e2e/flow6.e2e.mjs http://localhost:5090
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { mkdirSync } from 'node:fs';

const require = createRequire(import.meta.url);
const { chromium } = require(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const base = process.argv[2] || 'http://localhost:5080';
const shots = process.env.E2E_SHOTS || 'e2e-shots';
mkdirSync(shots, { recursive: true });

const browser = await chromium.launch({ channel: process.env.E2E_BROWSER || 'msedge', headless: true });
const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
const errors = []; page.on('pageerror', error => errors.push(error.message));
const steps = [];
async function step(name, run) {
  try { await run(); steps.push(`PASS ${name}`); }
  catch (error) {
    steps.push(`FAIL ${name}: ${error.message.split('\n')[0]}`);
    await page.screenshot({ path: `${shots}/f6-fail-${steps.length}.png` });
    throw error;
  }
}
async function api(path, method = 'GET', data) {
  const response = await page.request.fetch(base + path, { method, data });
  assert.ok(response.ok(), `${method} ${path}: ${(await response.text()).slice(0, 300)}`);
  return response.json();
}
const tag = Date.now().toString().slice(-6);
const button = name => page.getByRole('button', { name, exact: true });
const panel = () => page.locator('.side-panel').last();
const draftRow = () => page.locator('.grid-table tbody tr').last();
let vendor, product;

try {
  await page.goto(base);

  await step('建表：名稱框按 Enter 換到下一個欄位，不會直接建立', async () => {
    await page.getByRole('button', { name: '建立與範本' }).first().click();
    await panel().getByPlaceholder('例如：客戶名單').fill(`供應商${tag}`);
    await page.keyboard.press('Enter');
    await page.keyboard.type('名稱'); await page.keyboard.press('Enter');
    await page.keyboard.type('電話'); await page.keyboard.press('Enter');
    assert.equal(await panel().locator('input[data-name]').count(), 3);
    assert.equal(await page.evaluate(() => document.activeElement?.hasAttribute('data-name')), true);
    await button('建立資料表').click();
    await page.getByRole('heading', { name: `供應商${tag}` }).waitFor();
    vendor = (await api('/api/tables')).find(t => t.name === `供應商${tag}`);
    assert.deepEqual(vendor.fields.map(f => f.label), ['名稱', '電話']);
  });

  await step('表頭「＋」：一般欄位、連結、子表格、計算欄各一步；空白列不算', async () => {
    await page.locator('.grid-addcol button').click();
    assert.deepEqual(await page.locator('.grid-add-menu [role=menuitem] b').allInnerTexts(), ['一般欄位', '連結其他資料表', '子表格', '計算欄']);
    await page.getByRole('menuitem', { name: /^一般欄位/ }).click();
    await panel().getByRole('button', { name: '建立欄位' }).waitFor();
    assert.ok(await panel().getByRole('button', { name: '建立欄位' }).isDisabled());
    await panel().getByLabel('第 1 個欄位名稱').fill('付款天數');
    await panel().getByLabel('第 1 個欄位名稱').press('Enter');
    assert.equal(await page.evaluate(() => document.activeElement?.getAttribute('aria-label')), '第 2 個欄位名稱');
    await panel().getByLabel('第 1 個欄位類型').selectOption('number');
    await panel().getByRole('button', { name: '建立 1 個欄位' }).click();
    await panel().waitFor({ state: 'detached' });
    vendor = await api(`/api/tables/${vendor.id}`);
    assert.deepEqual(vendor.fields.map(f => f.label), ['名稱', '電話', '付款天數']);
    await page.locator('.grid-addcol button').click();
    await page.getByRole('menuitem', { name: /^連結其他資料表/ }).click();
    await panel().getByText('要連到哪一張資料表').waitFor();
    await page.keyboard.press('Escape'); await panel().waitFor({ state: 'detached' });
  });

  await step('選取格子直接打中文（輸入法組字）就開始編輯，Enter 一路填到最後一格建立', async () => {
    await draftRow().locator('td').first().click();
    // 中文輸入法：keydown 是 Process，字在 compositionend 才出來。
    await page.locator('.grid-scroll').dispatchEvent('keydown', { key: 'Process', bubbles: true });
    const ime = page.locator('.grid-ime');
    assert.equal(await page.evaluate(() => document.activeElement?.classList.contains('grid-ime')), true);
    await ime.evaluate(input => { input.dispatchEvent(new CompositionEvent('compositionstart')); input.value = '甲公司'; input.dispatchEvent(new CompositionEvent('compositionend', { data: '甲公司' })); });
    const editor = page.locator('.grid-table .grid-editor input');
    await editor.waitFor();
    assert.equal(await editor.inputValue(), '甲公司');
    assert.deepEqual(await editor.evaluate(input => [input.selectionStart, input.selectionEnd]), [3, 3], 'caret stays at the end');
    await page.keyboard.type('股份');
    await page.keyboard.press('Enter'); // 新增列：Enter 跳到下一格
    await page.keyboard.press('Enter'); await page.keyboard.type('02-1234'); await page.keyboard.press('Enter');
    assert.equal((await api(`/api/tables/${vendor.id}/records`)).totalCount, 0, 'not created before the last cell');
    assert.equal(await page.locator('.grid-table td.is-selected').evaluate(td => td.cellIndex), 3, 'Enter moved to the last cell');
    await page.keyboard.press('Enter'); await page.keyboard.type('30'); await page.keyboard.press('Enter');
    await page.locator('.toast', { hasText: /^已新增$/ }).waitFor();
    await page.locator('.grid-table tbody tr').nth(1).waitFor();
    const rows = (await api(`/api/tables/${vendor.id}/records`)).items;
    assert.equal(rows.length, 1);
    assert.deepEqual(Object.values(rows[0].data).sort(), [30, '02-1234', '甲公司股份'].sort());
  });

  await step('新增列填一半就切到別張表，要先確認', async () => {
    await draftRow().locator('td').first().click();
    await page.keyboard.press('Enter'); await page.keyboard.type('未存'); await page.keyboard.press('Tab');
    const other = (await api('/api/tables')).find(t => t.id !== vendor.id);
    await page.getByRole('link', { name: other.name, exact: true }).click();
    await page.getByText('離開目前資料表？', { exact: true }).waitFor();
    await page.locator('.modal .btn-link').click();
    assert.ok(page.url().endsWith(vendor.id));
    await page.keyboard.press('Escape');
  });

  await step('換表時格線從第一欄開始', async () => {
    product = await api('/api/tables', 'POST', { name: `寬表${tag}`, fields: Array.from({ length: 14 }, (_, i) => ({ fieldKey: `f${i}`, label: `欄位${i + 1}`, type: 'text' })) });
    await page.goto(`${base}/#table-${product.id}`); await page.reload();
    await page.locator('.grid-scroll').evaluate(el => { el.scrollLeft = el.scrollWidth; });
    assert.ok(await page.locator('.grid-scroll').evaluate(el => el.scrollLeft > 0));
    await page.getByRole('link', { name: vendor.name, exact: true }).click();
    await page.locator('.grid-table thead th', { hasText: '付款天數' }).waitFor();
    await page.waitForFunction(() => document.querySelector('.grid-scroll')?.scrollLeft === 0);
  });

  await step('連結欄的選項清單點了搜尋框才展開', async () => {
    const link = await api(`/api/tables/${product.id}/fields`, 'POST', { fieldKey: 'vendor', label: '供應商', type: 'link', linkedTableId: vendor.id, expectedVersion: product.version });
    assert.ok(link);
    await page.goto(`${base}/#table-${product.id}`); await page.reload();
    await button('＋ 用表單新增').click();
    const search = panel().getByPlaceholder('搜尋要連結的資料');
    await search.waitFor();
    assert.equal(await panel().locator('.link-menu').count(), 0, 'list closed until focus');
    await search.click();
    await panel().locator('.link-menu').getByRole('button', { name: '甲公司股份' }).click();
    await panel().locator('.link-badge', { hasText: '甲公司股份' }).waitFor();
    assert.equal(await panel().locator('.link-menu').count(), 0);
    await page.keyboard.press('Escape'); await page.locator('.modal .btn-danger').click().catch(() => {});
  });

  await step('規則填的值寫在存檔提示裡', async () => {
    const fieldId = vendor.fields.find(f => f.label === '電話').id;
    await api(`/api/tables/${vendor.id}/automations`, 'POST', { name: '預設電話', enabled: true, definition: { trigger: 'create', conditions: [], actions: [{ fieldId, value: '未提供' }] } });
    await page.goto(`${base}/#table-${vendor.id}`); await page.reload();
    await button('＋ 用表單新增').click();
    await panel().locator('label.form-field', { hasText: '名稱' }).locator('input').fill('乙公司');
    await button('儲存資料').click();
    await panel().getByText('資料已儲存。規則填入：電話＝未提供', { exact: true }).waitFor();
    await page.keyboard.press('Escape');
  });

  await step('沒有文字欄的表不顯示搜尋框', async () => {
    const numbers = await api('/api/tables', 'POST', { name: `只有數字${tag}`, fields: [{ fieldKey: 'n', label: '數量', type: 'number' }] });
    await page.goto(`${base}/#table-${numbers.id}`); await page.reload();
    await page.locator('.grid-table thead th', { hasText: '數量' }).waitFor();
    assert.equal(await page.locator('.toolbar-search').count(), 0);
    await page.goto(`${base}/#table-${vendor.id}`); await page.reload();
    await page.getByPlaceholder('搜尋', { exact: true }).waitFor();
  });

  await step('帶入欄的設定寫出從哪個連結欄帶入，點了打開那個連結欄', async () => {
    product = await api(`/api/tables/${product.id}`);
    const link = product.fields.find(f => f.fieldKey === 'vendor');
    const phone = vendor.fields.find(f => f.label === '電話');
    await api(`/api/tables/${product.id}/fields`, 'POST', { fieldKey: 'vphone', label: '供應商電話', type: 'lookup', lookupSourceFieldId: link.id, lookupTargetFieldId: phone.id, expectedVersion: product.version });
    await page.goto(`${base}/#table-${product.id}`); await page.reload();
    const header = page.locator('.grid-table thead th').filter({ has: page.locator('.grid-th-label', { hasText: /^供應商電話$/ }) });
    await header.locator('.grid-th-menu').click();
    if (await page.getByRole('menuitem', { name: '欄位設定' }).count()) await page.getByRole('menuitem', { name: '欄位設定' }).click();
    await panel().getByText('從連結欄').waitFor();
    await panel().getByRole('button', { name: '供應商', exact: true }).click();
    await panel().getByText('連到').waitFor();
    assert.equal(await panel().getByLabel('欄位名稱', { exact: true }).inputValue(), '供應商');
    await page.keyboard.press('Escape');
  });

  await step('拖拉表頭調整欄位順序（就是「顯示欄位」的順序）', async () => {
    const label = n => page.locator('.grid-table thead th').filter({ has: page.locator('.grid-th-label', { hasText: new RegExp(`^${n}$`) }) });
    await label('欄位3').dragTo(label('欄位1'));
    await page.waitForFunction(() => [...document.querySelectorAll('.grid-table thead .grid-th-label')].slice(0, 3).map(e => e.innerText).join() === '欄位3,欄位1,欄位2');
    assert.equal(await page.getByText('正在讀取資料…').count(), 0, 'reordering columns does not reload the rows');
    await page.reload();
    await page.waitForFunction(() => [...document.querySelectorAll('.grid-table thead .grid-th-label')].slice(0, 3).map(e => e.innerText).join() === '欄位3,欄位1,欄位2');
  });

  assert.deepEqual(errors, []);
} finally {
  console.log(steps.join('\n'));
  await browser.close();
}
