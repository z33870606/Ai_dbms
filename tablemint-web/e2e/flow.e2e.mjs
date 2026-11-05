import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { mkdirSync } from 'node:fs';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const base = process.argv[2] || 'http://localhost:5080';
const browser = await chromium.launch({ channel: process.env.E2E_BROWSER || 'msedge', headless: true });
const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
const errors = []; page.on('pageerror', e => errors.push(e.message));
const shots = process.env.E2E_SHOTS; if (shots) mkdirSync(shots, { recursive: true });
async function api(path, method = 'GET', data) { const r = await page.request.fetch(base + path, { method, data }); assert.ok(r.ok(), await r.text()); return r.json(); }
const button = name => page.getByRole('button', { name, exact: true });
const card = name => page.locator('.flow-rule').filter({ has: page.locator('.flow-rule-name', { hasText: new RegExp(`^${name}$`) }) });
try {
  const table = await api('/api/tables', 'POST', { name: `流程圖驗收${Date.now()}`, fields: [
    { fieldKey: 'status', label: '狀態', type: 'singleSelect', options: [{ value: 'todo', label: '待處理', isActive: true }, { value: 'done', label: '已完成', isActive: true }] },
    { fieldKey: 'amount', label: '金額', type: 'number' },
    { fieldKey: 'note', label: '備註', type: 'text' },
    { fieldKey: 'old', label: '舊欄', type: 'text' },
  ] });
  const f = Object.fromEntries(table.fields.map(x => [x.fieldKey, x.id]));
  const path = `/api/tables/${table.id}/automations`;
  const created = [
    await api(path, 'POST', { name: '新單預設', enabled: true, definition: { trigger: 'create', conditions: [], actions: [{ fieldId: f.note, value: '新單' }, { fieldId: f.status, value: 'todo' }] } }),
    await api(path, 'POST', { name: '待處理備註', enabled: true, definition: { trigger: 'create', conditions: [{ fieldId: f.status, operator: 'eq', value: 'todo' }], actions: [{ fieldId: f.note, value: '覆蓋' }] } }),
    await api(path, 'POST', { name: '完成歸零', enabled: true, definition: { trigger: 'update', triggerFieldId: f.status, conditions: [{ fieldId: f.status, operator: 'eq', value: 'done' }, { fieldId: f.amount, operator: 'gt', value: 100 }], actions: [{ fieldId: f.amount, value: null }] } }),
    await api(path, 'POST', { name: '舊欄同步', enabled: true, definition: { trigger: 'update', triggerFieldId: f.note, conditions: [], actions: [{ fieldId: f.old, value: '同步' }] } }),
  ];
  const latest = await api(`/api/tables/${table.id}`);
  await api(`/api/tables/${table.id}/fields/${f.old}`, 'PATCH', { isActive: false, expectedVersion: latest.version });
  const order = [...created].sort((a, b) => a.id.toLowerCase() < b.id.toLowerCase() ? -1 : 1).map(r => r.name);
  const no = name => order.indexOf(name) + 1;

  // 入口：資料表的「流程」模式。處理順序與啟用條數。
  await page.goto(`${base}/#table-${table.id}`); await button('流程').click();
  await page.locator('.flow-rule').first().waitFor();
  const pipeline = await page.locator('.flow-pipeline').innerText();
  assert.match(pipeline, /新增時 2 條 · 修改時 2 條/);
  assert.match(pipeline, /檢查欄位[\s\S]*自動化規則[\s\S]*計算[\s\S]*簽核鎖定[\s\S]*寫入[\s\S]*更新母表/);
  assert.deepEqual(await page.locator('.flow-rule-name').allInnerTexts(), order);
  for (const name of order) assert.equal(await card(name).locator('.flow-no').innerText(), String(no(name)));
  console.log('PASS flow mode entry, save pipeline with enabled counts, rules in execution order');

  // 當 → 如果 → 就，選項顯示名稱。
  assert.match(await card('完成歸零').innerText(), /當\s*「狀態」被修改時[\s\S]*如果\s*「狀態」等於「已完成」，且 「金額」大於「100」[\s\S]*就\s*清空「金額」/);
  assert.match(await card('新單預設').innerText(), /當\s*新增資料時[\s\S]*如果\s*不設條件，每次都執行[\s\S]*就\s*把「備註」設為「新單」、把「狀態」設為「待處理」/);
  const [early, late] = [no('新單預設'), no('待處理備註')].sort();
  const earlyName = order[early - 1], lateName = order[late - 1];
  assert.match(await card(earlyName).locator('.flow-notes').innerText(), new RegExp(`第 ${late} 條「${lateName}」也會設定「備註」`));
  assert.match(await card(lateName).locator('.flow-notes').innerText(), new RegExp(`會覆蓋第 ${early} 條「${earlyName}」對「備註」的設定`));
  assert.match(await card('待處理備註').locator('.flow-notes').innerText(), /條件「狀態」只看使用者輸入的值，看不到「新單預設」改的結果/);
  assert.match(await card('新單預設').locator('.flow-notes').innerText(), /本條改「備註」不會再觸發「舊欄同步」（規則不連鎖觸發）/);
  assert.match(await card('舊欄同步').locator('.flow-issue').innerText(), /欄位「舊欄」已停用；執行時會記錄錯誤/);
  assert.equal(await card('新單預設').locator('.flow-issue').count(), 0);
  assert.match(await card('新單預設').locator('.flow-stats').innerText(), /尚未執行/);
  if (shots) await page.screenshot({ path: `${shots}/flow-rules.png`, fullPage: true });
  console.log('PASS when/if/then wording with option labels, overwrite / snapshot / no-chain notes, stale field warning');

  // 實際執行後，卡片顯示最近紀錄統計與錯誤。
  const record = await api(`/api/tables/${table.id}/records`, 'POST', { data: {} });
  // 「待處理備註」的條件只看使用者輸入（狀態空白），所以不論順序都不會覆蓋。
  assert.equal(record.data.note, '新單'); assert.equal(record.data.status, 'todo');
  await api(`/api/tables/${table.id}/records/${record.id}`, 'PATCH', { data: { note: '手動' }, expectedVersion: record.version });
  await button('重新載入規則與紀錄').click();
  await card('新單預設').locator('.flow-stats', { hasText: '成功 1' }).waitFor();
  assert.match(await card('待處理備註').locator('.flow-stats').innerText(), /條件不符 1/);
  assert.match(await card('舊欄同步').locator('.flow-stats').innerText(), /錯誤 1[\s\S]*最近錯誤：規則用到的欄位已停用/);
  assert.match(await card('完成歸零').locator('.flow-stats').innerText(), /尚未執行/);
  console.log('PASS per-rule stats after real saves (success, condition miss, error with message, not run)');

  // 鍵盤：從卡片按「編輯規則」進入下方表單，卡片標示編輯中；停用後顯示停用。
  await card('完成歸零').getByRole('button', { name: '編輯規則' }).focus(); await page.keyboard.press('Enter');
  assert.equal(await page.evaluate(() => document.activeElement?.getAttribute('aria-label')), '規則名稱');
  assert.equal(await page.getByLabel('規則名稱', { exact: true }).inputValue(), '完成歸零');
  assert.match(await card('完成歸零').innerText(), /編輯中/);
  await button('＋ 新增規則').click();
  assert.equal(await page.getByLabel('規則名稱', { exact: true }).inputValue(), '');
  assert.equal(await card('完成歸零').getByText('編輯中').count(), 0);
  await card('舊欄同步').getByRole('button', { name: '停用' }).click();
  await card('舊欄同步').getByText('停用（不執行）').waitFor();
  assert.match(await card('舊欄同步').locator('.flow-issue').innerText(), /目前停用不影響資料/);
  assert.match(await page.locator('.flow-pipeline').innerText(), /修改時 1 條/);
  await page.reload(); await button('流程').click();
  await card('舊欄同步').getByText('停用（不執行）').waitFor();
  console.log('PASS keyboard edit from card focuses form, new-rule button, disable updates card and counts, persists after refresh');

  // 簽核流程說明。
  assert.match(await page.locator('.flow-transitions').innerText(), /草稿或已退回 → 待審[\s\S]*待審 → 已核准[\s\S]*待審 → 已退回/);
  console.log('PASS approval lifecycle shown with roles');

  // 讀取失敗不顯示成空規則，重試後恢復。
  await page.route(`**${path}`, r => r.fulfill({ status: 500, json: { detail: '規則暫時無法讀取' } }));
  await button('重新載入規則與紀錄').click();
  await page.getByRole('alert').getByText('規則暫時無法讀取').waitFor();
  assert.equal(await page.locator('.flow-rule').count(), 0); assert.equal(await page.getByText('尚未建立規則。', { exact: true }).count(), 0);
  await page.unroute(`**${path}`); await button('重新載入規則與紀錄').click();
  await page.locator('.flow-rule').first().waitFor();
  console.log('PASS load failure shows alert instead of empty, retry recovers');

  // 窄畫面不出現水平捲動。
  await page.setViewportSize({ width: 390, height: 844 }); await page.reload(); await button('流程').click(); await page.locator('.flow-rule').first().waitFor();
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'flow mode overflows mobile page');
  if (shots) await page.screenshot({ path: `${shots}/flow-390.png`, fullPage: true });
  assert.deepEqual(errors, []);
  console.log('PASS 390px without horizontal overflow, no runtime errors');
} finally { await browser.close(); }
