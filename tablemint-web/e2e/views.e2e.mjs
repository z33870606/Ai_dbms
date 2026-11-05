import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const browser = await chromium.launch({ channel: process.env.E2E_BROWSER || 'msedge', headless: true });
const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
const base = process.argv[2] || 'http://localhost:5080';
async function api(path, method = 'GET', data) {
  const response = await page.request.fetch(base + path, { method, data });
  assert.ok(response.ok(), await response.text()); return response.json();
}
try {
  const table = await api('/api/tables', 'POST', { name: `D2驗收${Date.now()}`, fields: [
    { fieldKey: 'title', label: '名稱', type: 'text' }, { fieldKey: 'value', label: '數值', type: 'number', numberMode: 'integer' },
  ] });
  await api(`/api/tables/${table.id}/records/batch`, 'POST', { operations: Array.from({ length: 65 }, (_, i) => ({ data: { title: `項目${i + 1}`, value: i + 1 } })) });
  await page.goto(base);
  await page.getByRole('link', { name: table.name, exact: true }).click();
  await page.getByRole('button', { name: '檢視設定', exact: true }).click();
  await page.getByRole('button', { name: '新增篩選條件' }).click();
  await page.getByLabel('篩選欄位', { exact: true }).selectOption(table.fields[1].id);
  await page.getByLabel('比較方式').selectOption('gte'); await page.getByLabel('篩選值').fill('10');
  await page.getByRole('button', { name: '新增排序', exact: true }).click();
  await page.getByLabel('排序欄位').selectOption(table.fields[1].id);
  await page.getByLabel('排序方向').selectOption('desc');
  await page.getByLabel('檢視名稱').fill('高數值');
  await page.getByRole('button', { name: '儲存共用檢視' }).click();
  await page.getByRole('dialog').getByText('共用檢視已儲存', { exact: true }).waitFor();
  await page.getByRole('button', { name: '關閉檢視設定' }).click();
  await page.getByText('共 56 筆', { exact: true }).waitFor();
  assert.match(await page.locator('.grid-table tbody tr').first().innerText(), /65/);
  await page.getByRole('button', { name: '下一頁', exact: true }).click();
  await page.waitForFunction(() => document.querySelector('.grid-table tbody tr')?.textContent.includes('項目15'));
  console.log('PASS filter and numeric sort apply before paging (56 matches, page 2 begins 15)');
  await page.reload();
  await page.getByLabel('共用檢視', { exact: true }).selectOption({ label: '高數值' });
  await page.getByText('共 56 筆', { exact: true }).waitFor();
  assert.match(await page.locator('.grid-table tbody tr').first().innerText(), /65/);
  console.log('PASS saved workspace view restores after refresh');
  await page.getByRole('button', { name: '分析', exact: true }).click();
  await page.getByLabel('報表加總欄位').selectOption(table.fields[1].id);
  await page.waitForFunction(() => document.querySelector('.report-total')?.textContent.includes('2100'));
  await page.getByLabel('報表分組欄位').selectOption(table.fields[0].id);
  await page.waitForFunction(() => document.querySelectorAll('.report-panel tbody tr').length === 56);
  console.log('PASS reports aggregate all 56 rows and sum 2100, with group bars');
  await page.getByRole('button', { name: '檢視設定', exact: true }).click();
  await page.getByRole('button', { name: '新增條件格式' }).click();
  await page.getByLabel('醒目門檻').fill('70');
  await page.getByRole('button', { name: '儲存共用檢視' }).click();
  await page.getByRole('dialog').getByText('共用檢視已儲存', { exact: true }).waitFor();
  await page.locator('.condition-highlight').first().waitFor({ state: 'attached' });
  console.log('PASS saved conditional format highlights numeric cells');
  await page.getByLabel('篩選值').fill('1000');
  await page.getByRole('button', { name: '套用條件', exact: true }).click();
  await page.waitForFunction(() => document.querySelector('.report-total')?.textContent.includes('0'));
  await page.getByText('沒有符合條件的資料。', { exact: true }).waitFor();
  console.log('PASS empty results');
} finally { await browser.close(); }
