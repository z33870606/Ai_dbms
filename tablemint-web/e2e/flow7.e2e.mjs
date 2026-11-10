// 流程七：欄位類型建錯可以改（先試算再確認）、計算欄小數位數、被用到的欄位擋下、409 重新載入。
// 執行：node e2e/flow7.e2e.mjs http://localhost:5090
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { mkdirSync, writeFileSync } from 'node:fs';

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
    await page.screenshot({ path: `${shots}/f7-fail-${steps.length}.png` });
    throw error;
  }
}
async function api(path, method = 'GET', data) {
  const response = await page.request.fetch(base + path, { method, data });
  assert.ok(response.ok(), `${method} ${path}: ${(await response.text()).slice(0, 300)}`);
  return response.status() === 204 ? null : response.json();
}
const tag = Date.now().toString().slice(-6);
const button = name => page.getByRole('button', { name, exact: true });
const panel = () => page.locator('.side-panel').last();
const header = label => page.locator('.grid-table thead th').filter({ hasText: label }).first();
const column = async label => (await page.locator('.grid-table thead th').allInnerTexts()).findIndex(text => text.includes(label));
async function cell(row, label) {
  const index = await column(label);
  return (await page.locator('.grid-table tbody tr').nth(row).locator(':scope > th, :scope > td').nth(index).innerText()).trim();
}
// 等格子顯示預期的值（存檔後格線會重新讀取）。
async function expectCell(rowText, label, expected) {
  let last = '';
  for (let i = 0; i < 40; i++) {
    const row = (await page.locator('.grid-table tbody tr').allInnerTexts()).findIndex(text => text.includes(rowText));
    if (row >= 0) { last = await cell(row, label); if (last === expected) return; }
    await page.waitForTimeout(250);
  }
  assert.equal(last, expected, `${rowText}／${label}`);
}
async function fieldSettings(label) {
  await header(label).hover();
  await header(label).locator('.grid-th-menu').click();
  await page.getByRole('menuitem', { name: '欄位設定' }).click();
  await panel().getByRole('heading', { name: `欄位設定：${label}` }).waitFor();
}
let table;

try {
  await page.goto(base);
  table = await api('/api/tables', 'POST', { name: `進貨${tag}`, fields: [
    { fieldKey: 'name', label: '品名', type: 'text', required: false },
    { fieldKey: 'qty', label: '數量', type: 'text', required: true },
    { fieldKey: 'amount', label: '金額', type: 'number', required: false, numberMode: 'decimal' },
    { fieldKey: 'people', label: '人數', type: 'number', required: false, numberMode: 'integer' },
  ] });
  table = await api(`/api/tables/${table.id}/fields`, 'POST', { fieldKey: 'avg', label: '平均', type: 'formula', required: false, expression: '{amount} / {people}', expectedVersion: table.version });
  for (const data of [{ name: '甲', qty: '1,200', amount: 10, people: 3 }, { name: '乙', qty: ' 3.5 ' }, { name: '丙', qty: '很多' }]) {
    await api(`/api/tables/${table.id}/records`, 'POST', { data });
  }
  await page.goto(`${base}/#table-${table.id}`);
  await page.getByRole('heading', { name: `進貨${tag}` }).waitFor();
  await page.locator('.grid-table tbody tr').nth(2).waitFor();

  await step('文字欄改成數字：先寫出會轉幾筆、清空哪些，確認後整欄換掉', async () => {
    await fieldSettings('數量');
    await panel().getByLabel('欄位類型').selectOption('number');
    await panel().getByText('2 筆可轉成數字；1 筆轉不過去會清空（很多）；這欄改為選填').waitFor();
    await panel().getByRole('button', { name: '改成數字' }).click();
    await panel().waitFor({ state: 'detached' });
    await page.getByText('「數量」已改成數字，清空 1 筆').waitFor();
    const latest = await api(`/api/tables/${table.id}`);
    const qty = latest.fields.find(f => f.label === '數量');
    assert.equal(qty.type, 'number');
    assert.equal(qty.required, false);
    const records = (await api(`/api/tables/${table.id}/records?pageSize=10`)).items;
    assert.deepEqual(records.map(r => r.data.qty ?? null).sort(), [1200, 3.5, null].sort());
    table = latest;
  });

  await step('被計算欄用到的欄位：直接說是哪個計算欄，不能改', async () => {
    await fieldSettings('金額');
    await panel().getByLabel('欄位類型').selectOption('text');
    await panel().getByRole('alert').filter({ hasText: '計算欄「平均」用到這欄，不能改類型。' }).waitFor();
    assert.ok(await panel().getByRole('button', { name: '改成文字' }).isDisabled());
    await panel().getByRole('button', { name: '取消', exact: true }).click();
    assert.equal(await panel().getByLabel('欄位類型').inputValue(), 'number');
    await page.keyboard.press('Escape');
    await panel().waitFor({ state: 'detached' });
  });

  await step('計算列選小數位數，套用後重算並固定顯示兩位', async () => {
    await header('平均').click();
    await page.getByRole('menuitem', { name: '修改算式' }).click();
    await page.getByRole('region', { name: '計算欄' }).waitFor();
    await page.getByLabel('小數位數').selectOption('2');
    await button('套用').click();
    await page.getByText('已更新「平均」，重算').waitFor();
    const latest = await api(`/api/tables/${table.id}`);
    assert.equal(latest.fields.find(f => f.label === '平均').decimals, 2);
    const first = (await api(`/api/tables/${table.id}/records?pageSize=10`)).items.find(r => r.data.name === '甲');
    assert.equal(first.data.avg, 3.33);
    await expectCell('甲', '平均', '3.33');
    table = latest;
  });

  await step('改類型遇到別人先改結構：409 保留選擇，載入最新後重新試算再改', async () => {
    await fieldSettings('品名');
    await panel().getByLabel('欄位類型').selectOption('singleSelect');
    await panel().getByText('會建立 3 個選項：甲、乙、丙').waitFor();
    const latest = await api(`/api/tables/${table.id}`);
    await api(`/api/tables/${table.id}/fields/${latest.fields.find(f => f.label === '人數').id}`, 'PATCH', { label: '人數（人）', expectedVersion: latest.version });
    await panel().getByRole('button', { name: '改成單選' }).click();
    await panel().getByText('這張 Table 剛被其他人修改').waitFor();
    await panel().getByRole('button', { name: '載入最新結構並保留草稿' }).click();
    await panel().getByText('會建立 3 個選項：甲、乙、丙').waitFor();
    assert.equal(await panel().getByLabel('欄位類型').inputValue(), 'singleSelect');
    await panel().getByRole('button', { name: '改成單選' }).click();
    await panel().waitFor({ state: 'detached' });
    const after = await api(`/api/tables/${table.id}`);
    const name = after.fields.find(f => f.label === '品名');
    assert.equal(name.type, 'singleSelect');
    assert.deepEqual(name.options.map(o => o.label), ['甲', '乙', '丙']);
    await expectCell('甲', '品名', '甲');
  });

  await step('重新整理後類型與小數位數都還在', async () => {
    await page.reload();
    await page.getByRole('heading', { name: `進貨${tag}` }).waitFor();
    await page.locator('.grid-table tbody tr').nth(2).waitFor();
    await expectCell('甲', '平均', '3.33');
    await expectCell('甲', '數量', '1200');
  });

  await step('首頁只是資料表清單，整個工作區一鍵匯出', async () => {
    await page.goto(base);
    await page.getByRole('button', { name: '全部匯出 Excel' }).waitFor();
    assert.equal(await page.locator('.home input[type=checkbox]').count(), 0);
  });

  await step('資料表「⋯」→ 匯出 Excel 下載這張表', async () => {
    await page.goto(`${base}/#table-${table.id}`);
    await page.getByRole('heading', { name: `進貨${tag}` }).waitFor();
    await page.getByLabel('資料表選單').click();
    const [download] = await Promise.all([page.waitForEvent('download'), button('匯出 Excel').click()]);
    assert.equal(download.suggestedFilename(), `進貨${tag}.xlsx`);
  });

  await step('「⋯」→ 匯入資料：依名稱對欄位，有問題逐格寫出，不寫入任何一筆', async () => {
    const bad = `${shots}/f7-bad-${tag}.csv`, good = `${shots}/f7-good-${tag}.csv`;
    writeFileSync(bad, ['品名,數量,金額,備註', '甲,5,100,x', '丁,abc,1,y', ''].join('\n'));
    writeFileSync(good, ['品名,數量,金額,備註', '甲,5,100,x', '乙,"1,000",7,y', ''].join('\n'));
    await page.getByLabel('資料表選單').click();
    await button('匯入資料…').click();
    await panel().getByLabel('選擇 Excel 或 CSV 檔').setInputFiles(bad);
    assert.equal(await panel().getByLabel('「備註」放進哪個欄位').evaluate(select => select.selectedOptions[0].textContent.trim()), '不匯入');
    await panel().getByText('第 3 列「品名」：不在選項裡（丁）').waitFor();
    await panel().getByText('第 3 列「數量」：不是數字（abc）').waitFor();
    assert.ok(await panel().getByRole('button', { name: '匯入', exact: true }).isDisabled());
    assert.equal((await api(`/api/tables/${table.id}/records?pageSize=50`)).totalCount, 3);
    await panel().getByLabel('選擇 Excel 或 CSV 檔').setInputFiles(good);
    await panel().getByText('2 筆可以匯入').waitFor();
    await panel().getByRole('button', { name: '匯入 2 筆' }).click();
    await panel().waitFor({ state: 'detached' });
    await page.getByText('已匯入 2 筆').waitFor();
    const records = (await api(`/api/tables/${table.id}/records?pageSize=50`)).items;
    assert.equal(records.length, 5);
    assert.ok(records.some(r => r.data.qty === 1000));
    await page.getByText('共 5 筆').waitFor();
  });

  await step('欄位設定的規則：上下限不符合舊資料會擋下並寫筆數，改好後儲存', async () => {
    await page.reload();
    await page.getByRole('heading', { name: `進貨${tag}` }).waitFor();
    await fieldSettings('金額');
    await panel().getByLabel('最大值').fill('5');
    await panel().getByRole('button', { name: '儲存規則' }).click();
    await panel().getByText('現有資料不符合新的欄位規則，因此沒有套用。（3 筆）').waitFor();
    await panel().getByLabel('最大值').fill('500');
    await panel().getByRole('button', { name: '儲存規則' }).click();
    await page.getByText('「金額」的規則已更新').waitFor();
    const amount = (await api(`/api/tables/${table.id}`)).fields.find(f => f.label === '金額');
    assert.equal(amount.max, 500);
    assert.equal(amount.min, null);
  });

  await step('單選選項可以改名、新增；欄位可以存成常用欄位', async () => {
    await page.keyboard.press('Escape').catch(() => {});
    if (await panel().count()) await panel().waitFor({ state: 'detached' });
    await fieldSettings('品名');
    await panel().getByLabel('第 3 個選項').fill('丙丙');
    await panel().getByLabel('新選項').fill('丁');
    await panel().getByLabel('新選項').press('Enter');
    await panel().getByRole('button', { name: '儲存規則' }).click();
    await page.getByText('「品名」的規則已更新').waitFor();
    const name = (await api(`/api/tables/${table.id}`)).fields.find(f => f.label === '品名');
    assert.deepEqual(name.options.map(o => o.label), ['甲', '乙', '丙丙', '丁']);
    await panel().getByRole('button', { name: '存成常用欄位' }).click();
    await page.getByText('已存成常用欄位「品名」').waitFor();
    assert.ok((await api('/api/field-presets')).some(p => p.label === '品名' && p.options.includes('丁')));
    await page.keyboard.press('Escape');
    await panel().waitFor({ state: 'detached' });
  });

  await step('「＋ → 一般欄位」直接點常用欄位加入', async () => {
    await api('/api/field-presets', 'POST', { label: `電話${tag}`, type: 'text', required: false });
    await page.locator('.grid-addcol button').click();
    await page.getByRole('menuitem', { name: /^一般欄位/ }).click();
    await panel().getByRole('button', { name: `＋ 電話${tag}` }).click();
    assert.equal(await panel().getByLabel('第 1 個欄位名稱').inputValue(), `電話${tag}`);
    assert.ok(await panel().getByRole('button', { name: '＋ 品名' }).isDisabled());
    await panel().getByRole('button', { name: '建立 1 個欄位' }).click();
    await panel().waitFor({ state: 'detached' });
    assert.ok((await api(`/api/tables/${table.id}`)).fields.some(f => f.label === `電話${tag}`));
  });

  await step('搜尋比對所有欄位（數字、單選名稱），合計跟著變', async () => {
    const box = page.getByPlaceholder('搜尋', { exact: true });
    await box.fill('1000');
    await page.getByText('共 1 筆').waitFor();
    await box.fill('丙丙');
    await page.getByText('共 1 筆').waitFor();
    await box.fill('');
    await page.getByText('共 5 筆').waitFor();
  });

  await step('關聯圖：把一張表拖到另一張表，開啟新增連結並先選好對象', async () => {
    const shelf = await api('/api/tables', 'POST', { name: `倉庫${tag}`, fields: [{ fieldKey: 'name', label: '名稱', type: 'text', required: false }] });
    const goods = await api('/api/tables', 'POST', { name: `品項${tag}`, fields: [{ fieldKey: 'name', label: '名稱', type: 'text', required: false }] });
    await page.goto(base);
    await page.locator('.sidebar').getByRole('button', { name: '關聯圖', exact: true }).click();
    const from = page.locator('.rg-chip', { hasText: `品項${tag}` }), to = page.locator('.rg-chip', { hasText: `倉庫${tag}` });
    await page.locator('.rg-isolated').waitFor();
    await page.locator('.rg-isolated').evaluate(details => { details.open = true; });
    await from.scrollIntoViewIfNeeded();
    await from.waitFor();
    const a = await from.boundingBox(), b = await to.boundingBox();
    await page.mouse.move(a.x + a.width / 2, a.y + a.height / 2);
    await page.mouse.down();
    await page.mouse.move(a.x + a.width / 2 + 20, a.y + a.height / 2 + 10, { steps: 3 });
    await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2, { steps: 8 });
    await page.getByText(`放開：「品項${tag}」的每筆選一筆「倉庫${tag}」`).waitFor();
    await page.mouse.up();
    await panel().getByRole('button', { name: '建立連結' }).waitFor();
    assert.equal(await panel().locator('select').first().evaluate(select => select.selectedOptions[0].textContent.trim()), `倉庫${tag}`);
    await panel().getByRole('button', { name: '建立連結' }).click();
    await panel().waitFor({ state: 'detached' });
    const link = (await api(`/api/tables/${goods.id}`)).fields.find(f => f.type === 'link');
    assert.equal(link.linkedTableId, shelf.id);
    await page.locator('.rg-card', { hasText: `品項${tag}` }).waitFor();
  });

  await step('關聯圖：子表格卡片排在上層卡片正下方', async () => {
    const parent = page.locator('.rg-card').filter({ has: page.locator('.rg-card-head b', { hasText: /^訂單主檔$/ }) });
    const child = page.locator('.rg-card').filter({ has: page.locator('.rg-card-head b', { hasText: /^訂單明細$/ }) });
    const p = await parent.boundingBox(), c = await child.boundingBox();
    assert.equal(Math.round(c.x), Math.round(p.x));
    assert.ok(c.y >= p.y + p.height, `${c.y} < ${p.y + p.height}`);
  });

  assert.deepEqual(errors, []);
} finally {
  console.log(steps.join('\n'));
  await browser.close();
}
