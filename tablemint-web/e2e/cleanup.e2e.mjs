// 流程一～四整理：子表格用格線直接改、側欄縮排與上層導覽、建欄面板只剩兩種、欄位設定管理帶入、建表不再有計算／連結。
// 執行：node e2e/cleanup.e2e.mjs http://localhost:5090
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
    await page.screenshot({ path: `${shots}/cu-fail-${steps.length}.png` });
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
const tag = Date.now().toString().slice(-6);
const name = `整理${tag}`;
let customers, parent, child, order;

try {
  await step('準備資料：客戶、上層與子表格', async () => {
    await page.goto(base);
    customers = (await api('/api/tables', { method: 'POST', body: { name: `${name}客戶`, fields: [
      { fieldKey: 'name', label: '姓名', type: 'text', required: true, expectedVersion: 1 },
      { fieldKey: 'phone', label: '電話', type: 'text', required: false, expectedVersion: 1 },
      { fieldKey: 'city', label: '縣市', type: 'text', required: false, expectedVersion: 1 },
    ] } })).body;
    parent = (await api('/api/tables', { method: 'POST', body: { name, fields: [
      { fieldKey: 'title', label: '單號', type: 'text', required: true, expectedVersion: 1 },
    ] } })).body;
    parent = (await api(`/api/tables/${parent.id}/fields/batch`, { method: 'POST', body: { expectedVersion: parent.version, fields: [
      { fieldKey: 'customer', label: '客戶', type: 'link', required: false, linkedTableId: customers.id, expectedVersion: 0 },
      { fieldKey: 'phone', label: '客戶的電話', type: 'lookup', required: false, lookupSourceFieldKey: 'customer', lookupTargetFieldId: customers.fields.find(f => f.fieldKey === 'phone').id, expectedVersion: 0 },
    ] } })).body;
    child = (await api('/api/tables', { method: 'POST', body: { name: `${name}項目`, fields: [
      { fieldKey: 'parent', label: '所屬', type: 'link', required: true, linkedTableId: parent.id, isDetail: true, expectedVersion: 1 },
      { fieldKey: 'item', label: '品項', type: 'text', required: true, expectedVersion: 1 },
      { fieldKey: 'amount', label: '金額', type: 'number', required: false, numberMode: 'decimal', expectedVersion: 1 },
    ] } })).body;
    const amount = child.fields.find(f => f.fieldKey === 'amount');
    const link = child.fields.find(f => f.fieldKey === 'parent');
    await api(`/api/tables/${parent.id}/fields`, { method: 'POST', body: { fieldKey: 'total', label: '金額加總', type: 'formula', required: false, rollupLinkFieldId: link.id, rollupSourceFieldId: amount.id, expectedVersion: parent.version } });
    const ann = (await api(`/api/tables/${customers.id}/records`, { method: 'POST', body: { data: { name: '安安', phone: '0911', city: '台北' } } })).body;
    order = (await api(`/api/tables/${parent.id}/records`, { method: 'POST', body: { data: { title: 'A-001', customer: ann.id } } })).body;
    await api(`/api/tables/${child.id}/records`, { method: 'POST', body: { data: { parent: order.id, item: '螺絲', amount: 40 } } });
    await api(`/api/tables/${child.id}/records`, { method: 'POST', body: { data: { parent: order.id, item: '墊片', amount: 2 } } });
  });

  await step('側欄：子表格縮排在上層正下方；子表格頁首可點回上層', async () => {
    await page.goto(base);
    const links = page.locator('.table-list .table-link');
    await links.filter({ hasText: new RegExp(`^${name}$`) }).first().waitFor();
    const names = await links.allInnerTexts();
    const at = names.indexOf(name);
    assert.ok(at >= 0, '找不到上層');
    assert.equal(names[at + 1], `${name}項目`);
    assert.ok(await links.nth(at + 1).evaluate(el => el.classList.contains('is-child')));
    assert.equal(await page.getByRole('navigation', { name: '資料表清單' }).count(), 1);
    await links.nth(at + 1).click();
    await page.locator('.topbar h1', { hasText: `${name}項目` }).waitFor();
    assert.equal(await page.locator('.topbar .eyebrow').count(), 0);
    await page.screenshot({ path: `${shots}/cu-01-sidebar.png` });
    await page.locator('.topbar-parent', { hasText: name }).click();
    await page.locator('.topbar h1', { hasText: new RegExp(`^${name}$`) }).waitFor();
    assert.equal(await page.locator('.topbar-parent').count(), 0);
  });

  await step('設計頁欄位清單寫出連到誰、從哪帶入；帶入欄不再標「自動計算」', async () => {
    await page.getByRole('button', { name: '設計', exact: true }).click();
    const list = page.locator('.field-list');
    await list.locator('.field-item', { hasText: '客戶的電話' }).locator('.field-type', { hasText: '從「客戶」帶入' }).waitFor();
    await list.locator('.field-item').filter({ has: page.locator('.field-name', { hasText: /^客戶$/ }) }).locator('.field-type', { hasText: `連到「${name}客戶」` }).waitFor();
    assert.equal(await list.locator('.field-flag', { hasText: '自動計算' }).count(), 0);
    await page.goto(`${base}/#table-${child.id}`);
    await page.getByRole('button', { name: '設計', exact: true }).click();
    await page.locator('.field-item', { hasText: '所屬' }).locator('.field-type', { hasText: `上層「${name}」` }).waitFor();
  });

  await step('連結欄的欄位設定：寫出連到哪、改名稱同一行、沒有左右移、可補勾自動帶入', async () => {
    await page.goto(`${base}/#table-${parent.id}`);
    const header = page.locator('.grid-table thead th').filter({ has: page.locator('.grid-th-label', { hasText: /^客戶$/ }) });
    await header.hover();
    await header.locator('.grid-th-menu').click(); await page.getByRole('menuitem', { name: /^(欄位設定|修改算式)$/ }).click();
    const dialog = page.locator('.side-panel, [role=dialog]').last();
    await dialog.locator('.field-relation', { hasText: `連到${name}客戶` }).waitFor();
    assert.equal(await dialog.getByRole('button', { name: /往左移|往右移/ }).count(), 0);
    const rename = dialog.locator('form.field-rename');
    const [input, button] = await Promise.all([rename.locator('input').boundingBox(), rename.getByRole('button', { name: '改名稱' }).boundingBox()]);
    assert.ok(Math.abs((input.y + input.height / 2) - (button.y + button.height / 2)) <= 2, '改名稱沒有垂直置中');
    assert.ok(button.height <= input.height + 2, '改名稱折成兩行');
    const existing = dialog.locator('.choice', { hasText: '電話' }).locator('input');
    assert.ok(await existing.isChecked() && await existing.isDisabled(), '已帶入的欄位應已勾選且不能取消');
    await page.screenshot({ path: `${shots}/cu-02-link-settings.png` });
    await dialog.locator('.choice', { hasText: '縣市' }).locator('input').check();
    await dialog.getByRole('button', { name: '加入 1 個帶入欄位' }).click();
    await page.locator('.toast', { hasText: '客戶的縣市' }).waitFor();
    const fresh = (await api(`/api/tables/${parent.id}`)).body;
    assert.ok(fresh.fields.some(f => f.label === '客戶的縣市' && f.type === 'lookup'));
    await page.locator('.grid-table tbody tr').first().locator('td', { hasText: '台北' }).waitFor();
  });

  await step('建欄面板只有一般欄位與連結；已有資料時必填要填舊資料預設值', async () => {
    await page.locator('.grid-addcol button').click();
    await page.getByRole('menuitem', { name: /^一般欄位/ }).click();
    const dialog = page.locator('.side-panel, [role=dialog]').last();
    await dialog.locator('.schema-modes .tab-button').first().waitFor();
    const tabs = await dialog.locator('.schema-modes .tab-button').allInnerTexts();
    assert.deepEqual(tabs, ['一般欄位', '連結其他資料表']);
    await dialog.getByLabel('第 1 個欄位名稱').fill('優先度');
    await dialog.getByLabel('第 1 個欄位類型').selectOption('number');
    await dialog.locator('.draft-row').first().getByLabel('必填').check();
    await dialog.locator('.draft-row').nth(1).locator('button[title="移除"]').click();
    await dialog.getByRole('button', { name: '建立 1 個欄位' }).click();
    await dialog.locator('.draft-problem', { hasText: '已有資料，必填要填預設值' }).waitFor();
    await dialog.getByLabel('第 1 個欄位的預設值').fill('3');
    await dialog.getByRole('button', { name: '建立 1 個欄位' }).click();
    await page.locator('.toast', { hasText: '優先度' }).waitFor();
    const records = (await api(`/api/tables/${parent.id}/records?page=1&pageSize=5`)).body.items;
    const key = (await api(`/api/tables/${parent.id}`)).body.fields.find(f => f.label === '優先度').fieldKey;
    assert.equal(records[0].data[key], 3);
  });

  await step('詳情裡的子表格是格線：直接改格子、Esc 只取消那一格、合計跟著變', async () => {
    await page.goto(`${base}/#table-${parent.id}`);
    await page.locator('.grid-table tbody tr').first().locator('.grid-open').click();
    const sub = panel().locator('.subtable', { hasText: `${name}項目` });
    const grid = sub.locator('[role=grid]');
    await grid.locator('tbody tr', { hasText: '螺絲' }).waitFor();
    assert.equal(await sub.getByRole('button', { name: '編輯', exact: true }).count(), 0);
    assert.equal(await sub.getByRole('button', { name: '＋ 新增' }).count(), 0);
    const amountCell = grid.locator('tbody tr', { hasText: '螺絲' }).locator('td').nth(1);
    await amountCell.dblclick();
    await sub.locator('.grid-editor input').fill('999');
    await page.keyboard.press('Escape');
    await sub.locator('.grid-editor').waitFor({ state: 'detached' });
    assert.equal(await panel().count(), 1, 'Esc 不應關閉詳情');
    await amountCell.dblclick();
    await sub.locator('.grid-editor input').fill('50');
    await page.keyboard.press('Enter');
    await sub.locator('.subtable-total', { hasText: /^52$/ }).waitFor();
    await page.screenshot({ path: `${shots}/cu-03-subtable-edit.png` });
  });

  await step('子表格最下面一列直接新增；必填沒填會提示', async () => {
    const sub = panel().locator('.subtable', { hasText: `${name}項目` });
    const draft = sub.locator('tr.grid-draft');
    await draft.locator('td').nth(1).dblclick();
    await sub.locator('.grid-editor input').fill('8');
    await page.keyboard.press('Enter');
    await sub.getByRole('button', { name: '建立這一列' }).click();
    await sub.locator('.grid-draft-bar', { hasText: '還沒填：品項' }).waitFor();
    await draft.locator('td').nth(0).dblclick();
    await sub.locator('.grid-editor input').fill('彈簧');
    await page.keyboard.press('Enter');
    await sub.getByRole('button', { name: '建立這一列' }).click();
    await sub.locator('[role=grid] tbody tr', { hasText: '彈簧' }).waitFor();
    await sub.locator('.subtable-total', { hasText: /^60$/ }).waitFor();
    await sub.locator('.subtable-count', { hasText: '3' }).waitFor();
    const rows = (await api(`/api/tables/${child.id}/records?page=1&pageSize=10`)).body.items;
    assert.ok(rows.some(row => row.data.item === '彈簧' && row.data.parent === order.id));
  });

  await step('子表格 × 刪除一列，合計更新；⤢ 開那一列的詳情', async () => {
    const sub = panel().locator('.subtable', { hasText: `${name}項目` });
    await sub.locator('[role=grid] tbody tr', { hasText: '墊片' }).locator('.grid-delete').click();
    await page.locator('.modal').getByRole('button', { name: '確認' }).click();
    await sub.locator('.subtable-total', { hasText: /^58$/ }).waitFor();
    await sub.locator('[role=grid] tbody tr', { hasText: '彈簧' }).locator('.grid-open').click();
    await panel().getByText(`${name}項目 › 彈簧`).waitFor();
    await page.screenshot({ path: `${shots}/cu-04-child-detail.png` });
  });

  await step('新上層還沒存檔時，子表格仍可暫存，儲存時一起建立', async () => {
    await page.goto(`${base}/#table-${parent.id}`);
    await page.reload();
    await page.getByRole('button', { name: '＋ 用表單新增' }).click();
    await panel().locator('label.form-field', { hasText: '單號' }).locator('input').fill('A-002');
    const prio = panel().locator('label.form-field', { hasText: '優先度' }).locator('input');
    if (await prio.count()) await prio.fill('1');
    const sub = panel().locator('.subtable', { hasText: `${name}項目` });
    await sub.getByRole('button', { name: '＋ 新增' }).click();
    await sub.locator('.subtable-editor label', { hasText: '品項' }).locator('input').fill('鉚釘');
    await sub.locator('.subtable-editor').getByRole('button', { name: '加入這一列' }).click();
    await panel().getByRole('button', { name: '儲存資料' }).click();
    await panel().getByText('資料已儲存').waitFor();
    // 存檔後子表格換成格線，暫存的那一列已建立。
    await panel().locator('.subtable [role=grid] tbody tr', { hasText: '鉚釘' }).waitFor();
    const rows = (await api(`/api/tables/${child.id}/records?page=1&pageSize=20`)).body.items;
    assert.ok(rows.some(row => row.data.item === '鉚釘'));
  });

  await step('代表一筆資料：在資料表選單設定（不在個別欄位裡），換得回來', async () => {
    await page.keyboard.press('Escape');
    await page.goto(`${base}/#table-${customers.id}`);
    const openDisplay = async () => {
      await page.getByLabel('資料表選單').click();
      await page.getByRole('button', { name: '代表一筆資料的欄位…' }).click();
      return panel().getByLabel(/選單和格子顯示/);
    };
    const phone = customers.fields.find(f => f.fieldKey === 'phone').id;
    const nameField = customers.fields.find(f => f.fieldKey === 'name').id;
    let select = await openDisplay();
    assert.equal(await select.inputValue(), nameField, '預設應是第一個文字欄');
    await page.screenshot({ path: `${shots}/cu-05-display-select.png` });
    await select.selectOption(phone);
    await page.locator('.toast', { hasText: '會顯示「電話」' }).waitFor();
    assert.equal((await api(`/api/tables/${customers.id}`)).body.displayFieldId, phone);
    select = await openDisplay();
    await select.selectOption(nameField);
    await page.locator('.toast', { hasText: '會顯示「姓名」' }).waitFor();
    assert.equal((await api(`/api/tables/${customers.id}`)).body.displayFieldId, nameField);
    // 欄位設定裡不再有這個選項；帶入欄的設定寫出從哪個連結欄帶入。
    const header = page.locator('.grid-table thead th').filter({ has: page.locator('.grid-th-label', { hasText: /^電話$/ }) });
    await header.locator('.grid-th-menu').click(); await page.getByRole('menuitem', { name: '欄位設定' }).click();
    assert.equal(await panel().getByLabel(/代表一筆資料/).count(), 0);
    await page.keyboard.press('Escape');
  });

  await step('表頭「＋」→ 子表格：建好縮排在上層下面', async () => {
    await page.goto(`${base}/#table-${parent.id}`);
    await page.locator('.grid-addcol button').click();
    await page.getByRole('menuitem', { name: /^子表格/ }).click();
    const dialog = panel();
    await dialog.getByRole('heading', { name: '建立子表格' }).waitFor();
    await dialog.getByPlaceholder('例如：訂單明細、聯絡人').fill(`${name}付款`);
    await dialog.getByLabel('第 1 個欄位名稱').fill('金額');
    await dialog.getByLabel('第 1 個欄位類型').selectOption('number');
    await dialog.getByRole('button', { name: '建立子表格', exact: true }).click();
    await page.locator('.toast', { hasText: `已建立子表格「${name}付款」` }).waitFor();
    const names = await page.locator('.table-list .table-link').allInnerTexts();
    const at = names.indexOf(name);
    assert.ok(names.slice(at + 1, at + 3).includes(`${name}付款`), '新子表格應縮排在上層下面');
    const tables = (await api('/api/tables')).body;
    const payments = tables.find(t => t.name === `${name}付款`);
    const amount = payments.fields.find(f => f.label === '金額');
    const link = payments.fields.find(f => f.isDetail);
    const pay = (await api(`/api/tables/${payments.id}/records`, { method: 'POST', body: { data: { [link.fieldKey]: order.id, [amount.fieldKey]: 20 } } }));
    assert.equal(pay.status, 201);
  });

  await step('計算欄：點子表格的 Σ 直接建加總；算式裡點 Σ 放入加總欄或先補一欄', async () => {
    await page.goto(`${base}/#table-${parent.id}`);
    await page.reload();
    await page.locator('.grid-addcol button').click();
    await page.getByRole('menuitem', { name: /^計算欄/ }).click();
    const bar = page.locator('.grid-formula-bar');
    const sums = label => bar.locator('.gfb-sums', { hasText: `子表格「${label}」` });
    await sums(`${name}項目`).getByRole('button', { name: 'Σ 金額' }).waitFor();
    await bar.getByLabel('計算欄名稱').fill('已付金額');
    await sums(`${name}付款`).getByRole('button', { name: 'Σ 金額' }).click();
    await bar.locator('.gfb-rollup', { hasText: `Σ ${name}付款的金額` }).waitFor();
    await page.screenshot({ path: `${shots}/cu-06-calc-rollup.png` });
    await bar.getByRole('button', { name: '建立', exact: true }).click();
    await page.locator('.toast', { hasText: '已新增計算欄「已付金額」' }).waitFor();

    await page.locator('.grid-addcol button').click();
    await page.getByRole('menuitem', { name: /^計算欄/ }).click();
    await bar.getByLabel('計算欄名稱').fill('未付');
    await sums(`${name}項目`).getByRole('button', { name: 'Σ 金額' }).click();
    await bar.getByRole('button', { name: '減' }).click();
    await sums(`${name}付款`).getByRole('button', { name: 'Σ 金額' }).click();
    assert.equal((await bar.getByLabel('算式').inputValue()).replace(/\s+/g, ''), '[金額加總]-[已付金額]');
    await bar.getByRole('button', { name: '建立', exact: true }).click();
    await page.locator('.toast', { hasText: '已新增計算欄「未付」' }).waitFor();

    await page.locator('.grid-addcol button').click();
    await page.getByRole('menuitem', { name: /^計算欄/ }).click();
    await bar.getByLabel('計算欄名稱').fill('平均');
    await sums(`${name}項目`).getByRole('button', { name: 'Σ 金額' }).click();
    await bar.getByRole('button', { name: '除' }).click();
    await sums(`${name}項目`).getByRole('button', { name: '筆數' }).click();
    await page.locator('.toast', { hasText: `已加上「${name}項目筆數」欄` }).waitFor();
    await bar.getByLabel('算式').evaluate(el => el.value).then(value => assert.match(value, new RegExp(`\\[${name}項目筆數\\]$`)));
    await bar.getByRole('button', { name: '建立', exact: true }).click();
    await page.locator('.toast', { hasText: '已新增計算欄「平均」' }).waitFor();

    const fresh = (await api(`/api/tables/${parent.id}`)).body;
    const key = label => fresh.fields.find(f => f.label === label).fieldKey;
    const record = (await api(`/api/tables/${parent.id}/records/${order.id}`)).body;
    assert.equal(record.data[key('已付金額')], 20);
    assert.equal(record.data[key('未付')], 38);
    assert.equal(record.data[key('平均')], 29);
    const row = page.locator('.grid-table tbody tr', { hasText: 'A-001' });
    await row.locator('td', { hasText: /^38$/ }).waitFor();
  });

  await step('建表面板：類型只有文字、數字、日期、單選', async () => {
    await page.keyboard.press('Escape');
    await page.goto(base);
    await page.getByRole('button', { name: '建立與範本' }).first().click();
    const options = await page.locator('.field-builder-row select').first().locator('option').allInnerTexts();
    assert.deepEqual(options, ['文字', '數字', '日期', '單選']);
  });

  console.log(steps.join('\n'));
  console.log(`cleanup e2e passed (${steps.length} steps)`);
} catch (error) {
  console.log(steps.join('\n'));
  console.error(error);
  process.exitCode = 1;
} finally {
  await browser.close();
}
