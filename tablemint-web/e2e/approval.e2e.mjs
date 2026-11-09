import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const browser = await chromium.launch({ channel: process.env.E2E_BROWSER || 'msedge', headless: true });
const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
const base = process.argv[2] || 'http://localhost:5080';
async function api(path, method = 'GET', data, status = 200) {
  const r = await page.request.fetch(base + path, { method, data });
  assert.equal(r.status(), status, await r.text()); return r.json();
}
try {
  const table = await api('/api/tables', 'POST', { name: `E1驗收${Date.now()}`, fields: [{ fieldKey: 'name', label: '名稱', type: 'text' }] }, 201);
  const record = await api(`/api/tables/${table.id}/records`, 'POST', { data: { name: '簽核流程' } }, 201);
  await page.goto(base); await page.getByRole('link', { name: table.name, exact: true }).click();
  await page.locator('.grid-open').first().click();
  const state = page.locator('.approval-bar .approval-state');
  await page.getByRole('button', { name: '送審', exact: true }).click();
  await page.locator('.toast').getByText('已送審').waitFor();
  assert.equal(await state.innerText(), '待審');
  assert.equal(await page.getByText('資料已儲存').count(), 0, 'only one message after submitting');
  assert.ok(await page.locator('.side-panel .record-fields .form-field input').first().isDisabled());
  const latest = await api(`/api/tables/${table.id}/records/${record.id}`);
  await api(`/api/tables/${table.id}/records/${record.id}`, 'PATCH', { data: { name: 'blocked' }, expectedVersion: latest.version }, 409);
  assert.equal(await page.getByLabel('退回原因').count(), 0, 'no comment box until approving or rejecting');
  await page.getByRole('button', { name: '退回', exact: true }).click();
  await page.getByRole('button', { name: '確認退回', exact: true }).click();
  await page.getByText('請填寫退回原因。').waitFor();
  await page.getByLabel('退回原因').fill('請補充'); await page.getByRole('button', { name: '確認退回', exact: true }).click();
  await page.locator('.approval-bar').getByText('退回原因：請補充').waitFor();
  assert.equal(await state.innerText(), '已退回');
  assert.ok(await page.locator('.side-panel .record-fields .form-field input').first().isEnabled());
  await page.getByRole('button', { name: '送審', exact: true }).click();
  await page.locator('.approval-bar .approval-state', { hasText: '待審' }).waitFor();
  await page.getByRole('button', { name: '核准', exact: true }).click();
  await page.getByLabel('核准意見').fill('同意'); await page.getByRole('button', { name: '確認核准', exact: true }).click();
  await page.locator('.approval-bar .approval-state', { hasText: '已核准' }).waitFor();
  await page.reload(); await page.locator('.grid-open').first().click();
  await page.locator('.approval-bar .approval-state', { hasText: '已核准' }).waitFor();
  assert.equal((await api(`/api/tables/${table.id}/records/${record.id}`)).approval.history.length, 4);
  console.log('PASS submit, locked writes, reject needs a reason, resubmit, approve, persisted after refresh');
} finally { await browser.close(); }
