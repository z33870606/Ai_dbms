import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { mkdirSync } from 'node:fs';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const base = process.argv[2] || 'http://127.0.0.1:5173';
const browser = await chromium.launch({ channel: process.env.E2E_BROWSER || 'msedge', headless: true });
const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
const errors = []; page.on('pageerror', e => errors.push(e.message));
const shots = process.env.E2E_SHOTS; if (shots) mkdirSync(shots, { recursive: true });
async function api(path, method = 'GET', data) { const r = await page.request.fetch(base + path, { method, data }); assert.ok(r.ok(), await r.text()); return r.json(); }
const panel = () => page.locator('.side-panel');
const detail = () => page.getByRole('complementary', { name: '關聯詳情' });
const card = name => page.locator('.rg-card').filter({ has: page.locator('.rg-card-head b', { hasText: new RegExp(`^${name}$`) }) });
async function locate(name) {
  await page.getByRole('searchbox', { name: '尋找資料表' }).fill(name);
  await page.getByRole('searchbox', { name: '尋找資料表' }).press('Enter');
  await detail().getByRole('heading', { name, exact: true }).waitFor();
}
try {
  const stamp = Date.now();
  const customer = await api('/api/tables', 'POST', { name: `關聯客戶${stamp}`, fields: [{ fieldKey: 'name', label: '名稱', type: 'text' }, { fieldKey: 'phone', label: '電話', type: 'text' }] });
  const order = await api('/api/tables', 'POST', { name: `關聯訂單${stamp}`, fields: [{ fieldKey: 'name', label: '單號', type: 'text' }] });

  // 入口：側邊欄「關聯圖」。尚未連結的表可用搜尋定位。
  await page.goto(base); await page.getByRole('button', { name: '關聯圖', exact: true }).first().click();
  await page.locator('.rg').waitFor(); assert.ok(page.url().endsWith('#relations'));
  assert.equal(await page.getByRole('heading', { level: 1 }).innerText(), '關聯圖');
  await page.getByRole('searchbox', { name: '尋找資料表' }).fill(`不存在${stamp}`); await page.getByRole('searchbox', { name: '尋找資料表' }).press('Enter');
  await page.getByText(`找不到名稱含「不存在${stamp}」的資料表。`).waitFor();
  await locate(order.name);
  assert.match(await detail().innerText(), /連到其他資料表\s+沒有。/);
  console.log('PASS sidebar entry, search miss feedback, locate unlinked table');

  // 從圖上新增連結：開啟既有關聯精靈，完成後仍留在關聯圖並出現連線。
  await detail().getByRole('button', { name: '＋ 新增連結', exact: true }).click();
  await panel().waitFor();
  assert.equal(await panel().getByRole('button', { name: '連結其他資料表', exact: true }).getAttribute('aria-pressed'), 'true');
  await panel().getByLabel('要連到哪一張資料表').selectOption({ label: customer.name });
  await panel().locator('.choice', { hasText: '電話' }).locator('input').check();
  await panel().getByRole('button', { name: '建立連結', exact: true }).click();
  await panel().waitFor({ state: 'detached' });
  await page.getByText(`已建立「${customer.name}」`, { exact: true }).waitFor();
  assert.equal(await page.getByRole('heading', { level: 1 }).innerText(), '關聯圖');
  await card(order.name).waitFor(); await card(customer.name).waitFor();
  const [cx, ox] = await Promise.all([card(customer.name).boundingBox(), card(order.name).boundingBox()]);
  assert.ok(cx.x < ox.x, 'the "one" side (customer) should be left of the "many" side (order)');
  await page.waitForFunction(name => {
    const canvas = document.querySelector('.rg-canvas').getBoundingClientRect();
    const head = [...document.querySelectorAll('.rg-card-head')].find(item => item.querySelector('b')?.textContent === name);
    const box = head?.closest('.rg-card').getBoundingClientRect();
    return box && box.top >= canvas.top && box.bottom <= canvas.bottom && box.left >= canvas.left && box.right <= canvas.right;
  }, order.name, { timeout: 3000 });
  await page.waitForFunction(name => {
    const canvas = document.querySelector('.rg-canvas').getBoundingClientRect();
    const head = [...document.querySelectorAll('.rg-card-head')].find(item => item.querySelector('b')?.textContent === name);
    const box = head?.closest('.rg-card').getBoundingClientRect();
    return box && box.left >= canvas.left && box.right <= canvas.right && box.top >= canvas.top && box.bottom <= canvas.bottom;
  }, customer.name, { timeout: 3000 });
  assert.equal(await card(customer.name).evaluate(e => e.classList.contains('dim')), false, 'connected table must not be dimmed by leftover search text');
  if (shots) await page.screenshot({ path: `${shots}/relations-graph.png` });
  console.log('PASS add link from graph through existing wizard, stays on graph, parent left of child');

  // 點連結看白話說明、帶入欄位；只顯示相關表。
  await card(order.name).getByRole('button', { name: `連結 ${customer.name}，連到 ${customer.name}` }).click();
  await detail().getByText(`每筆「${order.name}」在「${customer.name}」選一筆「${customer.name}」`, { exact: false }).waitFor();
  assert.match(await detail().innerText(), new RegExp(`${customer.name}的電話`));
  await page.getByLabel('只顯示選取表的相關表').check();
  assert.equal(await page.locator('.rg-card').count(), 2);
  assert.equal(await page.locator('.rg-path').count(), 1);
  await page.getByLabel('只顯示選取表的相關表').uncheck();
  console.log('PASS link detail explains relation and lookups, related-only filter');

  // 欄位設定沿用既有面板。
  await detail().getByRole('button', { name: '連結欄位設定', exact: true }).click();
  await panel().getByRole('heading', { name: `欄位設定：${customer.name}` }).waitFor();
  await page.keyboard.press('Escape'); await panel().waitFor({ state: 'detached' });
  assert.equal(await page.getByRole('heading', { level: 1 }).innerText(), '關聯圖');

  // 建立明細表：DetailWizard 建立後圖上多一張連到客戶的表。
  await card(customer.name).getByRole('button', { name: new RegExp(`^${customer.name}，`) }).click();
  await detail().getByRole('button', { name: '＋ 加子表格', exact: true }).click();
  await page.getByRole('heading', { name: '建立子表格' }).waitFor();
  assert.equal(await panel().getByRole('button', { name: '連結其他資料表', exact: true }).count(), 0);
  await panel().getByLabel('第 1 個欄位名稱').fill('項目'); // 精靈不再預設訂單欄位
  await panel().getByLabel('子表格名稱').fill(`${customer.name}明細`);
  await panel().getByRole('button', { name: '建立子表格', exact: true }).click(); await panel().waitFor({ state: 'detached' });
  await card(`${customer.name}明細`).waitFor();
  assert.match(await detail().innerText(), new RegExp(`${customer.name}明細 的「所屬${customer.name}」`));
  console.log('PASS field settings and detail wizard reuse existing panels from the graph');

  // 鍵盤：卡片標題可聚焦並以 Enter 選取，Esc 清除選取。
  await card(order.name).locator('.rg-card-head').focus(); await page.keyboard.press('Enter');
  assert.equal(await card(order.name).locator('.rg-card-head').getAttribute('aria-pressed'), 'true');
  await page.keyboard.press('Escape');
  assert.equal(await card(order.name).locator('.rg-card-head').getAttribute('aria-pressed'), 'false');
  await detail().getByRole('heading', { name: '關聯詳情' }).waitFor();

  // 開啟資料表 → 側欄「關聯圖」回到圖並自動選取該表（設計頁不再有「在關聯圖查看」）；刷新仍在關聯圖。
  await card(customer.name).locator('.rg-card-head').click();
  await detail().getByRole('button', { name: '開啟資料表', exact: true }).click();
  await page.waitForURL(`**#table-${customer.id}`);
  await page.getByRole('navigation', { name: '工作模式' }).getByRole('button', { name: '設計', exact: true }).click();
  assert.equal(await page.getByRole('button', { name: '在關聯圖查看', exact: true }).count(), 0);
  await page.locator('.sidebar').getByRole('button', { name: '關聯圖', exact: true }).click();
  await page.locator('.rg').waitFor();
  assert.equal(await card(customer.name).locator('.rg-card-head').getAttribute('aria-pressed'), 'true');
  await page.reload(); await page.locator('.rg').waitFor(); await card(customer.name).waitFor();
  await page.getByRole('link', { name: order.name, exact: true }).click(); await page.waitForURL(`**#table-${order.id}`);
  await page.locator('.grid-table').waitFor();
  console.log('PASS keyboard select/clear, open table, back from design mode with focus, refresh keeps graph, sidebar leaves graph');

  // 側欄入口與窄畫面：頁面不水平溢出，圖在自己的容器內捲動。
  await page.goto(base); await page.locator('.sidebar').getByRole('button', { name: '關聯圖', exact: true }).click(); await page.locator('.rg').waitFor();
  await page.setViewportSize({ width: 390, height: 844 }); await page.reload(); await page.locator('.rg').waitFor();
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'graph overflows mobile page');
  if (shots) await page.screenshot({ path: `${shots}/relations-390.png` });
  assert.deepEqual(errors, []);
  console.log('PASS home entry, mobile without page overflow, no runtime errors');
} catch (e) { if (shots) await page.screenshot({ path: `${shots}/relations-failure.png` }); throw e; }
finally { await browser.close(); }
