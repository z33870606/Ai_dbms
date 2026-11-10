// 簽核：每張表的「需要簽核」開關（預設關閉）、送審／撤回／退回／核准／重新開啟、格線狀態標籤、依簽核狀態篩選，
// 以及刪除被連到的資料時先告知、不先確認。
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const browser = await chromium.launch({ channel: process.env.E2E_BROWSER || 'msedge', headless: true });
const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
const base = process.argv[2] || 'http://localhost:5080';
const errors = []; page.on('pageerror', error => errors.push(error.message));
async function api(path, method = 'GET', data, status = 200) {
  const r = await page.request.fetch(base + path, { method, data });
  assert.equal(r.status(), status, await r.text()); return r.status() === 204 ? null : r.json();
}
const button = name => page.getByRole('button', { name, exact: true });
const state = () => page.locator('.approval-bar .approval-state');
const rowOf = name => page.locator('.grid-table tbody tr', { hasText: name });
try {
  const stamp = Date.now();
  const table = await api('/api/tables', 'POST', { name: `E1驗收${stamp}`, fields: [{ fieldKey: 'name', label: '名稱', type: 'text' }] }, 201);
  const record = await api(`/api/tables/${table.id}/records`, 'POST', { data: { name: '簽核流程' } }, 201);
  await api(`/api/tables/${table.id}/records`, 'POST', { data: { name: '另一筆草稿' } }, 201);
  assert.equal(table.approvalEnabled, false);
  await page.goto(`${base}/#table-${table.id}`);
  await rowOf('簽核流程').locator('.grid-open').click();
  await page.locator('.record-fields').waitFor();
  assert.equal(await page.locator('.approval-bar').count(), 0, 'no approval area until the table needs approval');
  await page.keyboard.press('Escape');
  await api(`/api/tables/${table.id}/records/${record.id}/approval`, 'POST', { action: 'submit', expectedVersion: record.version }, 409);

  await button('流程').click();
  const toggle = page.getByRole('switch', { name: '需要簽核' });
  assert.equal(await toggle.isChecked(), false);
  assert.equal(await page.getByRole('button', { name: '＋ 新增規則' }).count(), 1);
  await toggle.check(); await page.locator('.toast', { hasText: '已開啟簽核' }).waitFor();
  assert.equal((await api(`/api/tables/${table.id}`)).approvalEnabled, true);
  await page.reload(); await button('流程').click();
  assert.equal(await page.getByRole('switch', { name: '需要簽核' }).isChecked(), true);
  console.log('PASS approval is off by default (no approval area, API 409) and the flow-page switch turns it on and persists');

  await button('資料').click(); await rowOf('簽核流程').locator('.grid-open').click();
  await button('送審').click(); await page.locator('.toast').getByText('已送審').waitFor();
  assert.equal(await state().innerText(), '待審');
  assert.ok(await page.locator('.side-panel .record-fields .form-field input').first().isDisabled());
  await button('撤回').click(); await page.locator('.toast').getByText('已撤回').waitFor();
  assert.equal(await state().innerText(), '草稿');
  assert.ok(await page.locator('.side-panel .record-fields .form-field input').first().isEnabled());
  await button('送審').click(); await page.locator('.approval-bar .approval-state', { hasText: '待審' }).waitFor();
  await button('退回').click(); await button('確認退回').click();
  await page.getByText('請填寫退回原因。').waitFor();
  await page.getByLabel('退回原因').fill('請補充'); await button('確認退回').click();
  await page.locator('.approval-bar').getByText('退回原因：請補充').waitFor();
  await button('送審').click(); await page.locator('.approval-bar .approval-state', { hasText: '待審' }).waitFor();
  await button('核准').click(); await page.getByLabel('核准意見').fill('同意'); await button('確認核准').click();
  await page.locator('.approval-bar .approval-state', { hasText: '已核准' }).waitFor();
  console.log('PASS submit, withdraw back to draft, reject needs a reason, resubmit, approve');

  await page.keyboard.press('Escape');
  await rowOf('簽核流程').locator('.grid-approval', { hasText: '已核准' }).waitFor();
  assert.equal(await rowOf('另一筆草稿').locator('.grid-approval').count(), 0, 'drafts carry no badge');
  assert.equal(await rowOf('簽核流程').locator('.grid-delete').count(), 0);
  await button('篩選與排序').click();
  await page.getByLabel('簽核狀態').selectOption('approved');
  await page.waitForFunction(() => document.querySelectorAll('.grid-table tbody tr').length === 2); // 一筆＋新增列
  assert.match(await page.locator('.grid-table tbody').innerText(), /簽核流程/);
  await page.getByLabel('簽核狀態').selectOption('draft');
  await page.waitForFunction(() => /另一筆草稿/.test(document.querySelector('.grid-table tbody')?.innerText || '') && !/簽核流程/.test(document.querySelector('.grid-table tbody')?.innerText || ''));
  await page.getByLabel('簽核狀態').selectOption('');
  await page.keyboard.press('Escape');
  console.log('PASS grid badge for approved rows, server-side filter by approval state');

  await rowOf('簽核流程').locator('.grid-open').click();
  await button('重新開啟').click(); await page.getByLabel('重新開啟原因').fill('補資料'); await button('確認重新開啟').click();
  await page.locator('.toast').getByText('已重新開啟').waitFor();
  assert.equal(await state().innerText(), '草稿');
  assert.ok(await page.locator('.side-panel .record-fields .form-field input').first().isEnabled());
  await page.reload(); await rowOf('簽核流程').locator('.grid-open').click();
  assert.equal(await state().innerText(), '草稿');
  const history = (await api(`/api/tables/${table.id}/records/${record.id}`)).approval.history.map(e => e.action);
  assert.deepEqual(history, ['submit', 'withdraw', 'submit', 'reject', 'submit', 'approve', 'reopen']);
  await page.keyboard.press('Escape');
  console.log('PASS reopen an approved record with a reason, editable again, persisted after refresh');

  // 關閉簽核：需確認；草稿資料的詳情不再出現簽核區。
  await button('流程').click();
  await page.getByRole('switch', { name: '需要簽核' }).click();
  await page.getByText('關閉這張表的簽核？').waitFor(); await page.locator('.modal .btn-danger').click();
  await page.locator('.toast', { hasText: '已關閉簽核' }).waitFor();
  await button('資料').click(); await rowOf('簽核流程').locator('.grid-open').click();
  await page.locator('.record-fields').waitFor();
  assert.equal(await page.locator('.approval-bar').count(), 0);
  await page.keyboard.press('Escape');
  console.log('PASS turning approval off asks first and hides the approval area for drafts');

  // 刪除被連到的資料：按 × 直接說明，不先跳確認框。
  const items = await api('/api/tables', 'POST', { name: `E1連到${stamp}`, fields: [{ fieldKey: 'owner', label: '來源', type: 'link', linkedTableId: table.id }] }, 201);
  await api(`/api/tables/${items.id}/records`, 'POST', { data: { owner: record.id } }, 201);
  await page.reload();
  await rowOf('簽核流程').locator('.grid-delete').click();
  await page.locator('.toast', { hasText: '連到它，無法刪除' }).getByRole('button', { name: '查看' }).waitFor();
  assert.equal(await page.locator('.modal').count(), 0, 'no confirm dialog when deletion is blocked');
  await rowOf('另一筆草稿').locator('.grid-delete').click();
  await page.getByText('刪除「另一筆草稿」？').waitFor(); await page.locator('.modal .btn-link').click();
  assert.deepEqual(errors, []);
  console.log('PASS blocked delete is explained before any confirm; free rows still ask first');
} finally { await browser.close(); }
