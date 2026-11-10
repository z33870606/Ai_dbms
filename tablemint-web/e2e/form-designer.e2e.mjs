// 表單設計器第一批：條件顯示、群組（收合）、預設值；保存、刷新、實際新增、隱藏必填、值保留、409、窄畫面。
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { mkdirSync } from 'node:fs';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const base = process.argv[2] || 'http://localhost:5080';
const browser = await chromium.launch({ channel: process.env.E2E_BROWSER || 'msedge', headless: true });
const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
const shots = process.env.E2E_SHOTS || 'e2e-shots'; mkdirSync(shots, { recursive: true });
const errors = []; page.on('pageerror', error => errors.push(error.message));
async function api(path, method = 'GET', data, status = 200) {
  const response = await page.request.fetch(base + path, { method, data });
  assert.equal(response.status(), status, `${method} ${path}: ${await response.text()}`); return response.json();
}
const card = name => page.locator('.layout-card').filter({ has: page.locator('strong', { hasText: new RegExp(`^${name}$`) }) });
const groupCard = name => page.locator('.layout-card.heading').filter({ has: page.getByRole('button', { name: `${name}設定`, exact: true }) });
const preview = page.locator('.layout-preview');
const previewField = name => preview.locator('label.form-field').filter({ hasText: name });
const detail = () => page.locator('.record-detail-entry:visible');
const field = name => detail().locator('label.form-field').filter({ hasText: name });
const taipeiToday = new Date(Date.now() + 8 * 3600 * 1000).toISOString().slice(0, 10);
async function moveUp(locator, times) { for (let i = 0; i < times; i++) await locator.getByRole('button', { name: '往上移' }).click(); }
// 表單設定在資料詳情裡：打開表單 →「調整版面」。
async function openDesigner() {
  if (await page.locator('.side-panel').count()) await page.getByRole('button', { name: '關閉資料詳情' }).click();
  await page.getByRole('button', { name: '資料', exact: true }).click();
  await page.getByRole('button', { name: '＋ 用表單新增', exact: true }).click();
  await page.getByRole('button', { name: '調整版面', exact: true }).click();
}

try {
  const stamp = Date.now();
  const table = await api('/api/tables', 'POST', { name: `表單設計${stamp}`, fields: [
    { fieldKey: 'kind', label: '類型', type: 'singleSelect', options: [{ value: 'standard', label: '一般保養', isActive: true }, { value: 'repair', label: '維修', isActive: true }] },
    { fieldKey: 'part', label: '零件', type: 'text', required: true },
    { fieldKey: 'cost', label: '費用', type: 'number', numberMode: 'integer', required: true },
    { fieldKey: 'note', label: '備註', type: 'text' },
    { fieldKey: 'visit', label: '到場日', type: 'date' },
    { fieldKey: 'qty', label: '數量', type: 'number', numberMode: 'integer' },
  ] }, 201);
  await page.goto(`${base}/#table-${table.id}`);
  await openDesigner();

  // 群組：維修資訊（類型＝維修才顯示、預設收合）放在零件前；其他放在備註前。
  await page.getByRole('button', { name: '新增群組', exact: true }).click();
  await page.locator('.layout-card.heading input').last().fill('維修資訊');
  await moveUp(groupCard('維修資訊'), 5);
  await page.getByRole('button', { name: '新增群組', exact: true }).click();
  await page.locator('.layout-card.heading input').last().fill('其他');
  await moveUp(groupCard('其他'), 3);
  assert.deepEqual(await page.locator('.layout-card').evaluateAll(cards => cards.map(c => c.querySelector('strong')?.textContent || c.querySelector('input').value)),
    ['類型', '維修資訊', '零件', '費用', '其他', '備註', '到場日', '數量']);

  const settings = groupCard('維修資訊').getByRole('button', { name: '維修資訊設定' });
  await settings.focus(); await page.keyboard.press('Enter');
  assert.equal(await settings.getAttribute('aria-expanded'), 'true');
  await groupCard('維修資訊').getByLabel('何時顯示').selectOption({ label: '當「類型」…' });
  await groupCard('維修資訊').getByLabel('條件的值').selectOption('repair');
  await groupCard('維修資訊').getByLabel('打開表單時先收合這個群組').check();
  await card('費用').getByRole('button', { name: '費用設定' }).click();
  // 條件只能選排在前面的欄位：費用之前有類型、零件。
  assert.deepEqual(await card('費用').getByLabel('何時顯示').locator('option').allTextContents(), ['一律顯示', '當「類型」…', '當「零件」…']);
  await card('費用').getByLabel('何時顯示').selectOption({ label: '當「零件」…' });
  await card('費用').getByLabel('條件', { exact: true }).selectOption('filled');
  await card('類型').getByRole('button', { name: '類型設定' }).click();
  await card('類型').getByLabel('新增時預設').selectOption('standard');
  await card('到場日').getByRole('button', { name: '到場日設定' }).click();
  await card('到場日').getByLabel('新增時預設').selectOption('today');
  await card('數量').getByRole('button', { name: '數量設定' }).click();
  await card('數量').getByLabel('新增時預設').fill('1');
  assert.match(await groupCard('維修資訊').innerText(), /顯示條件：類型 等於「維修」[\s\S]*預設收合/);
  assert.match(await card('費用').innerText(), /顯示條件：零件 有填/);
  assert.match(await card('類型').innerText(), /預設：一般保養/);
  console.log('PASS groups, conditions (only earlier fields), defaults and summaries via keyboard and mouse');

  // 順序錯誤：把類型移到群組後面，條件失效，不能儲存並就近說明。
  await card('類型').getByRole('button', { name: '往下移' }).click();
  await groupCard('維修資訊').getByText('條件欄位「類型」必須排在這個項目前面').waitFor();
  assert.ok(await page.getByRole('button', { name: '儲存表單設定' }).isDisabled());
  await card('類型').getByRole('button', { name: '往上移' }).click();
  assert.ok(await page.getByRole('button', { name: '儲存表單設定' }).isEnabled());
  console.log('PASS order problem blocks save with a nearby message');

  // 即時預覽可試填：預設一般保養，維修群組隱藏；改維修後群組出現但收合；展開後費用要等零件有填才出現。
  assert.equal(await previewField('類型').locator('select').inputValue(), 'standard');
  assert.equal(await previewField('到場日').locator('input').inputValue(), taipeiToday);
  assert.equal(await previewField('零件').count(), 0);
  await previewField('類型').locator('select').selectOption('repair');
  const previewToggle = preview.getByRole('button', { name: '維修資訊' });
  assert.equal(await previewToggle.getAttribute('aria-expanded'), 'false');
  assert.equal(await previewField('零件').count(), 0);
  await previewToggle.click();
  await previewField('零件').waitFor();
  assert.equal(await previewField('費用').count(), 0);
  await previewField('零件').locator('input').fill('馬達');
  await previewField('費用').waitFor();
  console.log('PASS live preview applies defaults, conditions and collapsed groups');

  await page.getByRole('button', { name: '儲存表單設定' }).click();
  await page.getByText('表單設定已儲存。', { exact: true }).waitFor();
  await page.reload();
  await openDesigner();
  assert.match(await groupCard('維修資訊').innerText(), /顯示條件：類型 等於「維修」[\s\S]*預設收合/);
  assert.match(await card('到場日').innerText(), /預設：今天/);
  assert.match(await card('數量').innerText(), /預設：1/);
  const stored = await api(`/api/tables/${table.id}`);
  assert.deepEqual(stored.fields, table.fields);
  console.log('PASS save, reload persistence, field definitions untouched');

  // 實際新增：預設值帶入、隱藏的必填不擋。
  await page.getByRole('button', { name: '關閉資料詳情' }).click(); await page.locator('.side-panel').waitFor({ state: 'detached' });
  await page.getByRole('button', { name: '資料', exact: true }).click();
  await page.getByRole('button', { name: '＋ 用表單新增', exact: true }).click();
  await field('類型').waitFor();
  assert.equal(await field('類型').locator('select').inputValue(), 'standard');
  assert.equal(await field('數量').locator('input').inputValue(), '1');
  assert.equal(await field('零件').count(), 0);
  await field('備註').locator('input').fill('一般保養單');
  await detail().getByRole('button', { name: '儲存資料', exact: true }).click();
  await page.locator('.side-panel').waitFor({ state: 'detached' }).catch(() => {});
  let rows = (await api(`/api/tables/${table.id}/records?page=1&pageSize=50`)).items;
  const standard = rows.find(r => r.data.note === '一般保養單');
  assert.ok(standard, '一般保養單 saved');
  assert.deepEqual([standard.data.kind, standard.data.visit, standard.data.qty, standard.data.part], ['standard', taipeiToday, 1, undefined]);
  console.log('PASS new record uses defaults and hidden required fields do not block');

  // 維修：群組收合時按儲存，自動展開並提示缺零件；填了零件後費用出現且必填。
  if (await page.locator('.side-panel').count()) await page.getByRole('button', { name: '關閉資料詳情' }).click();
  await page.getByRole('button', { name: '＋ 用表單新增', exact: true }).click();
  await field('類型').locator('select').selectOption('repair');
  await detail().getByRole('button', { name: '儲存資料', exact: true }).click();
  await page.locator('.toast').filter({ hasText: '請填寫：零件' }).waitFor();
  await field('零件').locator('input').fill('壓縮機');
  await field('費用').waitFor();
  assert.equal(await field('費用').locator('input').getAttribute('required'), '');
  await field('費用').locator('input').fill('1200');
  await field('備註').locator('input').fill('維修單');
  await detail().getByRole('button', { name: '儲存資料', exact: true }).click();
  await page.waitForFunction(async ([path]) => (await (await fetch(path)).json()).items.some(r => r.data.note === '維修單'), [`/api/tables/${table.id}/records?page=1&pageSize=50`]);
  rows = (await api(`/api/tables/${table.id}/records?page=1&pageSize=50`)).items;
  const repair = rows.find(r => r.data.note === '維修單');
  assert.deepEqual([repair.data.kind, repair.data.part, repair.data.cost], ['repair', '壓縮機', 1200]);
  console.log('PASS collapsed group with missing required field expands with a message; chained condition shows required field');

  // 改回一般保養：零件、費用隱藏但值保留。
  if (await page.locator('.side-panel').count()) await page.getByRole('button', { name: '關閉資料詳情' }).click();
  await page.goto(`${base}/#table-${table.id}`);
  await page.locator('.grid-table tbody tr').filter({ hasText: '維修單' }).locator('.grid-open').click();
  await field('類型').locator('select').selectOption('standard');
  assert.equal(await field('零件').count(), 0);
  await detail().getByRole('button', { name: '儲存變更', exact: true }).click();
  await page.waitForFunction(async ([path]) => (await (await fetch(path)).json()).data.kind === 'standard', [`/api/tables/${table.id}/records/${repair.id}`]);
  const switched = await api(`/api/tables/${table.id}/records/${repair.id}`);
  assert.deepEqual([switched.data.part, switched.data.cost], ['壓縮機', 1200]);
  console.log('PASS switching condition keeps hidden values');

  // 格線／API 新增也套用預設；明確送 null 不套用。
  const viaApi = await api(`/api/tables/${table.id}/records`, 'POST', { data: { note: 'api', qty: null } }, 201);
  assert.deepEqual([viaApi.data.kind, viaApi.data.visit, viaApi.data.qty], ['standard', taipeiToday, null]);
  await api(`/api/tables/${table.id}/records`, 'POST', { data: { kind: 'repair' } }, 422);
  // 後端驗證不靠前端：條件來源排在後面直接拒絕。
  const latest = await api(`/api/tables/${table.id}`);
  await api(`/api/tables/${table.id}/form-layout`, 'PUT', { expectedVersion: latest.version, items: [
    { fieldId: latest.fields[1].id, width: 1, visibleWhen: { fieldId: latest.fields[0].id, operator: 'equals', value: 'repair' } },
    { fieldId: latest.fields[0].id, width: 1 },
  ] }, 400);
  console.log('PASS API create applies defaults, visible required enforced, server rejects invalid layout');

  // 格線新增列：只填備註，隱藏的必填不算缺漏，建立後帶入預設值；選維修就要求零件。
  if (await page.locator('.side-panel').count()) await page.getByRole('button', { name: '關閉資料詳情' }).click();
  await page.goto(`${base}/#table-${table.id}`);
  const draftCells = page.locator('.grid-table tr.grid-draft td');
  await draftCells.nth(3).dblclick();
  await draftCells.nth(3).locator('input').fill('格線新增');
  await draftCells.nth(3).locator('input').press('Enter');
  await page.getByText('按 ✓ 或 Ctrl+Enter 建立').waitFor();
  await page.getByRole('button', { name: '建立這一列' }).click();
  await page.locator('.grid-table tbody tr:not(.grid-draft)').filter({ hasText: '格線新增' }).waitFor();
  const gridRow = (await api(`/api/tables/${table.id}/records?page=1&pageSize=50`)).items.find(r => r.data.note === '格線新增');
  assert.deepEqual([gridRow.data.kind, gridRow.data.visit, gridRow.data.qty], ['standard', taipeiToday, 1]);
  await draftCells.nth(0).dblclick();
  await draftCells.nth(0).locator('select').selectOption('repair');
  await page.locator('.grid-draft-bar').getByText('還沒填：零件').waitFor();
  await page.getByRole('button', { name: '清除草稿' }).click();
  console.log('PASS grid draft row follows hidden-required and default rules');

  // 409：別人先改了表設定，草稿保留，明確放棄才載入最新。
  if (await page.locator('.side-panel').count()) await page.getByRole('button', { name: '關閉資料詳情' }).click();
  await openDesigner();
  await api(`/api/tables/${table.id}`, 'PATCH', { name: `${table.name}改`, expectedVersion: latest.version });
  await groupCard('其他').locator('input').fill('其他資訊');
  await page.getByRole('button', { name: '儲存表單設定' }).click();
  await page.getByText(/你的草稿仍保留/).waitFor();
  assert.equal(await page.locator('.layout-card.heading input').last().inputValue(), '其他資訊');
  await page.getByRole('button', { name: '放棄草稿並載入最新設定' }).click();
  await page.getByText('已載入最新表單設定。', { exact: true }).waitFor();
  assert.equal(await page.locator('.layout-card.heading input').last().inputValue(), '其他');
  console.log('PASS 409 keeps draft until explicit reload');

  await page.screenshot({ path: `${shots}/form-designer.png`, fullPage: true });
  await page.setViewportSize({ width: 390, height: 844 });
  await card('費用').getByRole('button', { name: '費用設定' }).click();
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1), 'no horizontal overflow at 390px');
  await page.screenshot({ path: `${shots}/form-designer-390.png`, fullPage: true });
  console.log('PASS 390px without horizontal overflow');
  assert.deepEqual(errors, []);
} finally { await browser.close(); }
