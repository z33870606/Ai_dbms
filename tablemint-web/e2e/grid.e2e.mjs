// 試算表格線的瀏覽器驗收。需要：
//   1. API 以關閉登入、套用 migration、帶範例資料的方式啟動（見 PROGRESS.md「手動驗收」）。
//   2. PLAYWRIGHT_CORE 指向已安裝的 playwright-core 目錄；瀏覽器使用本機 Edge。
// 執行：node e2e/grid.e2e.mjs http://localhost:5080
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
    await page.screenshot({ path: `${shots}/fail-${steps.length}.png` });
    throw error;
  }
}

async function openTable(name) {
  await page.goto(base);
  await page.getByRole('link', { name }).first().click();
  await page.locator('.grid-table').waitFor();
}

function cell(row, col) {
  return page.locator('.grid-table tbody tr').nth(row).locator('td').nth(col);
}

async function api(path, options = {}) {
  return page.evaluate(async ([url, init]) => {
    const response = await fetch(url, {
      ...init,
      headers: init.body ? { 'Content-Type': 'application/json' } : {},
    });
    return { status: response.status, body: await response.json().catch(() => null) };
  }, [path, options]);
}

const stamp = Date.now().toString().slice(-6);
try {
  await step('客戶名單顯示為格線，表頭與列號固定', async () => {
    await openTable('客戶名單');
    assert.ok(await page.locator('.grid-table thead th').count() >= 4);
    await page.screenshot({ path: `${shots}/01-grid.png` });
  });

  await step('單擊只選取、不開整筆視窗', async () => {
    await cell(0, 0).click();
    await page.waitForTimeout(400);
    assert.equal(await page.locator('.modal').count(), 0);
    assert.ok(await cell(0, 0).evaluate(node => node.classList.contains('is-selected')));
  });

  const newName = `格線測試${stamp}`;
  await step('Enter 編輯、Tab 儲存後移到下一格', async () => {
    await page.keyboard.press('Enter');
    const input = cell(0, 0).locator('input');
    await input.fill(newName);
    await input.press('Tab');
    await page.locator('.grid-table td.is-saved, .grid-table td.is-selected').first().waitFor();
    await page.waitForFunction(() => !document.querySelector('.grid-table td.is-saving'));
    assert.ok(await cell(0, 1).evaluate(node => node.classList.contains('is-selected')));
    assert.equal((await cell(0, 0).innerText()).replace('✓', '').trim(), newName);
  });

  await step('重新整理後值仍保留', async () => {
    await openTable('客戶名單');
    assert.equal((await cell(0, 0).innerText()).trim(), newName);
  });

  await step('Esc 取消編輯不送出', async () => {
    await cell(0, 0).dblclick();
    await cell(0, 0).locator('input').fill('不該存');
    await cell(0, 0).locator('input').press('Escape');
    assert.equal((await cell(0, 0).innerText()).trim(), newName);
  });

  await step('型別錯誤時保留輸入並顯示訊息', async () => {
    await cell(0, 0).dblclick();
    await cell(0, 0).locator('input').fill('');
    await cell(0, 0).locator('input').press('Enter');
    await page.locator('.grid-editor-error').waitFor();
    await page.keyboard.press('Escape');
  });

  await step('單選用下拉選單編輯', async () => {
    const headers = await page.locator('.grid-table thead th').allInnerTexts();
    const col = headers.findIndex(text => text.includes('性別')) - 1;
    assert.ok(col >= 0, '找不到性別欄');
    await cell(1, col).dblclick();
    await cell(1, col).locator('select').selectOption({ label: '女' });
    await page.waitForFunction(() => !document.querySelector('.grid-table td.is-saving'));
    assert.ok((await cell(1, col).innerText()).includes('女'));
  });

  await step('409 衝突保留輸入，可重新載入並套用', async () => {
    const list = await api('/api/tables');
    const customers = list.body.find(table => table.name === '客戶名單');
    const records = await api(`/api/tables/${customers.id}/records?page=1&pageSize=1&sortBy=createdAt&sortDirection=ascending`);
    const first = records.body.items[0];
    const outside = await api(`/api/tables/${customers.id}/records/${first.id}`, {
      method: 'PATCH',
      body: JSON.stringify({ data: { city: `外部${stamp}` }, expectedVersion: first.version }),
    });
    assert.equal(outside.status, 200);
    await cell(0, 0).dblclick();
    await cell(0, 0).locator('input').fill(`${newName}-衝突`);
    await cell(0, 0).locator('input').press('Enter');
    await page.locator('.grid-issue.conflict').waitFor();
    assert.ok((await cell(0, 0).innerText()).includes('衝突'));
    await page.screenshot({ path: `${shots}/02-conflict.png` });
    await page.getByRole('button', { name: '載入最新版本並重新套用我的輸入' }).click();
    await page.waitForFunction(() => !document.querySelector('.grid-issue'));
    const after = await api(`/api/tables/${customers.id}/records/${first.id}`);
    assert.equal(after.body.data.name, `${newName}-衝突`);
    assert.equal(after.body.data.city, `外部${stamp}`);
  });

  await step('底部草稿列：必填未完成不建立，補齊後建立', async () => {
    const before = await page.locator('.grid-table tbody tr').count();
    const draft = page.locator('.grid-table tr.grid-draft td');
    await draft.nth(0).dblclick();
    await draft.nth(0).locator('input').fill(`草稿${stamp}`);
    await draft.nth(0).locator('input').press('Enter');
    await page.getByRole('button', { name: '建立這一列' }).click();
    await page.locator('.grid-draft-bar .text-danger').waitFor();
    await draft.nth(1).dblclick();
    await draft.nth(1).locator('input').fill('0900000000');
    await draft.nth(1).locator('input').press('Enter');
    await page.getByRole('button', { name: '建立這一列' }).click();
    await page.waitForFunction(count => document.querySelectorAll('.grid-table tbody tr').length > count, before);
  });

  await step('從 Excel 貼上兩列：預覽、後端檢查、整批寫入', async () => {
    const rows = await page.locator('.grid-table tbody tr:not(.grid-draft)').count();
    await page.locator('.grid-table tr.grid-draft td').nth(0).click();
    await page.evaluate(text => {
      const data = new DataTransfer();
      data.setData('text/plain', text);
      document.querySelector('.grid-scroll').dispatchEvent(new ClipboardEvent('paste', { clipboardData: data, bubbles: true }));
    }, `貼上甲${stamp}\t0911000001\n貼上乙${stamp}\t0911000002\n`);
    await page.locator('.paste-grid').waitFor();
    await page.screenshot({ path: `${shots}/03-paste-preview.png` });
    await page.getByRole('button', { name: '確認貼上' }).click();
    await page.waitForFunction(count => document.querySelectorAll('.grid-table tbody tr:not(.grid-draft)').length >= count + 2, rows);
  });

  await step('貼上錯誤型別時預覽阻擋寫入', async () => {
    const headers = await page.locator('.grid-table thead th').allInnerTexts();
    const col = headers.findIndex(text => text.includes('性別')) - 1;
    await cell(0, col).click();
    await page.evaluate(() => {
      const data = new DataTransfer();
      data.setData('text/plain', '不存在的選項');
      document.querySelector('.grid-scroll').dispatchEvent(new ClipboardEvent('paste', { clipboardData: data, bubbles: true }));
    });
    await page.locator('.paste-grid td.has-error').waitFor();
    assert.ok(await page.getByRole('button', { name: '確認貼上' }).isDisabled());
    await page.getByRole('button', { name: '取消' }).click();
  });

  await step('拖曳調整欄寬並在重新整理後保留', async () => {
    const handle = page.locator('.grid-table thead th .grid-resize').first();
    const box = await handle.boundingBox();
    await page.mouse.move(box.x + 2, box.y + 10);
    await page.mouse.down();
    await page.mouse.move(box.x + 140, box.y + 10, { steps: 5 });
    await page.mouse.up();
    const width = await page.locator('.grid-table thead th').nth(1).evaluate(node => node.getBoundingClientRect().width);
    await openTable('客戶名單');
    const after = await page.locator('.grid-table thead th').nth(1).evaluate(node => node.getBoundingClientRect().width);
    assert.ok(Math.abs(after - width) < 4, `重新整理後欄寬 ${after} 與 ${width} 不同`);
  });

  await step('Link 格子搜尋並選取目標資料', async () => {
    await openTable('訂單主檔');
    const headers = await page.locator('.grid-table thead th').allInnerTexts();
    const col = headers.findIndex(text => text.replace(/^[▾▸]\s*/, '').startsWith('客戶') && !text.includes('姓名') && !text.includes('電話')) - 1; // 連結欄表頭前有收放按鈕
    assert.ok(col >= 0, '找不到客戶欄');
    await cell(0, col).click();
    await page.keyboard.press('Enter');
    await page.locator('.grid-link-menu button').first().waitFor();
    await page.screenshot({ path: `${shots}/04-link-editor.png` });
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('Enter');
    await page.waitForFunction(() => !document.querySelector('.grid-table td.is-saving'));
    assert.equal(await page.locator('.grid-issue').count(), 0);
    assert.equal(await page.locator('.modal').count(), 0);
    await cell(0, col).locator('.grid-link-open').click();
    await page.locator('.side-panel .record-fields').waitFor();
    await page.keyboard.press('Escape');
  });

  await step('Lookup 與公式欄唯讀', async () => {
    await openTable('訂單明細');
    const formulaCol = await page.locator('.grid-table thead th.is-computed').count();
    assert.ok(formulaCol >= 2);
    const computed = page.locator('.grid-table tbody tr').first().locator('td.is-computed').first();
    await computed.dblclick();
    assert.equal(await computed.locator('input').count(), 0);
    await page.locator('.toast').waitFor();
  });
} finally {
  console.log(steps.join('\n'));
  await browser.close();
}
