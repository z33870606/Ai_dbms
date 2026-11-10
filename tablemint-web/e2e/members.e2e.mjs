// 流程七：成員與權限——三種角色（含管理者）、移除成員、邀請連結列出與作廢。
// 用 Development 的測試身分（X-Test-User）與真實的成員資料；只替換 Authgear 的外部登入。
// 執行：node e2e/members.e2e.mjs http://127.0.0.1:5175（Vite 轉到 BypassAuth 的 API）
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';

const { chromium, request: playwrightRequest } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const base = process.argv[2] || 'http://127.0.0.1:5175';
const browser = await chromium.launch({ channel: process.env.E2E_BROWSER || 'msedge', headless: true });
const context = await browser.newContext();
const page = await context.newPage();
// API 呼叫用獨立的請求環境，不帶頁面的身分與工作區標頭。
const apiContext = await playwrightRequest.newContext();
const errors = []; page.on('pageerror', error => errors.push(error.message));
const stamp = Date.now();
const admin = `members-admin-${stamp}`, bob = `members-bob-${stamp}`, carol = `members-carol-${stamp}`;
const steps = [];
async function step(name, run) {
  try { await run(); steps.push(`PASS ${name}`); }
  catch (error) {
    steps.push(`FAIL ${name}: ${error.message.split('\n')[0]}`);
    await page.screenshot({ path: `${process.env.E2E_SHOTS || '.'}/members-fail.png` });
    throw error;
  }
}
async function request(user, path, method = 'GET', data, workspace) {
  const response = await apiContext.fetch(base + path, { method, data, headers: { 'X-Test-User': user, ...(workspace ? { 'X-Workspace-Id': workspace } : {}) } });
  return { status: response.status(), body: response.status() === 204 ? null : await response.json().catch(() => null) };
}
const dialog = () => page.getByRole('dialog', { name: '成員與權限' });
async function confirm(label) {
  await page.waitForTimeout(500);
  await page.getByRole('button', { name: label, exact: true }).last().click();
}

try {
  const workspace = (await request(admin, '/api/workspaces')).body[0].id;
  await request(admin, `/api/workspaces/${workspace}/members/me/display-name`, 'PUT', { displayName: 'Amy' }, workspace);
  await request(bob, '/api/workspaces');
  const invite = (await request(admin, `/api/workspaces/${workspace}/invitations`, 'POST', { role: 'editor' }, workspace)).body;
  await request(bob, '/api/invitations/accept', 'POST', { token: invite.token, displayName: 'Bob' });
  const members = async () => (await request(admin, `/api/workspaces/${workspace}/members`, 'GET', undefined, workspace)).body;
  const bobName = (await members()).find(m => m.userId === bob).displayName || '使用者';

  await context.setExtraHTTPHeaders({ 'X-Test-User': admin, 'X-Workspace-Id': workspace });
  await page.route('**/api/auth/config', route => route.fulfill({ json: { enabled: false } }));
  await page.goto(base);
  await page.evaluate(async workspace => {
    const { store } = await import('/src/store.js'); const { api, useWorkspace } = await import('/src/api.js'); useWorkspace(workspace);
    const me = await api('/api/auth/me'); store.authEnabled = true; store.role = me.workspace.role; store.user = me; store.currentWorkspaceId = workspace;
  }, workspace);

  await step('打開成員與權限：列出成員，自己標「（你）」，三種角色都能選', async () => {
    const entry = page.getByRole('button', { name: '成員與權限', exact: true });
    if (!await entry.isVisible()) await page.locator('.workspace-switcher, .sidebar-workspace, summary').filter({ hasText: '工作區' }).first().click();
    await entry.click();
    await dialog().getByText('（你）').waitFor();
    const select = dialog().getByLabel(`${bobName}的角色`);
    assert.equal(await select.inputValue(), 'editor');
    assert.deepEqual(await select.locator('option').allInnerTexts(), ['管理者（可改結構與成員）', '可編輯（可新增、修改資料）', '可檢視（只能看）']);
  });

  await step('改成管理者；管理者降級要確認', async () => {
    await dialog().getByLabel(`${bobName}的角色`).selectOption('admin');
    await page.getByText(`「${bobName}」改為管理者`).waitFor();
    assert.equal((await members()).find(m => m.userId === bob).role, 'admin');
    await dialog().getByLabel(`${bobName}的角色`).selectOption('viewer');
    await confirm('改角色');
    await page.getByText(`「${bobName}」改為可檢視`).waitFor();
    assert.equal((await members()).find(m => m.userId === bob).role, 'viewer');
  });

  await step('移除成員：確認後對方不能再讀這個工作區', async () => {
    await dialog().getByRole('button', { name: `移除「${bobName}」` }).click();
    await confirm('移除');
    await page.getByText(`已移除「${bobName}」`).waitFor();
    assert.ok(!(await members()).some(m => m.userId === bob));
    assert.equal((await request(bob, '/api/tables', 'GET', undefined, workspace)).status, 403);
  });

  await step('產生邀請連結會列在「還沒用的邀請」，作廢後連結失效', async () => {
    await dialog().getByLabel('邀請的角色').selectOption('viewer');
    await dialog().getByRole('button', { name: '產生邀請連結' }).click();
    const url = await dialog().getByLabel('邀請連結').inputValue();
    assert.match(url, /\?invite=/);
    await dialog().getByText(/可檢視，.* 前有效，用一次就失效。/).waitFor();
    const pending = dialog().getByRole('list', { name: '還沒用的邀請' });
    await pending.getByRole('button', { name: '作廢' }).waitFor();
    await pending.getByRole('button', { name: '作廢' }).click();
    await confirm('作廢');
    await page.getByText('邀請連結已作廢').waitFor();
    assert.equal(await dialog().getByRole('list', { name: '還沒用的邀請' }).count(), 0);
    await request(carol, '/api/workspaces');
    const token = new URL(url).searchParams.get('invite');
    assert.equal((await request(carol, '/api/invitations/accept', 'POST', { token })).status, 404);
  });

  await step('不是管理者不能看邀請或移除別人（API 403）', async () => {
    const editorInvite = (await request(admin, `/api/workspaces/${workspace}/invitations`, 'POST', { role: 'editor' }, workspace)).body;
    await request(carol, '/api/invitations/accept', 'POST', { token: editorInvite.token });
    assert.equal((await request(carol, `/api/workspaces/${workspace}/invitations`, 'GET', undefined, workspace)).status, 403);
    assert.equal((await request(carol, `/api/workspaces/${workspace}/members/${admin}`, 'DELETE', undefined, workspace)).status, 403);
  });

  assert.deepEqual(errors, []);
} finally {
  console.log(steps.join('\n'));
  await apiContext.dispose();
  await browser.close();
}
