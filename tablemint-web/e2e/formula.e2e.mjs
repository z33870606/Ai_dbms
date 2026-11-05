// 工作包 C（公式編輯器、伺服器預覽、修改公式重算）的瀏覽器驗收。前置條件同 grid.e2e.mjs。
// 執行：node e2e/formula.e2e.mjs http://localhost:5080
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
const steps = [];
async function step(name, run) {
  try {
    await run();
    steps.push(`PASS ${name}`);
  } catch (error) {
    steps.push(`FAIL ${name}: ${error.message.split('\n')[0]}`);
    await page.screenshot({ path: `${shots}/c-fail-${steps.length}.png` });
    throw error;
  }
}

async function api(path, options = {}) {
  return page.evaluate(async ([url, init]) => {
    const response = await fetch(url, {
      ...init,
      body: init.body ? JSON.stringify(init.body) : undefined,
      headers: init.body ? { 'Content-Type': 'application/json' } : {},
    });
    return { status: response.status, body: await response.json().catch(() => null) };
  }, [path, options]);
}

const modal = () => page.locator('.side-panel').last();
const name = `C驗收${Date.now().toString().slice(-6)}`;
let table;

async function totals() {
  const fresh = (await api(`/api/tables/${table.id}`)).body;
  const key = fresh.fields.find(field => field.label === '小計').fieldKey;
  const page1 = (await api(`/api/tables/${table.id}/records?sortBy=createdAt&sortDirection=ascending`)).body;
  return page1.items.map(record => record.data[key]);
}

try {
  await step('準備有數量與單價的資料表', async () => {
    await page.goto(base);
    table = (await api('/api/tables', { method: 'POST', body: { name, fields: [
      { fieldKey: 'qty', label: '數量', type: 'number', required: false, numberMode: 'decimal', expectedVersion: 1 },
      { fieldKey: 'price', label: '單價', type: 'number', required: false, numberMode: 'decimal', expectedVersion: 1 },
    ] } })).body;
    await api(`/api/tables/${table.id}/records`, { method: 'POST', body: { data: { qty: 2, price: 3 } } });
    await api(`/api/tables/${table.id}/records`, { method: 'POST', body: { data: { qty: 12, price: 10 } } });
  });

  await step('點欄位與符號組公式，伺服器即時試算', async () => {
    await page.goto(base);
    await page.getByRole('link', { name }).first().click();
    await page.locator('.grid-table').waitFor();
    await page.locator('.grid-addcol button').click();
    await modal().getByRole('button', { name: /進階/ }).click();
    await modal().locator('input.form-control').first().fill('小計');
    await modal().locator('select').first().selectOption('formula');
    await modal().locator('.formula-palette button', { hasText: '數量' }).click();
    await modal().locator('.formula-palette button[title="乘"]').click();
    await modal().locator('.formula-palette button', { hasText: '單價' }).click();
    assert.equal(await modal().locator('textarea.formula-input').inputValue(), '[數量] * [單價]');
    await modal().locator('.formula-preview', { hasText: '第 2 筆 → 120' }).waitFor();
    assert.equal(await modal().getByText(/fqty|\{qty\}/).count(), 0);
    await page.screenshot({ path: `${shots}/c-01-editor.png` });
  });

  await step('寫錯時顯示中文提示，不能送出', async () => {
    await modal().locator('textarea.formula-input').fill('IF([數量] > 1, 2)');
    await modal().locator('.formula-preview.invalid', { hasText: 'IF 要寫成' }).waitFor();
    await modal().locator('textarea.formula-input').fill('IF([數量] > 10, [數量] * [單價] * 0.9, [數量] * [單價])');
    await modal().locator('.formula-preview', { hasText: '第 2 筆 → 108' }).waitFor();
    await modal().getByRole('button', { name: '新增欄位', exact: true }).click();
    await page.locator('.side-panel').waitFor({ state: 'detached' });
    assert.deepEqual((await totals()).map(Number), [6, 108]);
  });

  await step('表單修改數量時，公式由伺服器即時預覽', async () => {
    await page.locator('.grid-table tbody tr:not(.grid-draft)').first().locator('.grid-open').click();
    const qty = page.locator('.side-panel').locator('label.form-field', { hasText: '數量' }).locator('input');
    await qty.fill('20');
    const total = page.locator('.side-panel').locator('label.form-field', { hasText: '小計' }).locator('input');
    await page.waitForFunction(el => el.value === '54', await total.elementHandle());
    await page.screenshot({ path: `${shots}/c-02-form-preview.png` });
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: '放棄草稿並關閉' }).click();
    assert.deepEqual((await totals()).map(Number), [6, 108], 'preview must not save');
  });

  await step('從表頭修改公式並重算既有資料', async () => {
    await page.locator('.side-panel').waitFor({ state: 'detached' }).catch(() => {});
    const header = page.locator('.grid-table thead th', { hasText: '小計' });
    await header.hover();
    await header.locator('.grid-th-menu').click();
    const editor = modal().locator('textarea.formula-input');
    assert.match(await editor.inputValue(), /\[數量\]/);
    await editor.fill('ROUND([數量] * [單價] * 1.05, 1)');
    await modal().locator('.formula-preview', { hasText: '第 1 筆 → 6.3' }).waitFor();
    await modal().getByRole('button', { name: '儲存並重算' }).click();
    await page.locator('.toast', { hasText: '重算了 2 筆' }).waitFor();
    assert.deepEqual((await totals()).map(Number), [6.3, 126]);
    await page.screenshot({ path: `${shots}/c-03-recomputed.png` });
  });

  await step('會造成除以零的修改整批不套用', async () => {
    const fresh = (await api(`/api/tables/${table.id}`)).body;
    const total = fresh.fields.find(field => field.label === '小計');
    const result = await api(`/api/tables/${table.id}/fields/${total.id}/formula`, {
      method: 'PUT',
      body: { expression: '{qty} / ({price} - 3)', expectedVersion: fresh.version },
    });
    assert.equal(result.status, 400);
    assert.equal(result.body.code, 'formula_recompute_failed');
    assert.deepEqual((await totals()).map(Number), [6.3, 126]);
  });
} finally {
  console.log(steps.join('\n'));
  await browser.close();
}
