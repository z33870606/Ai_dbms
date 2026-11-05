// Ambiguous-result retry for multi-file import and relation apply against a real API.
// The first request reaches the server and commits, then the browser loses the response.
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const browser = await chromium.launch({ channel: process.env.E2E_BROWSER || 'msedge', headless: true });
const context = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
const page = await context.newPage();
const base = process.argv[2] || 'http://localhost:5091';
const user = `retry-${Date.now()}`;
const errors = [];
page.on('pageerror', error => errors.push(error.message));
const tables = async () => (await (await context.request.get(base + '/api/tables')).json());
try {
  await context.setExtraHTTPHeaders({ 'X-Test-User': user });
  const workspace = (await (await context.request.get(base + '/api/workspaces')).json())[0].id;
  await context.setExtraHTTPHeaders({ 'X-Test-User': user, 'X-Workspace-Id': workspace });
  await page.route('**/api/auth/config', route => route.fulfill({ json: { enabled: false } }));
  await page.goto(base);
  await page.getByRole('button', { name: '建立與範本', exact: true }).last().click();
  await page.getByRole('button', { name: 'Excel／CSV 匯入', exact: true }).click();
  await page.locator('input[type=file]').setInputFiles([
    { name: 'Customers.csv', mimeType: 'text/csv', buffer: Buffer.from('Code,Name\n001,Alice\n002,Bob') },
    { name: 'Orders.csv', mimeType: 'text/csv', buffer: Buffer.from('Code,Amount\n001,10\n002,20') },
  ]);
  await page.getByRole('button', { name: 'Orders.csv ／ Orders', exact: true }).waitFor();

  // Import: attempt 1 commits but the response is lost; attempt 2 gets 503 before the server; attempt 3 replays.
  const importBodies = [];
  let importCalls = 0;
  await page.route('**/api/tables/import', async route => {
    const body = route.request().postDataJSON();
    if (body.name !== 'Customers') return route.continue();
    importBodies.push(body);
    importCalls++;
    if (importCalls === 1) { await route.fetch(); return route.abort('connectionreset'); }
    if (importCalls === 2) return route.fulfill({ status: 503, json: { title: 'Service Unavailable', detail: '暫時無法連線。' } });
    return route.continue();
  });
  await page.getByRole('button', { name: '建立勾選的資料表／重試失敗項目', exact: true }).click();
  await page.getByText('已建立 1 張，待建立 1 張，失敗 1 張。成功項目不會重複建立。', { exact: true }).waitFor();
  const importWarning = page.getByText('尚未確認這次匯入結果。', { exact: false });
  await importWarning.waitFor();
  assert.deepEqual((await tables()).map(table => table.name).sort(), ['Customers', 'Orders'], 'server committed the lost-response import');
  const nameInput = page.locator('form:has-text("尚未確認這次匯入結果") input').filter({ visible: true }).first();
  assert.equal(await nameInput.isDisabled(), true, 'preview is locked while result is unknown');
  // Closing while uncertain must ask before discarding the retry snapshot.
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: '繼續編輯', exact: true }).click();
  const retryImport = page.getByRole('button', { name: '重試確認匯入結果', exact: true });
  await retryImport.click();
  await page.getByText('操作失敗（503）', { exact: false }).or(page.getByText('暫時無法連線。', { exact: true })).first().waitFor();
  await importWarning.waitFor();
  await retryImport.click();
  await page.getByText('已建立 2 張，待建立 0 張，失敗 0 張。成功項目不會重複建立。', { exact: true }).waitFor();
  assert.equal(importCalls, 3);
  assert.ok(importBodies[0].operationId);
  assert.ok(importBodies.every(body => JSON.stringify(body) === JSON.stringify(importBodies[0])), 'retries resend the identical snapshot');
  assert.equal((await tables()).filter(table => table.name === 'Customers').length, 1, 'replay did not create a duplicate');
  await page.unroute('**/api/tables/import');

  // Relation apply: commit then lose the response, retry with the same operation.
  const relationBodies = [];
  let relationCalls = 0;
  await page.route('**/api/imports/relations/apply', async route => {
    relationBodies.push(route.request().postDataJSON());
    if (++relationCalls === 1) { await route.fetch(); return route.abort('connectionreset'); }
    return route.continue();
  });
  const candidate = page.getByRole('button', { name: 'Orders「Code」 → Customers「Code」', exact: true });
  await candidate.click();
  await page.getByText('符合 2 筆，找不到或不唯一 0 筆，目標重複編號 0 組。', { exact: true }).waitFor();
  await page.getByRole('button', { name: '確認建立連結欄並填入資料', exact: true }).click();
  await page.getByText('尚未確認關聯是否已建立。', { exact: false }).waitFor();
  assert.equal(await candidate.isDisabled(), true, 'other relations are blocked while result is unknown');
  const linkFields = async () => (await tables()).find(table => table.name === 'Orders').fields.filter(field => field.type === 'link');
  assert.equal((await linkFields()).length, 1, 'server committed the lost-response relation');
  await page.getByRole('button', { name: '重試確認關聯結果', exact: true }).click();
  await page.getByText('已套用 1 個關聯。', { exact: true }).waitFor();
  assert.equal(relationCalls, 2);
  assert.equal(relationBodies[0].operationId, relationBodies[1].operationId);
  assert.equal((await linkFields()).length, 1, 'replay did not add a second link field');
  await page.unroute('**/api/imports/relations/apply');

  // A replayed key with different content is rejected instead of silently creating data.
  const changed = await context.request.post(base + '/api/tables/import', { data: { ...importBodies[0], name: 'Changed' } });
  assert.equal(changed.status(), 409);
  assert.equal((await changed.json()).code, 'transfer_operation_changed');

  await page.getByRole('button', { name: '關閉建立與範本', exact: true }).click();
  await page.reload();
  const saved = await tables();
  assert.equal(saved.length, 2);
  const orders = saved.find(table => table.name === 'Orders');
  const field = orders.fields.find(item => item.type === 'link');
  const records = await (await context.request.get(`${base}/api/tables/${orders.id}/records`)).json();
  assert.equal(records.items.length, 2);
  assert.ok(records.items.every(row => row.data[field.fieldKey]));
  assert.deepEqual(errors, []);
  console.log('PASS lost-response import and relation apply replay with one operation id, 503 keeps snapshot, no duplicates, changed payload 409, close guard, refresh persistence, no runtime errors');
} finally {
  await browser.close();
}
