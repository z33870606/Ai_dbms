// 資料工具列與「篩選與排序」：條件立即生效、存成／更新檢視、409／403、面板鍵盤、窄螢幕、個人顯示欄位與載入失敗重試。
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { mkdirSync } from 'node:fs';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const base = process.argv[2] || 'http://localhost:5080';
const browser = await chromium.launch({ channel: process.env.E2E_BROWSER || 'msedge', headless: true });
const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
const shots = process.env.E2E_SHOTS;
if (shots) mkdirSync(shots, { recursive: true });
async function api(path, method = 'GET', data) {
  const response = await page.request.fetch(base + path, { method, data });
  assert.ok(response.ok(), await response.text());
  return response.json();
}
const settings = () => page.getByRole('dialog', { name: '篩選與排序' });
const open = () => page.getByRole('button', { name: /^篩選與排序/ }).click();
const close = () => page.getByRole('button', { name: '關閉篩選與排序' }).click();
const firstValue = () => page.locator('.grid-table tbody tr').first().locator('td').nth(0).innerText();
try {
  const table = await api('/api/tables', 'POST', {
    name: `工具列驗收${Date.now()}`, fields: [{ fieldKey: 'title', label: '名稱', type: 'text' }, { fieldKey: 'value', label: '數值', type: 'number', numberMode: 'integer' }],
  });
  for (const [title, value] of [['範例', 10], ['第二筆', 30], ['第三筆', 20]]) await api(`/api/tables/${table.id}/records`, 'POST', { data: { title, value } });
  await page.goto(base + '/#table-' + table.id);
  await page.locator('.grid-table').waitFor();
  assert.equal(await page.locator('.table-toolbar').count(), 1);

  await open();
  await settings().dispatchEvent('keydown', { key: 'Escape', isComposing: true });
  assert.equal(await settings().count(), 1);
  await page.keyboard.press('Tab');
  assert.equal(await page.getByRole('button', { name: '關閉篩選與排序' }).evaluate(e => e === document.activeElement), true);
  await page.keyboard.press('Shift+Tab');
  assert.equal(await settings().evaluate(e => e.contains(document.activeElement)), true);
  await page.getByRole('button', { name: '＋ 排序', exact: true }).click();
  await page.getByLabel('排序欄位').selectOption(table.fields[1].id);
  await page.getByLabel('排序方向').selectOption('desc');
  await page.waitForFunction(() => document.querySelector('.grid-table tbody tr td:nth-child(3)')?.innerText.trim() === '30');
  await page.keyboard.press('Escape');
  assert.equal(await settings().count(), 0);
  assert.equal(await page.getByRole('button', { name: /^篩選與排序/ }).evaluate(e => e === document.activeElement), true);
  await page.locator('.view-changed').getByText('已套用條件').waitFor();
  await page.getByRole('button', { name: '設計', exact: true }).click();
  await page.getByRole('button', { name: '資料', exact: true }).click();
  await page.locator('.grid-table').waitFor();
  assert.equal(await firstValue(), '第二筆');
  console.log('PASS focus trap, IME Escape, conditions apply immediately and survive mode navigation');

  await page.locator('.view-changed').getByRole('button', { name: '存成檢視' }).click();
  await settings().getByLabel('檢視名稱').fill('數值高到低');
  await settings().getByRole('button', { name: '儲存', exact: true }).click();
  await settings().getByRole('button', { name: '刪除檢視' }).waitFor();
  const viewId = await page.getByLabel('檢視', { exact: true }).inputValue();
  const saved = (await api(`/api/tables/${table.id}/views`)).find(v => v.id === viewId);
  await api(`/api/tables/${table.id}/views/${viewId}`, 'PUT', { name: '數值高到低', expectedVersion: saved.version, definition: saved.definition });
  await page.getByLabel('排序方向').selectOption('asc');
  await page.waitForFunction(() => document.querySelector('.grid-table tbody tr td:nth-child(3)')?.innerText.trim() === '10');
  await settings().getByRole('button', { name: '更新「數值高到低」' }).click();
  await settings().getByRole('alert').filter({ hasText: '這個檢視剛被別人改過' }).waitFor();
  assert.equal(await page.getByLabel('排序方向').inputValue(), 'asc');
  assert.equal(await settings().getByRole('button', { name: '更新「數值高到低」' }).isDisabled(), true);
  await settings().getByRole('button', { name: '另存新檢視' }).click();
  await settings().getByLabel('檢視名稱').fill('數值低到高');
  await settings().getByRole('button', { name: '儲存', exact: true }).click();
  await page.waitForFunction(() => { const s = document.querySelector('select[aria-label="檢視"]'); return s.options[s.selectedIndex]?.text === '數值低到高'; });
  const copyId = await page.getByLabel('檢視', { exact: true }).inputValue();
  assert.notEqual(copyId, viewId);
  await close();
  await page.getByLabel('檢視', { exact: true }).selectOption(viewId);
  await page.waitForFunction(() => document.querySelector('.grid-table tbody tr td:nth-child(3)')?.innerText.trim() === '30');
  await page.getByLabel('檢視', { exact: true }).selectOption(copyId);
  await page.waitForFunction(() => document.querySelector('.grid-table tbody tr td:nth-child(3)')?.innerText.trim() === '10');
  console.log('PASS save as view, real 409 keeps changes and disables update, save-as keeps both, switching needs no confirm');

  await page.reload();
  await page.getByLabel('檢視', { exact: true }).selectOption(copyId);
  await open();
  assert.equal(await page.getByLabel('排序方向').inputValue(), 'asc');
  const endpoint = `**/api/tables/${table.id}/views/${copyId}`;
  await page.route(endpoint, route => route.fulfill({ status: 403, json: { title: '無權限', detail: '沒有修改檢視權限' } }));
  await page.getByLabel('排序方向').selectOption('desc');
  await settings().getByRole('button', { name: '更新「數值低到高」' }).click();
  await settings().getByRole('alert').waitFor();
  assert.equal(await page.getByLabel('排序方向').inputValue(), 'desc');
  await page.unroute(endpoint);
  await settings().getByRole('button', { name: '更新「數值低到高」' }).click();
  await settings().getByRole('button', { name: '更新「數值低到高」' }).waitFor({ state: 'detached' });
  assert.equal((await api(`/api/tables/${table.id}/views`)).find(v => v.id === copyId).definition.sorts[0].direction, 'desc');
  console.log('PASS saved settings restore after refresh; injected 403 keeps changes and retry saves');

  for (const width of [1024, 390]) {
    await page.setViewportSize({ width, height: 900 });
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
    if (shots) await page.screenshot({ path: `${shots}/toolbar-settings-${width}.png` });
  }
  await settings().getByRole('button', { name: '刪除檢視', exact: true }).click();
  await page.locator('.modal').getByRole('button', { name: '刪除檢視', exact: true }).click();
  await page.waitForFunction(() => document.querySelector('select[aria-label="檢視"]').value === '');
  assert.equal((await api(`/api/tables/${table.id}/views`)).some(v => v.id === copyId), false);
  await close();
  assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
  console.log('PASS narrow viewport, deletion confirmation, persisted deletion');

  await page.setViewportSize({ width: 1440, height: 1000 });
  await open();
  await settings().locator('.view-columns').getByRole('checkbox', { name: '數值' }).uncheck();
  await close(); await page.reload();
  await page.locator('.grid-table').waitFor();
  assert.deepEqual(await page.locator('.grid-th-label').allTextContents(), ['名稱']);
  await open();
  await settings().locator('.view-columns').getByRole('checkbox', { name: '數值' }).check();
  await page.getByRole('button', { name: '＋ 篩選', exact: true }).click();
  await page.getByLabel('篩選值').fill('不會出現的值');
  await page.getByText('共 0 筆', { exact: true }).waitFor();
  await settings().getByRole('button', { name: '清除條件', exact: true }).click();
  await close();
  await page.waitForFunction(() => document.querySelectorAll('.grid-table tbody tr').length > 1);
  // 搜尋改走 records/query（所有欄位），一般讀取走 GET records。
  const recordEndpoint = new RegExp(`/api/tables/${table.id}/records(\\?|/query)`);
  await page.route(recordEndpoint, route => route.abort());
  await page.getByRole('searchbox').fill('項目');
  await page.getByRole('button', { name: '重試載入資料', exact: true }).waitFor();
  await page.unroute(recordEndpoint);
  await page.getByRole('button', { name: '重試載入資料', exact: true }).click();
  await page.locator('.grid-table').waitFor();
  console.log('PASS personal columns persist, no-match/clear returns data, failed record load can retry');
} finally { await browser.close(); }
