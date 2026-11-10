// 流程五：數字怎麼來的（點格子看來源、底部合計列）、連結欄顯示名稱、檢視、分組統計與儀表板。
// 執行：node e2e/flow5.e2e.mjs http://localhost:5090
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
    await page.screenshot({ path: `${shots}/f5-fail-${steps.length}.png` });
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

const tag = Date.now().toString().slice(-6);
const name = `流程五${tag}`;
const bar = () => page.locator('.grid-source-bar:not(.empty)');
const foot = () => page.locator('.grid-foot');
const cell = (row, label) => page.locator('.grid-table tbody tr').nth(row).locator('td').nth(columnIndex[label]);
const columnIndex = {};
async function indexColumns() {
  const headers = await page.locator('.grid-table thead th').allInnerTexts();
  headers.forEach((text, index) => { columnIndex[text.replace(/[*⋯▾▸]/g, '').trim()] = index - 1; });
}
let customers, orders, lines;

try {
  await step('準備資料：客戶、訂單（60 筆，超過一頁）與子表格', async () => {
    await page.goto(base);
    customers = (await api('/api/tables', { method: 'POST', body: { name: `${name}客戶`, fields: [
      { fieldKey: 'name', label: '姓名', type: 'text', required: true, expectedVersion: 1 },
      { fieldKey: 'phone', label: '電話', type: 'text', required: false, expectedVersion: 1 },
    ] } })).body;
    const alice = (await api(`/api/tables/${customers.id}/records`, { method: 'POST', body: { data: { name: '王小明', phone: '0911' } } })).body;
    orders = (await api('/api/tables', { method: 'POST', body: { name: `${name}訂單`, fields: [
      { fieldKey: 'title', label: '單號', type: 'text', required: true, expectedVersion: 1 },
      { fieldKey: 'qty', label: '數量', type: 'number', required: false, numberMode: 'integer', expectedVersion: 1 },
      { fieldKey: 'price', label: '單價', type: 'number', required: false, numberMode: 'decimal', expectedVersion: 1 },
    ] } })).body;
    orders = (await api(`/api/tables/${orders.id}/fields/batch`, { method: 'POST', body: { expectedVersion: orders.version, fields: [
      { fieldKey: 'customer', label: '客戶', type: 'link', required: false, linkedTableId: customers.id, expectedVersion: 0 },
      { fieldKey: 'phone', label: '客戶的電話', type: 'lookup', required: false, lookupSourceFieldKey: 'customer', lookupTargetFieldId: customers.fields.find(f => f.fieldKey === 'phone').id, expectedVersion: 0 },
    ] } })).body;
    orders = (await api(`/api/tables/${orders.id}/fields`, { method: 'POST', body: { fieldKey: 'total', label: '金額', type: 'formula', required: false, expression: '{qty} * {price}', expectedVersion: orders.version } })).body;
    lines = (await api('/api/tables', { method: 'POST', body: { name: `${name}明細`, fields: [
      { fieldKey: 'order', label: '所屬', type: 'link', required: true, linkedTableId: orders.id, isDetail: true, expectedVersion: 1 },
      { fieldKey: 'fee', label: '運費', type: 'number', required: false, numberMode: 'integer', expectedVersion: 1 },
    ] } })).body;
    orders = (await api(`/api/tables/${orders.id}`)).body;
    orders = (await api(`/api/tables/${orders.id}/fields`, { method: 'POST', body: { fieldKey: 'fees', label: '運費加總', type: 'formula', required: false,
      rollupLinkFieldId: lines.fields.find(f => f.fieldKey === 'order').id, rollupSourceFieldId: lines.fields.find(f => f.fieldKey === 'fee').id, expectedVersion: orders.version } })).body;
    for (let i = 1; i <= 60; i++) {
      const created = await api(`/api/tables/${orders.id}/records`, { method: 'POST', body: { data: { title: `A${String(i).padStart(3, '0')}`, qty: i, price: 2, ...(i === 1 ? { customer: alice.id } : {}) } } });
      assert.equal(created.status, 201, JSON.stringify(created.body));
      if (i === 1) {
        await api(`/api/tables/${lines.id}/records`, { method: 'POST', body: { data: { order: created.body.id, fee: 30 } } });
        await api(`/api/tables/${lines.id}/records`, { method: 'POST', body: { data: { order: created.body.id, fee: 20 } } });
      }
    }
  });

  await step('底部合計是全部 60 筆的合計，不只目前這一頁', async () => {
    await page.goto(`${base}/#table-${orders.id}`);
    await page.locator('.grid-table tbody tr').first().waitFor();
    await indexColumns();
    await page.locator('.grid-total-head', { hasText: '合計' }).waitFor();
    const totals = await foot().locator('td').allInnerTexts();
    assert.equal(totals[columnIndex['數量']].trim(), '1830');
    assert.equal(totals[columnIndex['單價']].trim(), '120');
    assert.equal(totals[columnIndex['金額']].trim(), '3660');
    assert.equal(totals[columnIndex['運費加總']].trim(), '50');
    assert.equal(totals[columnIndex['單號']].trim(), '');
    assert.equal(await page.locator('.grid-table tbody tr').count(), 51); // 50 筆＋新增列
  });

  await step('點計算格：上方寫出算式與這一筆的代入，用到的欄位表頭標亮', async () => {
    assert.equal(await bar().count(), 0);
    await cell(2, '金額').click();
    await bar().waitFor();
    assert.match(await bar().innerText(), /金額\s*=\s*\[數量\] × \[單價\]\s*3 × 2 = 6/);
    const refs = await page.locator('.grid-table thead th.src-ref').allInnerTexts();
    assert.deepEqual(refs.map(text => text.replace(/[*⋯]/g, '').trim()), ['數量', '單價']);
    assert.equal((await page.locator('.grid-table thead th.src-target').innerText()).replace('⋯', '').trim(), '金額');
    await page.screenshot({ path: `${shots}/f5-source-formula.png` });
  });

  await step('方向鍵移到一般欄：來源列消失；移到帶入欄：寫出從哪個連結帶入', async () => {
    await page.keyboard.press('ArrowLeft');
    await page.keyboard.press('ArrowLeft');
    await bar().waitFor({ state: 'detached' });
    await cell(0, '客戶的電話').click();
    await bar().waitFor();
    assert.match(await bar().innerText(), /客戶的電話\s*=\s*「客戶」的電話/);
    assert.deepEqual((await page.locator('.grid-table thead th.src-ref').allInnerTexts()).map(t => t.replace(/[*⋯▾▸]/g, '').trim()), ['客戶']);
  });

  await step('點加總格：寫出子表格與欄位，點子表格名稱打開這一筆', async () => {
    await cell(0, '運費加總').click();
    await page.waitForFunction(() => /運費加總\s*=\s*Σ\s*流程五\d+明細的運費/.test(document.querySelector('.grid-source-bar:not(.empty)')?.innerText || ''));
    await bar().getByRole('button', { name: `${name}明細` }).click();
    await page.locator('.side-panel').last().getByText('A001').first().waitFor();
    await page.keyboard.press('Escape');
    await page.locator('.side-panel').waitFor({ state: 'detached' }).catch(() => {});
  });

  await step('點表頭的計算欄也能看算式；修改算式開啟計算列', async () => {
    await page.locator('.grid-table thead th').nth(columnIndex['金額'] + 1).locator('.grid-th-label').click();
    assert.match(await bar().innerText(), /\[數量\] × \[單價\]/);
    assert.doesNotMatch(await bar().innerText(), /=\s*\d+$/);
    await bar().getByRole('button', { name: '修改算式' }).click();
    await page.locator('section.grid-formula-bar[aria-label="計算欄"]').waitFor();
    assert.equal(await bar().count(), 0);
    await page.locator('section.grid-formula-bar[aria-label="計算欄"]').getByRole('button', { name: '取消' }).click();
  });

  await step('點底部合計：寫出加總範圍；搜尋後合計跟著變成符合條件的筆數', async () => {
    await foot().locator('.grid-total').nth(1).click();
    assert.match(await bar().innerText(), /單價合計\s*=\s*全部 60 筆「單價」相加/);
    await page.getByPlaceholder('搜尋', { exact: true }).fill('A00');
    await page.waitForFunction(() => document.querySelectorAll('.grid-table tbody tr').length === 10);
    await page.waitForFunction(index => document.querySelectorAll('.grid-foot td')[index]?.innerText.trim() === '45', columnIndex['數量']);
    await foot().locator('.grid-total').first().click();
    assert.match(await bar().innerText(), /數量合計\s*=\s*符合條件的 9 筆「數量」相加/);
    await page.getByPlaceholder('搜尋', { exact: true }).fill('');
    await page.waitForFunction(index => document.querySelectorAll('.grid-foot td')[index]?.innerText.trim() === '1830', columnIndex['數量']);
  });

  await step('在格線改數量：該列金額與底部合計一起更新', async () => {
    await cell(0, '數量').click();
    await page.keyboard.type('11');
    await page.keyboard.press('Enter');
    await page.waitForFunction(index => document.querySelectorAll('.grid-foot td')[index]?.innerText.trim() === '1840', columnIndex['數量']);
    await page.waitForFunction(index => document.querySelectorAll('.grid-foot td')[index]?.innerText.trim() === '3680', columnIndex['金額']);
  });

  await step('表頭選單：由大到小排序，表頭出現 ▼，提示列可清除', async () => {
    await page.locator('.grid-table thead th').nth(columnIndex['數量'] + 1).locator('.grid-th-menu').click();
    await page.getByRole('menuitem', { name: '由大到小排序' }).click();
    await page.waitForFunction(index => document.querySelector('.grid-table tbody tr td:nth-child(' + (index + 2) + ')')?.innerText.trim() === '60', columnIndex['數量']);
    assert.equal((await page.locator('.grid-th-sort').innerText()).trim(), '▼');
    await page.locator('.view-changed').getByText('已套用條件').waitFor();
    await page.locator('.view-changed').getByRole('button', { name: '清除條件' }).click();
    await page.locator('.view-changed').waitFor({ state: 'detached' });
    await page.waitForFunction(index => document.querySelector('.grid-table tbody tr td:nth-child(' + (index + 2) + ')')?.innerText.trim() === '11', columnIndex['數量']);
  });

  await step('篩選連結欄用搜尋選取資料（不用輸入 Id），存成檢視後所有人可選', async () => {
    await page.locator('.grid-table thead th').nth(columnIndex['客戶'] + 1).locator('.grid-th-menu').click();
    await page.getByRole('menuitem', { name: '篩選這欄…' }).click();
    const panel = page.getByRole('dialog', { name: '篩選與排序' });
    await panel.locator('.link-menu').getByRole('button', { name: '王小明' }).click();
    await page.waitForFunction(() => document.querySelectorAll('.grid-table tbody tr').length === 2);
    assert.equal((await page.locator('.view-count').innerText()).trim(), '1');
    assert.equal(await panel.getByText('Id').count(), 0);
    await panel.getByRole('button', { name: '存成檢視' }).click();
    await panel.getByLabel('檢視名稱').fill('王小明的訂單');
    await panel.getByRole('button', { name: '儲存', exact: true }).click();
    await page.waitForFunction(() => { const s = document.querySelector('select[aria-label="檢視"]'); return s && s.options[s.selectedIndex]?.text === '王小明的訂單'; });
    await panel.getByRole('button', { name: '刪除檢視' }).waitFor();
    await page.keyboard.press('Escape');
    await page.getByLabel('檢視', { exact: true }).selectOption('');
    await page.waitForFunction(() => document.querySelectorAll('.grid-table tbody tr').length === 51);
  });

  await step('顯示欄位：取消勾選即隱藏；在 ⠿ 上按上下鍵調整順序，重新整理後保留', async () => {
    await page.getByRole('button', { name: /^篩選與排序/ }).click();
    const panel = page.getByRole('dialog', { name: '篩選與排序' });
    await panel.locator('.view-columns').getByRole('checkbox', { name: '單價' }).uncheck();
    await page.waitForFunction(() => ![...document.querySelectorAll('.grid-table thead th')].some(th => th.innerText.includes('單價')));
    const amountAt = index => page.waitForFunction(at => [...document.querySelectorAll('.grid-table thead th')].map(th => th.innerText.replace(/[*⋯▾▸▲▼]/g, '').trim()).indexOf('金額') === at, index);
    await panel.getByRole('button', { name: '移動「金額」' }).focus();
    await page.keyboard.press('ArrowUp');
    await amountAt(4);
    await page.keyboard.press('ArrowUp');
    await amountAt(3);
    assert.equal(await page.locator('.view-changed').count(), 0); // 全部資料的個人欄位不算「改了條件」
    await page.reload();
    await page.locator('.grid-table tbody tr').first().waitFor();
    const headers = (await page.locator('.grid-table thead th').allInnerTexts()).map(t => t.replace(/[*⋯▾▸▲▼]/g, '').trim());
    assert.equal(headers[3], '金額');
    assert.ok(!headers.includes('單價'));
    await page.getByRole('button', { name: /^篩選與排序/ }).click();
    await panel.locator('.view-columns').getByRole('checkbox', { name: '單價' }).check();
    await page.keyboard.press('Escape');
    await indexColumns();
  });

  await step('沒有分析分頁；表頭「分組統計…」依連結欄分組顯示名稱，加到儀表板後直接保存並可查看', async () => {
    assert.equal(await page.getByRole('navigation', { name: '工作模式' }).getByRole('button', { name: '分析', exact: true }).count(), 0);
    await page.locator('.grid-table thead th').nth(columnIndex['客戶'] + 1).locator('.grid-th-menu').click();
    await page.getByRole('menuitem', { name: '分組統計…' }).click();
    const panel = page.getByRole('dialog', { name: '分組統計' });
    assert.equal(await panel.getByLabel('分組欄位').inputValue(), orders.fields.find(f => f.fieldKey === 'customer').id);
    await panel.getByLabel('合計欄位').selectOption({ label: '金額' });
    await page.locator('.report-results').getByText('王小明').waitFor();
    assert.equal(await page.getByRole('button', { name: '更新報表' }).count(), 0);
    assert.equal(await page.locator('.report-results').getByText(/[0-9a-f]{8}-/).count(), 0);
    await page.getByRole('button', { name: '加到儀表板' }).click();
    await page.getByRole('button', { name: '查看', exact: true }).click();
    await page.locator('.dash-card').filter({ hasText: '各客戶的金額合計' }).filter({ hasText: `${name}訂單` }).getByText('王小明').waitFor();
  });

  await step('儀表板：新增卡片直接保存、往前移、移除，重新整理後仍在', async () => {
    const before = (await api('/api/dashboards')).body;
    const board = before.find(d => d.widgets.some(w => w.tableId === orders.id));
    await page.getByRole('button', { name: '＋ 新增卡片' }).click();
    const editor = page.getByRole('dialog', { name: '新增卡片' });
    await editor.getByLabel('資料表').selectOption({ label: `${name}訂單` });
    await editor.getByLabel('計算方式').selectOption('sum');
    await editor.getByLabel('數值欄位').selectOption({ label: '金額' });
    await editor.getByLabel('標題').fill(`${name}金額`);
    await editor.locator('.dash-kpi strong').waitFor();
    await editor.getByRole('button', { name: '加到儀表板' }).click();
    await editor.waitFor({ state: 'detached' });
    await page.locator('.dash-card').filter({ hasText: `${name}金額` }).getByText('3,680').waitFor();
    await page.getByRole('button', { name: `將「${name}金額」往前移` }).click();
    await page.waitForFunction(title => { const t = [...document.querySelectorAll('.dash-card h3')].map(h => h.innerText); return t.indexOf(title) === t.length - 2; }, `${name}金額`);
    await page.reload();
    await page.locator('.dash-card').filter({ hasText: `${name}金額` }).waitFor();
    const saved = (await api(`/api/dashboards/${board.id}`)).body;
    assert.equal(saved.widgets.at(-2).title, `${name}金額`);
    await page.getByRole('button', { name: `移除「${name}金額」` }).click();
    await page.locator('.modal').getByRole('button', { name: '移除', exact: true }).click();
    await page.locator('.dash-card').filter({ hasText: `${name}金額` }).waitFor({ state: 'detached' });
    assert.ok(!(await api(`/api/dashboards/${board.id}`)).body.widgets.some(w => w.title === `${name}金額`));
    await page.screenshot({ path: `${shots}/f5-dashboard.png` });
  });

  await step('點表頭名稱也打開欄位選單；工具列「分組統計」直接打開分組面板', async () => {
    await page.goto(`${base}/#table-${orders.id}`);
    await page.locator('.grid-table tbody tr').first().waitFor();
    await page.locator('.grid-table thead th').filter({ has: page.locator('.grid-th-label', { hasText: /^單號$/ }) }).locator('.grid-th-label').click();
    await page.getByRole('menuitem', { name: '由小到大排序' }).waitFor();
    await page.keyboard.press('Escape');
    await page.locator('.grid-column-menu').waitFor({ state: 'detached' });
    await page.getByRole('button', { name: '分組統計', exact: true }).click();
    const panel = page.getByRole('dialog', { name: '分組統計' });
    assert.equal(await panel.getByLabel('分組欄位').inputValue(), orders.fields.find(f => f.fieldKey === 'customer').id);
    await panel.locator('.report-results').getByText('王小明').waitFor();
    await page.getByRole('button', { name: '關閉分組統計' }).click();
  });

  await step('首頁不再重複放儀表板與關聯圖；側欄仍可進入', async () => {
    await page.goto(base);
    await page.locator('.home').waitFor();
    assert.equal(await page.locator('.home').getByRole('button', { name: '儀表板', exact: true }).count(), 0);
    assert.equal(await page.locator('.home').getByRole('button', { name: '關聯圖', exact: true }).count(), 0);
    assert.ok(await page.getByRole('button', { name: '儀表板', exact: true }).count() >= 1);
  });

  console.log(steps.join('\n'));
  console.log(`flow5 e2e passed (${steps.length} steps)`);
} catch (error) {
  console.log(steps.join('\n'));
  console.error(error);
  process.exitCode = 1;
} finally {
  await browser.close();
}
