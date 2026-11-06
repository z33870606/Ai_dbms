import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
const require = createRequire(import.meta.url);
const { chromium } = require(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const base = process.argv[2] || 'http://localhost:5080';
const browser = await chromium.launch({ channel: process.env.E2E_BROWSER || 'msedge', headless: true });
const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
async function api(path, method = 'GET', body) {
  const response = await page.request.fetch(base + path, { method, data: body });
  assert.ok(response.ok(), `${method} ${path}: ${response.status()} ${await response.text()}`);
  return response.json();
}
try {
  const table = await api('/api/tables', 'POST', { name: `D1驗收${Date.now()}`, fields: [
    { fieldKey: 'name', label: '名稱', type: 'text', required: true },
    { fieldKey: 'qty', label: '數量', type: 'number', numberMode: 'integer' },
  ] });
  const record = await api(`/api/tables/${table.id}/records`, 'POST', { data: { name: '保留資料', qty: 7 } });
  await page.goto(base);
  await page.getByRole('link', { name: table.name, exact: true }).click();
  await page.getByRole('button', { name: '設計', exact: true }).click();
  await page.getByRole('button', { name: '表單設定', exact: true }).click();
  const cards = page.locator('.layout-card');
  await cards.nth(1).dragTo(cards.nth(0), { sourcePosition: { x: 10, y: 10 }, targetPosition: { x: 10, y: 10 } });
  assert.match(await cards.first().innerText(), /數量/);
  await page.getByLabel('數量寬度').selectOption('2');
  await page.getByRole('button', { name: '新增群組' }).click();
  await page.getByLabel('群組名稱', { exact: true }).fill('基本資訊');
  await cards.last().getByRole('button', { name: '往上移' }).click();
  await cards.nth(1).getByRole('button', { name: '往上移' }).click();
  assert.equal(await page.locator('.layout-preview .form-section-title').innerText(), '基本資訊');
  assert.match(await page.locator('.layout-preview .form-field').first().innerText(), /數量/);
  await page.getByRole('button', { name: '儲存表單設定', exact: true }).click();
  await page.getByText('表單設定已儲存。', { exact: true }).waitFor();
  console.log('PASS drag, widths, heading, live preview, save');
  await page.reload();
  await page.getByRole('button', { name: '設計', exact: true }).click();
  await page.getByRole('button', { name: '表單設定', exact: true }).click();
  assert.equal(await page.getByLabel('群組名稱', { exact: true }).inputValue(), '基本資訊');
  assert.equal(await page.getByLabel('數量寬度').inputValue(), '2');
  const stored = await api(`/api/tables/${table.id}`);
  assert.deepEqual(stored.fields, table.fields);
  assert.equal(stored.schemaVersion, table.schemaVersion);
  assert.deepEqual((await api(`/api/tables/${table.id}/records/${record.id}`)).data, record.data);
  console.log('PASS reload persistence, schema, keys, positions and values unchanged');
  await api(`/api/tables/${table.id}`, 'PATCH', { name: `${table.name}更新`, expectedVersion: stored.version });
  await page.getByLabel('群組名稱', { exact: true }).fill('未存草稿');
  await page.getByRole('button', { name: '儲存表單設定', exact: true }).click();
  await page.getByText(/你的草稿仍保留/).waitFor();
  assert.equal(await page.getByLabel('群組名稱', { exact: true }).inputValue(), '未存草稿');
  await page.getByRole('button', { name: '放棄草稿並載入最新設定' }).click();
  await page.getByText('已載入最新表單設定。', { exact: true }).waitFor();
  assert.equal(await page.getByLabel('群組名稱', { exact: true }).inputValue(), '基本資訊');
  console.log('PASS conflict retains draft, explicit reload restores latest');
  await page.getByRole('button', { name: '資料', exact: true }).click();
  await page.locator('.grid-table tbody tr').first().locator('.grid-rowhead button').first().click();
  assert.equal(await page.locator('.side-panel .form-section-title').innerText(), '基本資訊');
  assert.match(await page.locator('.side-panel .record-fields .form-field').first().innerText(), /數量/);
  await page.screenshot({ path: 'e2e-layout.png', fullPage: true });
  console.log('PASS actual record form uses saved layout');
} finally { await browser.close(); }
