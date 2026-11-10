// 子表格：上層格線「▤」欄表頭加加總／筆數、子表格底部合計；刪上層時子表格一起進回收區並一起還原。
// 執行：node e2e/subtable-tools.e2e.mjs http://localhost:5090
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
    await page.screenshot({ path: `${shots}/st-fail-${steps.length}.png` });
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

const panel = () => page.locator('.side-panel').last();
const name = `子表驗收${Date.now().toString().slice(-6)}`;
let parent, child, order;

try {
  await step('準備上層與子表格資料', async () => {
    await page.goto(base);
    parent = (await api('/api/tables', { method: 'POST', body: { name, fields: [
      { fieldKey: 'title', label: '單號', type: 'text', required: true, expectedVersion: 1 },
    ] } })).body;
    child = (await api('/api/tables', { method: 'POST', body: { name: `${name}項目`, fields: [
      { fieldKey: 'parent', label: '所屬', type: 'link', required: true, linkedTableId: parent.id, isDetail: true, expectedVersion: 1 },
      { fieldKey: 'item', label: '品項', type: 'text', required: false, expectedVersion: 1 },
      { fieldKey: 'amount', label: '金額 (NT$)', type: 'number', required: false, numberMode: 'decimal', expectedVersion: 1 },
    ] } })).body;
    order = (await api(`/api/tables/${parent.id}/records`, { method: 'POST', body: { data: { title: 'A-001' } } })).body;
    await api(`/api/tables/${child.id}/records`, { method: 'POST', body: { data: { parent: order.id, item: '螺絲', amount: 40 } } });
    await api(`/api/tables/${child.id}/records`, { method: 'POST', body: { data: { parent: order.id, item: '墊片', amount: 2 } } });
  });

  await step('上層格線的「▤ 子表格」欄：表頭選單加「金額加總」，詳情的子表格底部顯示合計', async () => {
    await page.goto(base);
    await page.getByRole('link', { name, exact: true }).first().click();
    const head = page.locator('.grid-table thead .grid-detail-head', { hasText: `${name}項目` });
    await head.click();
    const menu = page.locator('.grid-detail-menu');
    assert.deepEqual(await menu.locator('b').allInnerTexts(), ['Σ 金額 (NT$)', '筆數']);
    await menu.getByRole('menuitem', { name: /Σ 金額/ }).click();
    await page.locator('.toast', { hasText: '加上「金額加總」' }).waitFor();
    await page.locator('.grid-table thead th', { hasText: '金額加總' }).waitFor();
    await page.locator('.grid-source-bar', { hasText: 'Σ' }).waitFor(); // 示範第一筆的新欄怎麼加出來
    await page.locator('.grid-table tbody tr').first().locator('.grid-detail-open').click();
    const sub = panel().locator('.subtable', { hasText: `${name}項目` });
    await sub.locator('.subtable-total', { hasText: /^42$/ }).waitFor();
    await sub.locator('.grid-total-head', { hasText: '合計（2 筆）' }).waitFor();
    assert.equal(await sub.getByRole('button', { name: 'Σ 加總' }).count(), 0, 'one entry: sums are added from the parent grid');
    await panel().locator('label.form-field', { hasText: '金額加總' }).locator('input[value="42"]').waitFor();
    await page.screenshot({ path: `${shots}/st-01-sum.png` });
    await page.keyboard.press('Escape');
  });

  await step('「▤」選單加筆數，已有的項目標出名稱、不能重複加', async () => {
    await page.locator('.grid-table thead .grid-detail-head', { hasText: `${name}項目` }).click();
    await page.locator('.grid-detail-menu').getByRole('menuitem', { name: /^筆數/ }).click();
    await page.locator('.toast', { hasText: `加上「${name}項目筆數」` }).waitFor();
    const fresh = (await api(`/api/tables/${parent.id}`)).body;
    assert.ok(fresh.fields.some(field => field.label === `${name}項目筆數` && field.rollupSourceFieldId === field.rollupLinkFieldId));
    await page.locator('.grid-table thead .grid-detail-head', { hasText: `${name}項目` }).click();
    const items = page.locator('.grid-detail-menu [role=menuitem]');
    assert.ok(await items.nth(0).isDisabled()); assert.ok(await items.nth(1).isDisabled());
    assert.match(await items.nth(1).innerText(), new RegExp(`已有「${name}項目筆數」`));
    await page.keyboard.press('Escape');
  });

  await step('表單裡不再有「＋ 加子表格」；從表頭「＋ → 子表格…」建立後，打開上層就出現', async () => {
    assert.equal(await panel().getByRole('button', { name: '＋ 加子表格' }).count(), 0);
    await page.keyboard.press('Escape');
    await page.locator('.side-panel').waitFor({ state: 'detached' });
    await page.locator('.grid-addcol button[title="新增欄位"]').click();
    await page.getByRole('menuitem', { name: /子表格/ }).click();
    await panel().getByLabel('子表格名稱').fill(`${name}附件`);
    await panel().getByLabel('第 1 個欄位名稱').fill('檔名');
    await panel().getByRole('button', { name: '建立子表格', exact: true }).click();
    await page.locator('.toast', { hasText: `已建立子表格「${name}附件」` }).waitFor();
    await page.locator('.side-panel').waitFor({ state: 'detached' }).catch(() => {});
    await page.locator('.grid-table tbody tr').first().locator('.grid-open').click();
    await panel().locator('.subtable', { hasText: `${name}附件` }).waitFor();
    await page.screenshot({ path: `${shots}/st-02-added.png` });
  });

  await step('欄位設定寫出加總的是哪張表的哪一欄；欄位清單類型寫「加總」、必填欄為「—」', async () => {
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: '設計', exact: true }).click();
    const row = page.locator('.field-item', { hasText: '金額加總' }).first();
    await row.locator('.field-type', { hasText: '加總' }).waitFor();
    await row.locator('.field-flag', { hasText: '—' }).waitFor();
    await row.getByRole('button', { name: '欄位設定' }).click();
    await panel().getByText(`加總底下「${name}項目」的「金額 (NT$)」`).waitFor();
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: '資料', exact: true }).click();
  });
  await step('刪上層：確認說明子表格一起移走；從回收區還原上層，子表格一起回來', async () => {
    await page.locator('.side-panel').waitFor({ state: 'detached' }).catch(() => {});
    await page.locator('.grid-table tbody tr').first().locator('.grid-delete').click();
    await page.getByText(new RegExp(`底下.*「${name}項目」.*的資料會一起移到回收區`)).waitFor();
    await page.screenshot({ path: `${shots}/st-03-confirm.png` });
    await page.locator('.modal .btn-danger').click();
    await page.getByText('已移到回收區', { exact: true }).first().waitFor();
    const items = (await api(`/api/tables/${child.id}/records`)).body;
    assert.equal(items.totalCount, 0);
    await page.locator('summary[aria-label="資料表選單"]').click();
    await page.locator('.table-actions-menu').getByRole('button', { name: '回收區', exact: true }).click();
    const bin = page.locator('.side-panel');
    await bin.locator('.recycle-restore').first().click();
    await page.locator('.toast', { hasText: '已還原「A-001」' }).waitFor();
    const back = (await api(`/api/tables/${child.id}/records`)).body;
    assert.equal(back.totalCount, 2);
    const restored = (await api(`/api/tables/${parent.id}/records/${order.id}`)).body;
    assert.equal(Number(Object.entries(restored.data).find(([key]) => key !== 'title' && Number(restored.data[key]) === 42)?.[1]), 42);
  });

} finally {
  console.log(steps.join('\n'));
  await browser.close();
}
