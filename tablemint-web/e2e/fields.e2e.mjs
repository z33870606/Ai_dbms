// 工作包 B（批次建欄、關聯精靈、明細表精靈、欄位設定）的瀏覽器驗收。前置條件同 grid.e2e.mjs。
// 執行：node e2e/fields.e2e.mjs http://localhost:5080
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
    await page.screenshot({ path: `${shots}/b-fail-${steps.length}.png` });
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

async function openTable(name) {
  await page.goto(base);
  await page.getByRole('link', { name }).first().click();
  await page.locator('.grid-table').waitFor();
}

const modal = () => page.locator('.side-panel').last();
const stamp = Date.now().toString().slice(-6);
const mainName = `B驗收${stamp}`;
const vendorName = `廠商${stamp}`;
let main;
let vendor;

try {
  await step('準備兩張空白資料表', async () => {
    await page.goto(base);
    vendor = (await api('/api/tables', { method: 'POST', body: { name: vendorName, fields: [
      { fieldKey: 'name', label: '名稱', type: 'text', required: true, expectedVersion: 1 },
      { fieldKey: 'phone', label: '電話', type: 'text', required: false, expectedVersion: 1 },
      { fieldKey: 'city', label: '城市', type: 'text', required: false, expectedVersion: 1 },
    ] } })).body;
    await api(`/api/tables/${vendor.id}/records`, { method: 'POST', body: { data: { name: '甲公司', phone: '02-1234', city: '台北' } } });
    main = (await api('/api/tables', { method: 'POST', body: { name: mainName, fields: [
      { fieldKey: 'title', label: '標題', type: 'text', required: false, expectedVersion: 1 },
    ] } })).body;
    assert.ok(vendor?.id && main?.id);
  });

  await step('後端：批次建欄中途失敗時全部不建立', async () => {
    const before = (await api(`/api/tables/${main.id}`)).body;
    const result = await api(`/api/tables/${main.id}/fields/batch`, { method: 'POST', body: {
      expectedVersion: before.version,
      fields: [
        { fieldKey: 'ok1', label: '先建立的欄', type: 'text', expectedVersion: 0 },
        { fieldKey: 'bad', label: '壞掉的帶入', type: 'lookup', lookupSourceFieldKey: 'missing', lookupTargetFieldId: vendor.fields[0].id, expectedVersion: 0 },
      ],
    } });
    assert.ok(result.status >= 400 && result.status < 500, `status ${result.status}`);
    const after = (await api(`/api/tables/${main.id}`)).body;
    assert.equal(after.fields.length, 1);
    assert.equal(after.version, before.version);
  });

  await step('從表頭「＋」一次新增多個欄位（貼上名稱、調整順序、移除）', async () => {
    await openTable(mainName);
    await page.locator('.grid-addcol button').click();
    await page.getByRole('menuitem', { name: /^其他欄位/ }).click();
    await modal().locator('.draft-paste summary').click();
    await modal().locator('.draft-paste textarea').fill('數量\t單價\n備註\n暫時欄');
    await modal().getByRole('button', { name: '加入這些欄位' }).click();
    assert.equal(await modal().locator('.draft-row').count(), 4);
    await modal().getByLabel('第 1 個欄位類型').selectOption('number');
    await modal().getByLabel('第 2 個欄位類型').selectOption('number');
    await modal().locator('.draft-row').nth(3).getByTitle('移除').click();
    await modal().locator('.draft-row').nth(2).getByTitle('上移').click();
    await modal().getByLabel('第 1 個欄位名稱').fill('標題');
    assert.match(await modal().locator('.draft-problem').first().innerText(), /同名/);
    await modal().getByLabel('第 1 個欄位名稱').fill('數量');
    await page.screenshot({ path: `${shots}/b-01-batch.png` });
    await modal().getByRole('button', { name: /建立 3 個欄位/ }).click();
    await page.locator('.side-panel').waitFor({ state: 'detached' });
    const table = (await api(`/api/tables/${main.id}`)).body;
    assert.deepEqual(table.fields.map(f => f.label), ['標題', '數量', '備註', '單價']);
    assert.deepEqual(table.fields.map(f => f.type), ['text', 'number', 'text', 'number']);
  });

  await step('關聯精靈（一頁）：選表、顯示名稱、帶入欄位與預覽同一頁，一次建立', async () => {
    await page.locator('.grid-addcol button').click();
    await page.getByRole('menuitem', { name: /^其他欄位/ }).click();
    await modal().getByRole('button', { name: '連結其他資料表' }).click();
    await modal().locator('select').first().selectOption({ label: vendorName });
    await modal().getByLabel('欄位名稱').fill('供應商');
    await modal().getByLabel('選擇時顯示').selectOption({ label: '電話' });
    await modal().locator('.choice', { hasText: '城市' }).locator('input').check();
    await modal().locator('tbody td', { hasText: '02-1234' }).waitFor();
    await page.screenshot({ path: `${shots}/b-02-relation-preview.png` });
    await modal().getByRole('button', { name: '建立連結' }).click();
    await page.locator('.side-panel').waitFor({ state: 'detached' });
    const table = (await api(`/api/tables/${main.id}`)).body;
    const link = table.fields.find(f => f.type === 'link');
    const lookup = table.fields.find(f => f.type === 'lookup');
    assert.equal(link.label, '供應商');
    assert.equal(lookup.label, '供應商的城市');
    assert.equal(lookup.lookupSourceFieldId, link.id);
    const target = (await api(`/api/tables/${vendor.id}`)).body;
    assert.equal(target.displayFieldId, vendor.fields.find(f => f.fieldKey === 'phone').id);
  });

  await step('Link 選單改用指定的顯示名稱，帶入欄即時出現', async () => {
    await page.reload();
    await page.locator('.grid-table').waitFor();
    const col = await page.locator('.grid-table thead th').evaluateAll(ths => ths.findIndex(th => th.textContent.includes('供應商') && !th.textContent.includes('城市')));
    await page.locator('.grid-draft td').nth(col - 1).dblclick();
    await page.locator('.grid-link-menu').getByText('02-1234').click();
    await page.keyboard.press('Control+Enter');
    await page.locator('.grid-table tbody tr:not(.grid-draft) td', { hasText: '台北' }).first().waitFor({ timeout: 8000 });
    await page.screenshot({ path: `${shots}/b-03-link-display.png` });
  });

  await step('表頭「⋯」設定：改名稱；順序在設計頁 ↑↓ 調整（欄位設定不再有左右移）', async () => {
    const header = page.locator('.grid-table thead th', { hasText: '備註' });
    await header.hover();
    await header.locator('.grid-th-menu').click(); await page.getByRole('menuitem', { name: /^(欄位設定|修改算式)$/ }).click();
    await modal().locator('input').fill('說明');
    await modal().getByRole('button', { name: '改名稱' }).click();
    await page.locator('.side-panel').waitFor({ state: 'detached' });
    const reopened = page.locator('.grid-table thead th', { hasText: '說明' });
    await reopened.hover();
    await reopened.locator('.grid-th-menu').click(); await page.getByRole('menuitem', { name: /^(欄位設定|修改算式)$/ }).click();
    await modal().locator('form.field-rename').waitFor();
    assert.equal(await modal().getByRole('button', { name: /往左移|往右移/ }).count(), 0);
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: '設計', exact: true }).click();
    await page.getByRole('button', { name: '上移「說明」' }).click();
    await page.locator('.toast', { hasText: '欄位順序已更新' }).waitFor();
    await page.getByRole('button', { name: '資料', exact: true }).click();
    await page.waitForFunction(() => [...document.querySelectorAll('.grid-table thead th')].findIndex(th => th.textContent.includes('說明')) <
      [...document.querySelectorAll('.grid-table thead th')].findIndex(th => th.textContent.includes('數量')));
    const table = (await api(`/api/tables/${main.id}`)).body;
    assert.deepEqual(table.fields.slice(0, 3).map(f => f.label), ['標題', '說明', '數量']);
  });

  await step('子表格：表頭「＋ → 子表格…」建立，打開上層一筆就出現在表單裡', async () => {
    await page.locator('.side-panel').waitFor({ state: 'detached' }).catch(() => {});
    await page.getByRole('navigation', { name: '工作模式' }).getByRole('button', { name: '資料', exact: true }).click();
    await page.locator('.grid-addcol button[title="新增欄位"]').click();
    await page.getByRole('menuitem', { name: /子表格/ }).click();
    await modal().getByLabel('子表格名稱').fill(`${mainName}明細`);
    await modal().getByLabel('第 1 個欄位名稱').fill('項目');
    await modal().getByRole('button', { name: '建立子表格', exact: true }).click();
    await page.locator('.toast', { hasText: `已建立子表格「${mainName}明細」` }).waitFor();
    await page.locator('.side-panel').waitFor({ state: 'detached' }).catch(() => {});
    await page.locator('.grid-table tbody tr:not(.grid-draft)').first().locator('.grid-open').click();
    const tables = (await api('/api/tables')).body;
    const child = tables.find(t => t.name === `${mainName}明細`);
    assert.ok(child, 'detail table created');
    assert.equal(child.fields[0].type, 'link');
    assert.equal(child.fields[0].linkedTableId, main.id);
    await modal().getByRole('heading', { name: new RegExp(`^${mainName}明細`) }).waitFor();
    await modal().locator('.link-badge', { hasText: '02-1234' }).waitFor({ timeout: 8000 });
    await page.screenshot({ path: `${shots}/b-04-detail.png` });
  });

  await step('重新整理後欄位與設定仍在', async () => {
    await page.goto(base);
    await page.getByRole('link', { name: mainName }).first().click();
    await page.locator('.grid-table').waitFor();
    const headers = await page.locator('.grid-table thead th').allInnerTexts();
    for (const label of ['說明', '數量', '單價', '供應商', '供應商的城市']) {
      assert.ok(headers.some(text => text.includes(label)), `missing ${label}`);
    }
  });
} finally {
  console.log(steps.join('\n'));
  await browser.close();
}
