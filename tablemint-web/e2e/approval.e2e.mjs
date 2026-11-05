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
  await page.getByRole('button', { name: '提交已儲存版本' }).click();
  await page.getByRole('heading', { name: '簽核：待審', exact: true }).waitFor();
  assert.ok(await page.locator('.side-panel .record-fields .form-field input').first().isDisabled());
  const latest = await api(`/api/tables/${table.id}/records/${record.id}`);
  await api(`/api/tables/${table.id}/records/${record.id}`, 'PATCH', { data: { name: 'blocked' }, expectedVersion: latest.version }, 409);
  await page.getByLabel('簽核意見').fill('請補充'); await page.getByRole('button', { name: '退回', exact: true }).click();
  await page.getByRole('heading', { name: '簽核：已退回', exact: true }).waitFor();
  assert.ok(await page.locator('.side-panel .record-fields .form-field input').first().isEnabled());
  await page.getByRole('button', { name: '提交已儲存版本' }).click();
  await page.getByRole('heading', { name: '簽核：待審', exact: true }).waitFor();
  await page.getByLabel('簽核意見').fill('同意'); await page.getByRole('button', { name: '核准', exact: true }).click();
  await page.getByRole('heading', { name: '簽核：已核准', exact: true }).waitFor();
  await page.reload(); await page.locator('.grid-open').first().click();
  await page.getByRole('heading', { name: '簽核：已核准', exact: true }).waitFor();
  assert.equal(await page.locator('.approval-panel li').count(), 4);
  console.log('PASS submit, locked writes, reject, resubmit, approve, persisted history after refresh');
} finally { await browser.close(); }
