// Uses a real membership-backed viewer API with the existing Development bypass identity.
// Only Authgear's external sign-in bootstrap is replaced; product authorization is real.
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const base=process.argv[2]||'http://127.0.0.1:5175';
const browser=await chromium.launch({channel:'msedge',headless:true});const context=await browser.newContext();const page=await context.newPage();
const stamp=Date.now();const admin=`viewer-test-admin-${stamp}`,viewer=`viewer-test-reader-${stamp}`;
async function request(user,path,method='GET',data,workspace){const r=await context.request.fetch(base+path,{method,data,headers:{'X-Test-User':user,...(workspace?{'X-Workspace-Id':workspace}:{})}});assert.ok(r.ok(),await r.text());return r.json();}
try{
 const workspaces=await request(admin,'/api/workspaces');const workspace=workspaces[0].id;
 await request(viewer,'/api/workspaces');const invite=await request(admin,`/api/workspaces/${workspace}/invitations`,'POST',{role:'viewer'});
 await request(viewer,'/api/invitations/accept','POST',{token:invite.token});
 const table=await request(admin,'/api/tables','POST',{name:`唯讀驗收${stamp}`,fields:[{fieldKey:'name',label:'名稱',type:'text'}]},workspace);
 const record=await request(admin,`/api/tables/${table.id}/records`,'POST',{data:{name:'可讀不可改'}},workspace);
 await context.setExtraHTTPHeaders({'X-Test-User':viewer,'X-Workspace-Id':workspace});
 await page.route('**/api/auth/config',route=>route.fulfill({json:{enabled:false}}));
 await page.goto(base);await page.getByRole('link',{name:table.name,exact:true}).click();
 await page.evaluate(async workspace=>{
   const {store}=await import('/src/store.js');const {api,useWorkspace}=await import('/src/api.js');useWorkspace(workspace);
   const me=await api('/api/auth/me');store.authEnabled=true;store.role=me.workspace.role;store.user=me;
 },workspace);
 await page.waitForFunction(async()=>{const {store}=await import('/src/store.js');return store.role==='viewer';});
 assert.equal(await page.getByRole('button',{name:'表單排版',exact:true}).count(),0);
 assert.equal(await page.getByRole('button',{name:'＋ 用表單新增',exact:true}).count(),0);
 assert.equal(await page.locator('.grid-delete').count(),0);
 await page.locator('.grid-table tbody td').first().dblclick();assert.equal(await page.locator('.grid-editor').count(),0);
 await page.locator('.grid-open').first().click();assert.ok(await page.locator('.modal .record-fields .form-field input').first().isDisabled());
 assert.equal(await page.getByRole('button',{name:'提交已儲存版本',exact:true}).count(),0);
 await page.getByRole('button',{name:'關閉',exact:true}).last().click();
 await page.getByRole('button',{name:'自動化',exact:true}).click();assert.equal(await page.getByRole('button',{name:'儲存規則',exact:true}).count(),0);
 const denied=await page.request.patch(base+`/api/tables/${table.id}/records/${record.id}`,{data:{data:{name:'forbidden'},expectedVersion:record.version}});assert.equal(denied.status(),403);
 console.log('PASS membership-backed viewer UI: no edit/create/delete/layout/approval/rule controls; API returns 403. External Authgear login not tested.');
}finally{await browser.close();}
