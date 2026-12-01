<script setup>
import { computed, onMounted, onUnmounted, ref, watch } from 'vue';
import authgear from '@authgear/web';
import { api, useAuthClient, useWorkspace, WORKSPACE_STORAGE_KEY } from './api';
import {
  canBuild,
  canEditRecords,
  isAdmin,
  canManageSchema,
  canSeeTables,
  confirmAction,
  dismissToast,
  INVITE_STORAGE_KEY,
  loadJobRoles,
  loadTables,
  roleNames,
  showToast,
  store,
} from './store';
import { groupPages, landingPage, movePage } from './pageGroups';
import { fieldTypeNames, usageText } from './fieldTypes';
import AuthGate from './components/AuthGate.vue';
import AddFieldDialog from './components/AddFieldDialog.vue';
import HelpPanel from './components/HelpPanel.vue';
import FlowMap from './components/FlowMap.vue';
import SchemaPanel from './components/SchemaPanel.vue';
import FieldSettingsDialog from './components/FieldSettingsDialog.vue';
import MembersPanel from './components/MembersPanel.vue';
import InboxArea from './components/InboxArea.vue';
import ModalDialog from './components/ModalDialog.vue';
import RecordPane from './components/RecordPane.vue';
import { firstMainTable } from './dataArea';
import RelationGraph from './components/RelationGraph.vue';
import CreatePanel from './components/CreatePanel.vue';
import DashboardPage from './components/DashboardPage.vue';
import TableTabs from './components/TableTabs.vue';
import AppIcon from './components/AppIcon.vue';
import AutomationPanel from './components/AutomationPanel.vue';
import TableWorkspace from './components/TableWorkspace.vue';
import WelcomePanel from './components/WelcomePanel.vue';
import WorkspaceSwitcher from './components/WorkspaceSwitcher.vue';
import DeletedWorkspaces from './components/DeletedWorkspaces.vue';

const selectedTable = ref(null);
const helpOpen = ref(false);
// 其他地方（例如詳情表單的子表格一鍵加總）改了這張表的結構時，同步目前開著的表。
watch(() => selectedTable.value && store.tableCache[selectedTable.value.id], cached => {
  if (cached && cached.version > selectedTable.value.version) selectedTable.value = cached;
});
const workspaceRef = ref(null);
const sidebarOpen = ref(false);
const authBusy = ref(false);
const authError = ref('');
const screen = ref('loading');
const dialog = ref(null);
const detailTarget = ref(null);
const detailPanel = ref(null);
const editingField = ref(null);
const schemaPanel = ref(null), schemaEditor = ref(null);
const schemaBusy = ref(false), schemaError = ref(''), schemaConflict = ref(false), schemaLoading = ref(false), schemaUnavailable = ref(false);
const schemaWorking = computed(() => schemaBusy.value || schemaLoading.value || !!schemaEditor.value?.isBusy?.());
function resetSchemaFeedback() { schemaError.value = ''; schemaConflict.value = false; schemaUnavailable.value = false; }
function schemaFailure(error) { schemaError.value = error.message; schemaConflict.value = error.body?.code === 'table_version_conflict'; }
async function runSchemaAction(action, value) {
  if (schemaBusy.value || schemaConflict.value || schemaUnavailable.value) return;
  schemaBusy.value = true; schemaError.value = '';
  try { await action(value); } finally { schemaBusy.value = false; }
}
async function reloadSchema() {
  if (schemaBusy.value) return;
  schemaBusy.value = true;
  try {
    const latest = await api(`/api/tables/${selectedTable.value.id}`);
    selectedTable.value = latest; store.tableCache[latest.id] = latest;
    if (editingField.value && dialog.value === 'field-settings' && !latest.fields.some(f => f.id === editingField.value.id)) {
      schemaUnavailable.value = true; schemaError.value = '此欄位已移除，無法保存。草稿仍保留，可複製後關閉。';
    } else { schemaConflict.value = false; schemaError.value = ''; }
  } catch (error) { schemaFailure(error); }
  finally { schemaBusy.value = false; }
}

const workspaceName = ref('');
const workspaceSeed = ref(false);
const hasRecords = ref(false);
const reorderBusy = ref(false);
const creationPanel = ref(null);
// 關聯圖：顯示時 selectedTable 只當作結構面板的操作對象，不切到該表的工作區。
const showRelations = ref(false), relationFocus = ref(''), fieldMode = ref('batch'), fieldTarget = ref('');
// 頁面（原儀表板）：側欄列出目前的人看得到的頁面（#page-{id}）。非管理者登入直接進第一個頁面。
const pageId = ref(''), dashboardRef = ref(null);
const showDashboard = computed(() => !!pageId.value);
const previewRole = computed(() => store.jobRoles.find(role => role.id === store.previewRoleId) || null);
// 使用與建置分開（PRODUCT_REQUIREMENTS「使用與建置分開」）：
// 使用（所有人）＝自己的頁面、收件匣（職務勾了「也能開資料表」的成員另有「資料」）；畫面上沒有建置工具，管理者也一樣。
// 建置（只有管理者，從「管理」或頁面上的「編輯這一頁」進入）＝頁面編輯、資料（資料表與關聯圖）、流程、成員與職務、說法規則。
// 預覽職務時照那個職務的使用端顯示。授權一律在後端，這裡只決定顯示什麼。
const usingView = computed(() => !store.building || !!store.previewRoleId);
const showFlow = ref(false), showMembers = ref(false), flowRef = ref(null);
const flowVersion = ref(0); // 規則或簽核改了就重畫流程圖
// 收件匣：工作區有設定（例如套用進銷存範本）才出現；#inbox 或 #inbox-{訊息 Id}。說法規則在建置端（#rules）。
const showInbox = ref(false), inboxItemId = ref(''), inboxSettings = ref(null), showRules = ref(false);
const area = computed(() => showMembers.value ? 'members' : showRules.value ? 'rules' : showInbox.value ? 'inbox' : pageId.value || emptyPages.value ? 'pages' : showFlow.value ? 'flow' : 'data');
const lastTableId = ref(''), lastPageId = ref('');
watch(() => selectedTable.value?.id, id => { if (id) lastTableId.value = id; });
watch(pageId, id => { if (id) lastPageId.value = id; });
const areas = computed(() => usingView.value ? [
  { key: 'pages', label: '頁面' },
  ...(inboxSettings.value ? [{ key: 'inbox', label: '收件匣' }] : []),
  ...(canSeeTables() ? [{ key: 'data', label: '資料' }] : []),
] : [
  { key: 'pages', label: '頁面' },
  { key: 'data', label: '資料' },
  { key: 'flow', label: '流程' },
  ...(membersEntry.value ? [{ key: 'members', label: '成員' }] : []),
  ...(inboxSettings.value ? [{ key: 'rules', label: '說法規則' }] : []),
]);
const pageHash = id => `#${usingView.value ? 'page' : 'edit-page'}-${id}`;
function restoreHash() {
  history.replaceState(null, '', showMembers.value ? '#members' : showRules.value ? '#rules' : showInbox.value ? (inboxItemId.value ? `#inbox-${inboxItemId.value}` : '#inbox') : pageId.value ? pageHash(pageId.value) : showRelations.value ? '#relations'
    : selectedTable.value ? `#${showFlow.value ? 'flow' : 'table'}-${selectedTable.value.id}${!showFlow.value && routeRecordId.value ? `/${routeRecordId.value}` : ''}` : location.pathname);
}
// 進入管理（單一模式）：在頁面上按「管理」或「編輯這一頁」都直接編輯這一頁，其他地方按「管理」到頁面；回去只有「回到使用」。
async function enterBuild(target = 'data', id = '') {
  if (!canBuild()) return;
  sidebarOpen.value = false;
  if (!await canLeaveView()) { restoreHash(); return; }
  store.building = true;
  if (target === 'page' && id) { showPage(id); return; }
  await openArea(target);
}
// 回到使用：停在同一頁（是自己的頁面時），否則照進入規則到自己的第一頁。
async function leaveBuild() {
  sidebarOpen.value = false;
  if (!await canLeaveView()) { restoreHash(); return; }
  const current = pageId.value;
  store.previewRoleId = ''; store.building = false;
  await loadPages().catch(() => {});
  const groups = groupPages(store.pages, store.myJobRoles.map(role => role.id));
  if (current && [...groups.mine, ...groups.shared].some(page => page.id === current)) showPage(current);
  else firstPage();
}
async function openArea(key) {
  sidebarOpen.value = false;
  if (key === area.value && !(key === 'data' && showRelations.value)) return;
  if (key === 'pages') {
    const target = store.pages.find(page => page.id === lastPageId.value) || landingPage(pageGroups.value) || (usingView.value ? null : store.pages[0]);
    if (target) await openPage(target.id);
    else if (await canLeaveView()) { leaveAll(); history.replaceState(null, '', location.pathname); pageId.value = ''; showMembers.value = false; showFlow.value = false; emptyPages.value = true; }
    return;
  }
  if (key === 'members') { await openMembers(); return; }
  if (key === 'inbox') { await openInbox(); return; }
  if (key === 'rules') { await openRules(); return; }
  const tableId = store.tables.some(t => t.id === (selectedTable.value?.id || lastTableId.value)) ? selectedTable.value?.id || lastTableId.value : firstMainTable(store.tables)?.id;
  if (key === 'flow') { if (tableId) await openFlow(tableId); else await goHome(); return; }
  if (tableId) await selectTable(tableId); else await goHome();
}
function leaveAll() { selectedTable.value = null; showRelations.value = false; showFlow.value = false; showMembers.value = false; showInbox.value = false; showRules.value = false; emptyPages.value = false; }
async function openRules() {
  sidebarOpen.value = false;
  if (!canBuild() || showRules.value) return;
  if (!await canLeaveView()) { restoreHash(); return; }
  if (!inboxSettings.value) await loadInbox();
  if (!inboxSettings.value) { firstPage(); return; }
  store.building = true;
  leaveAll(); pageId.value = ''; showRules.value = true;
  history.replaceState(null, '', '#rules');
}
async function loadInbox() {
  try { inboxSettings.value = (await api('/api/inbox/settings')).settings; } catch { inboxSettings.value = null; }
}
async function openInbox(itemId = '') {
  sidebarOpen.value = false;
  if (!showInbox.value && !await canLeaveView()) { restoreHash(); return; }
  if (!inboxSettings.value) await loadInbox();
  if (!inboxSettings.value) { firstPage(); return; }
  if (!store.previewRoleId) store.building = false;
  leaveAll(); pageId.value = ''; showInbox.value = true; inboxItemId.value = itemId;
  history.replaceState(null, '', itemId ? `#inbox-${itemId}` : '#inbox');
}
const inboxIdFromHash = () => location.hash.startsWith('#inbox-') ? location.hash.slice(7) : '';
// 頁面區還沒有任何頁面（管理者）：提示新增。
const emptyPages = ref(false);
async function openMembers() {
  sidebarOpen.value = false;
  if (showMembers.value || !canBuild()) return;
  if (!await canLeaveView()) { restoreHash(); return; }
  store.building = true;
  leaveAll(); pageId.value = ''; showMembers.value = true;
  history.replaceState(null, '', '#members');
}
async function openFlow(tableId) {
  if (!canBuild()) return;
  if (!(showFlow.value && selectedTable.value?.id === tableId) && !await canLeaveView()) { restoreHash(); return; }
  store.building = true;
  selectedTable.value = await api(`/api/tables/${tableId}`);
  store.tableCache[tableId] = selectedTable.value;
  showRelations.value = false; showMembers.value = false; pageId.value = ''; showFlow.value = true; emptyPages.value = false;
  history.replaceState(null, '', `#flow-${tableId}`);
}
// 資料表分頁：在「流程」區點別張表就看那張表的規則，在「資料」區就看表格。
function onTabSelect(tableId) {
  (showFlow.value ? openFlow(tableId) : selectTable(tableId)).catch(error => showToast(error.message, 'error'));
}
async function renameTable(name) {
  const table = selectedTable.value;
  if (!table) return;
  try {
    selectedTable.value = await api(`/api/tables/${table.id}`, { method: 'PATCH', body: { name, expectedVersion: table.version } });
    store.tableCache[table.id] = selectedTable.value;
    await loadTables();
    showToast(`已改名為「${name}」`);
  } catch (error) { showToast(error.message, 'error'); }
}
function openCreation() { dialog.value='create';sidebarOpen.value=false; }
function readInvite() {
  const fromUrl = new URLSearchParams(location.search).get('invite');
  if (fromUrl) sessionStorage.setItem(INVITE_STORAGE_KEY, fromUrl);
  return fromUrl || sessionStorage.getItem(INVITE_STORAGE_KEY) || '';
}

const inviteToken = ref(readInvite());
let authClient = null;

const pageTitle = computed(() => showDashboard.value ? store.pages.find(page => page.id === pageId.value)?.name || '頁面' : showRelations.value ? '關聯圖' : selectedTable.value?.name || store.user?.workspace?.name || '工作台');
const userName = computed(() => store.user?.displayName || store.user?.email || store.user?.id || '使用者');
const userRoleText = computed(() => [roleNames[store.role] || store.role, ...store.myJobRoles.map(role => role.name)].join(' · '));
const profile = { name: '', email: '' };

// #table-{表 Id}，打開一筆時是 #table-{表 Id}/{那一筆的 Id}（2026-12-01：重新整理、上一頁都回得到那一筆）。
function tableIdFromHash() {
  return location.hash.startsWith('#table-') ? location.hash.slice(7).split('/')[0] : '';
}
function recordIdFromHash() {
  return location.hash.startsWith('#table-') ? location.hash.slice(7).split('/')[1] || '' : '';
}
// 資料區打開的那一筆（表單頁）：跟網址同步。打開一筆或回到清單都記成一步（pushState），瀏覽器上一頁就回得去。
const routeRecordId = ref('');
function onRecordShown(recordId) {
  routeRecordId.value = recordId || '';
  const hash = `#table-${selectedTable.value?.id}${recordId ? `/${recordId}` : ''}`;
  if (selectedTable.value && location.hash !== hash) history.pushState(null, '', hash);
}
// #page-{id}：使用端的頁面；#edit-page-{id}：建置端編輯這一頁（管理者）。
function pageIdFromHash() {
  return location.hash.startsWith('#page-') ? location.hash.slice(6) : location.hash.startsWith('#edit-page-') ? location.hash.slice(11) : '';
}

async function selectTable(tableId, updateHash = true) {
  if (!canSeeTables() && !canBuild()) { firstPage(); return; }
  if ((selectedTable.value?.id !== tableId || showDashboard.value) && !await canLeaveView()) {
    restoreHash();
    return;
  }
  if (!canSeeTables()) store.building = true;
  selectedTable.value = await api(`/api/tables/${tableId}`);
  store.tableCache[tableId] = selectedTable.value;
  showRelations.value = false; pageId.value = ''; showFlow.value = false; showMembers.value = false; emptyPages.value = false;
  routeRecordId.value = updateHash ? '' : recordIdFromHash();
  if (updateHash) history.replaceState(null, '', `#table-${tableId}`);
  sidebarOpen.value = false;
}

async function openRelations(focusId = '') {
  if (!canSeeTables() && !canBuild()) { firstPage(); return; }
  const from = selectedTable.value?.id;
  if (!showRelations.value && !await canLeaveView()) {
    restoreHash();
    return;
  }
  if (!canSeeTables()) store.building = true;
  relationFocus.value = typeof focusId === 'string' && focusId ? focusId : (showRelations.value ? '' : from || '');
  if (!showRelations.value) selectedTable.value = null;
  showRelations.value = true; pageId.value = ''; showFlow.value = false; showMembers.value = false; emptyPages.value = false;
  sidebarOpen.value = false;
  history.replaceState(null, '', '#relations');
}

function showPage(id) {
  leaveAll(); pageId.value = id;
  history.replaceState(null, '', pageHash(id));
}
// 側欄分區：我的頁面、共用、其他職務（只有管理者）。預覽時當成只有那個職務。
const viewerRoleIds = computed(() => store.previewRoleId ? [store.previewRoleId] : store.myJobRoles.map(role => role.id));
const pageGroups = computed(() => groupPages(store.pages, viewerRoleIds.value));
const canArrangePages = computed(() => canManageSchema());
const membersEntry = computed(() => canManageSchema() && (store.authEnabled || !!store.user?.id));
// 使用端只列自己的頁面（我的頁面、共用）；建置端另列其他職務的頁面，並可新增、拖拉排序。
const pageSections = computed(() => [
  { key: 'mine', title: '我的頁面', pages: pageGroups.value.mine },
  { key: 'shared', title: '共用', pages: pageGroups.value.shared, add: true },
  ...(usingView.value ? [] : [{ key: 'others', title: '其他職務', pages: pageGroups.value.others, roles: true }]),
].filter(section => section.pages.length || (section.add && canArrangePages.value)));
const pageRoleNames = page => (page.roleIds || []).map(id => store.jobRoles.find(role => role.id === id)?.name).filter(Boolean).join('、');
// 成員（或預覽中）沒有任何頁面時，主畫面寫一行說明。
// 進入規則：先進「我的頁面」第一頁，沒有就進「共用」第一頁；都沒有時管理者回資料表首頁，成員看到一行說明。
function firstPage() {
  const first = landingPage(pageGroups.value);
  if (first) { showPage(first.id); return; }
  leaveAll(); pageId.value = '';
  // 工作區還沒有任何頁面時，管理者直接到建置的資料表首頁（從建表或範本開始）；
  // 其他情況（成員、或管理者的職務沒有頁面）停在「頁面」區說明。
  if (canBuild() && !store.pages.length) store.building = true;
  if (!canManageSchema()) emptyPages.value = true;
  history.replaceState(null, '', location.pathname);
}

// 管理者排頁面順序（整個工作區共用，存在後端）：在側欄拖拉，或在側欄的頁面上按 Alt＋↑↓。
const draggingPage = ref(''), dropTarget = ref('');
async function savePageOrder(ids) {
  const previous = store.pages;
  store.pages = ids.map(id => previous.find(page => page.id === id)).filter(Boolean);
  try {
    store.pages = await api('/api/dashboards/order', { method: 'PUT', body: { pageIds: ids } });
  } catch (error) {
    showToast(error.body?.code === 'page_order_changed' ? '頁面剛有變動，已重新載入' : error.message, 'error');
    await loadPages().catch(() => { store.pages = previous; });
  }
}
function dragPageStart(page, event) {
  draggingPage.value = page.id;
  event.dataTransfer.effectAllowed = 'move';
  event.dataTransfer.setData('text/plain', page.id);
}
function dropPage(page, event) {
  const moving = draggingPage.value;
  draggingPage.value = ''; dropTarget.value = '';
  if (!moving || moving === page.id) return;
  const box = event.currentTarget.getBoundingClientRect();
  savePageOrder(movePage(store.pages.map(item => item.id), moving, page.id, event.clientY > box.top + box.height / 2));
}
function nudgePage(section, page, delta) {
  const index = section.pages.findIndex(item => item.id === page.id), neighbor = section.pages[index + delta];
  if (!canArrangePages.value || !neighbor) return;
  savePageOrder(movePage(store.pages.map(item => item.id), page.id, neighbor.id, delta > 0));
}
async function loadPages() {
  store.pages = await api(`/api/dashboards${store.previewRoleId ? `?asRole=${store.previewRoleId}` : ''}`);
}
async function openPage(id) {
  sidebarOpen.value = false;
  if (!id || pageId.value === id) return;
  if (!await canLeaveView()) { restoreHash(); return; }
  if (!store.pages.some(page => page.id === id)) await loadPages().catch(() => {});
  showPage(id);
}
async function createPage() {
  sidebarOpen.value = false;
  if (!await canLeaveView()) { restoreHash(); return; }
  try {
    const taken = new Set(store.pages.map(page => page.name));
    let name = '新頁面';
    for (let i = 2; taken.has(name); i++) name = `新頁面 ${i}`;
    const created = await api('/api/dashboards', { method: 'POST', body: { name, widgets: [] } });
    await loadPages();
    showPage(created.id);
  } catch (error) { showToast(error.message, 'error'); }
}
// 存檔後重讀清單：順序以後端為準（成員的「第一個頁面」也照這個順序）。
function onPageSaved(saved) {
  const index = store.pages.findIndex(page => page.id === saved.id);
  if (index >= 0) store.pages.splice(index, 1, saved);
  loadPages().catch(() => {});
}
async function onPageDeleted() {
  await loadPages().catch(() => {});
  pageId.value = '';
  if (canManageSchema()) goHome(); else firstPage();
}
// 管理者「以〔職務〕預覽」：側欄只列這個職務的頁面，資料表依它的「也能開資料表」；頁面上不顯示編輯按鈕。
// 照進入規則直接跳到該職務的第一頁；結束預覽時留在原頁。
async function startPreview(roleId) {
  store.previewRoleId = roleId || '';
  try { await loadPages(); } catch (error) { showToast(error.message, 'error'); store.previewRoleId = ''; await loadPages().catch(() => {}); return; }
  if (store.previewRoleId || !store.pages.some(page => page.id === pageId.value)) firstPage();
  else showPage(pageId.value);
}

// 從關聯圖操作某張表的結構：先讀最新結構作為面板對象，畫面仍停在關聯圖。
async function useSchemaTable(tableId) {
  try {
    selectedTable.value = await api(`/api/tables/${tableId}`);
    store.tableCache[tableId] = selectedTable.value;
    return true;
  } catch (error) {
    showToast(error.message, 'error');
    return false;
  }
}
async function graphAddField(tableId, mode) {
  if (await useSchemaTable(tableId)) await openField(mode);
}
// 關聯圖拖拉：A 拖到 B → 打開 A 的「新增連結」，對象已選好 B（之後照一般建欄流程與驗證）。
async function graphLinkTo({ sourceId, targetId }) {
  if (await useSchemaTable(sourceId)) await openField('relation', targetId);
}
async function graphFieldSettings({ tableId, fieldId }) {
  if (!await useSchemaTable(tableId)) return;
  const field = selectedTable.value.fields.find(item => item.id === fieldId);
  if (field) openFieldSettings(field);
  else showToast('這個欄位已不存在，請重新整理關聯圖。', 'error');
}

async function canLeaveView() {
  if (showDashboard.value) {
    if (dashboardRef.value?.isBusy()) { showToast('儲存中，請稍候。'); return false; }
    if (dashboardRef.value?.hasDraft() && !await confirmAction('還沒儲存，確定離開？', '', '不儲存，離開')) return false;
  }
  if (dialog.value === 'create') { creationPanel.value?.requestClose(); return false; }
  if (dialog.value === 'field' || dialog.value === 'field-settings') {
    if (schemaWorking.value || schemaEditor.value?.hasDraft?.()) { schemaPanel.value?.requestClose(); return false; }
    dialog.value = null;
  }
  if (workspaceRef.value?.isBusy() || detailPanel.value?.isBusy() || flowRef.value?.isBusy()) { showToast('儲存中，請稍候。'); return false; }
  if (flowRef.value?.hasDraft() && !await confirmAction('規則還沒儲存，確定離開？', '', '不儲存，離開')) return false;
  if (detailPanel.value?.hasDraft() && !await confirmAction('還沒儲存，確定離開？', '', '不儲存，離開')) return false;
  detailTarget.value = null;
  return !workspaceRef.value?.hasViewDraft() || await confirmAction('離開目前資料表？', '還沒存的內容會放棄。', '放棄並離開');
}
async function goHome() {
  if (!await canLeaveView()) {
    restoreHash();
    return;
  }
  if (!canSeeTables()) { firstPage(); return; }
  leaveAll(); pageId.value = '';
  history.replaceState(null, '', location.pathname);
}

// 依網址決定畫面：#page-（使用）、#edit-page-（建置）、舊的 #dashboard（第一個頁面）、#relations、#table-；看不到資料表的人一律回到頁面。
// 建置端的網址（#edit-page-、#table-、#relations、#flow-、#members、#rules）只有管理者會進到建置。
async function route() {
  store.building = canBuild() && /^#(edit-page-|table-|relations|flow-|members|rules)/.test(location.hash);
  const page = pageIdFromHash();
  if (page) { showPage(page); return; }
  if (location.hash === '#dashboard') { firstPage(); return; }
  if (location.hash === '#members' && membersEntry.value) { leaveAll(); pageId.value = ''; showMembers.value = true; return; }
  if (location.hash === '#rules' && store.building && inboxSettings.value) { leaveAll(); pageId.value = ''; showRules.value = true; return; }
  if ((location.hash === '#inbox' || location.hash.startsWith('#inbox-')) && inboxSettings.value) { await openInbox(inboxIdFromHash()); return; }
  if (location.hash.startsWith('#flow-') && canManageSchema()) {
    const target = location.hash.slice(6);
    if (store.tables.some(table => table.id === target)) { await openFlow(target); return; }
  }
  if (canSeeTables()) {
    if (location.hash === '#relations') { leaveAll(); pageId.value = ''; showRelations.value = true; return; }
    const target = tableIdFromHash();
    if (target && store.tables.some(table => table.id === target)) { await selectTable(target, false); return; }
  }
  firstPage();
}

async function refreshTables(selectId) {
  await loadTables();
  if (selectId && store.tables.some(table => table.id === selectId)) await selectTable(selectId, false);
  else await route();
}

async function loadWorkspaces() {
  if (!store.authEnabled && !store.multiWorkspace) {
    store.workspaces = [{ id: 'local', name: '本機工作區', role: 'admin', isPersonal: true }];
    return;
  }
  const [workspaces, deleted] = await Promise.all([api('/api/workspaces'), api('/api/workspaces/deleted').catch(() => [])]);
  store.workspaces = workspaces;
  store.deletedWorkspaces = deleted;
}

async function afterWorkspaceReady() {
  await loadWorkspaces();
  await Promise.all([loadJobRoles(), loadPages(), loadInbox()]);
  await refreshTables();
  screen.value = 'app';
}

async function acceptInvite() {
  if (!inviteToken.value || !store.authEnabled) return;
  const token = inviteToken.value;
  sessionStorage.removeItem(INVITE_STORAGE_KEY);
  inviteToken.value = '';
  try {
    const workspace = await api('/api/invitations/accept', { method: 'POST', body: { token } });
    localStorage.setItem(WORKSPACE_STORAGE_KEY, workspace.id);
    useWorkspace(workspace.id);
    store.currentWorkspaceId = workspace.id;
    history.replaceState({}, document.title, location.pathname);
    showToast(`已加入「${workspace.name}」`);
  } catch (error) {
    showToast(error.message, 'error');
  }
}

async function initialize() {
  try {
    const config = await fetch('/api/auth/config').then(response => {
      if (!response.ok) throw new Error('無法取得登入設定');
      return response.json();
    });
    store.authEnabled = Boolean(config.enabled);
    if (!config.enabled) {
      // 免登入：後端決定身分（沒帶測試身分就是管理者）；讀不到時當作本機管理者。
      // 驗證環境可切換工作區：沿用上次選的，已經進不去（例如被刪除）就回到預設工作區。
      store.multiWorkspace = Boolean(config.workspaces);
      store.demoIdentities = Boolean(config.demoIdentities);
      if (store.multiWorkspace) useWorkspace(localStorage.getItem(WORKSPACE_STORAGE_KEY));
      try {
        await refreshSignedInUser();
      } catch (error) {
        if (store.multiWorkspace && error.status === 403) {
          localStorage.removeItem(WORKSPACE_STORAGE_KEY);
          useWorkspace(null);
          await refreshSignedInUser();
        } else store.role = 'admin';
      }
      await afterWorkspaceReady();
      return;
    }

    authClient = authgear;
    await authClient.configure({
      endpoint: config.endpoint,
      clientID: config.clientId,
      sessionType: 'refresh_token',
    });
    useAuthClient(authClient);

    if (new URLSearchParams(location.search).has('code')) {
      await authClient.finishAuthentication();
      history.replaceState({}, document.title, `${location.pathname}${location.hash}`);
    }

    if (authClient.sessionState !== 'AUTHENTICATED') {
      screen.value = 'login';
      return;
    }

    await authClient.fetchUserInfo().then(info => {
      profile.name = `${info?.name || ''}`.trim();
      profile.email = `${info?.email || ''}`.trim();
    });
    store.currentWorkspaceId = localStorage.getItem(WORKSPACE_STORAGE_KEY);
    useWorkspace(store.currentWorkspaceId);
    try {
      store.user = await api('/api/auth/me');
    } catch (error) {
      if (error.status !== 403 || !store.currentWorkspaceId) throw error;
      store.currentWorkspaceId = null;
      localStorage.removeItem(WORKSPACE_STORAGE_KEY);
      useWorkspace(null);
      store.user = await api('/api/auth/me');
    }
    store.currentWorkspaceId = store.user.workspace.id;
    localStorage.setItem(WORKSPACE_STORAGE_KEY, store.currentWorkspaceId);
    useWorkspace(store.currentWorkspaceId);
    store.role = store.user.roles?.[0] || store.user.workspace.role;
    await acceptInvite();
    await refreshSignedInUser();
    await fillDisplayName();
    await refreshSignedInUser();
    await afterWorkspaceReady();
  } catch (error) {
    authError.value = error.message;
    screen.value = 'login';
  }
}

async function refreshSignedInUser() {
  store.user = await api('/api/auth/me');
  store.currentWorkspaceId = store.user.workspace.id;
  useWorkspace(store.currentWorkspaceId);
  store.role = store.user.roles?.[0] || store.user.workspace.role;
  store.myJobRoles = store.user.jobRoles || [];
  store.canOpenTables = store.user.canOpenTables !== false;
}

async function fillDisplayName() {
  if (store.user?.displayName) return;
  const candidate = profile.name || profile.email;
  if (!candidate || !store.currentWorkspaceId) return;
  await api(`/api/workspaces/${store.currentWorkspaceId}/members/me/display-name`, {
    method: 'PUT',
    body: { displayName: candidate },
  });
}

async function login() {
  authBusy.value = true;
  try {
    await authClient.startAuthentication({ redirectURI: `${location.origin}/`, prompt: 'login' });
  } catch (error) {
    authError.value = error.message;
    authBusy.value = false;
  }
}

async function logout() {
  if (!await canLeaveView()) return;
  workspaceRef.value?.allowViewUnload(true);
  dashboardRef.value?.allowUnload(true);
  try {
    await authClient.logout({ redirectURI: `${location.origin}/` });
    location.assign('/');
  } catch (error) {
    workspaceRef.value?.allowViewUnload(false);
    showToast(error.message, 'error');
  }
}

// 驗證環境（5090，免登入）的示範身分：老闆＝預設身分（管理者，職務老闆），業務、倉管、出貨是這個工作區的可編輯成員（同名職務）。
// 切換＝設定 X-Test-User Cookie 後重新整理，後端照那個人的真實權限回應。正式環境（登入模式）沒有這個選單，後端也不接受。
const demoIdentities = [
  { key: 'boss', label: '老闆（管理者）', userId: '' },
  { key: 'sales', label: '業務（可編輯）', userId: 'demo-sales' },
  { key: 'warehouse', label: '倉管（可編輯）', userId: 'demo-warehouse' },
  { key: 'shipping', label: '出貨（可編輯）', userId: 'demo-shipping' },
];
const currentDemo = computed(() => demoIdentities.find(item => item.userId && item.userId === store.user?.id)?.key || 'boss');
async function switchDemo(event) {
  const target = demoIdentities.find(item => item.key === event.target.value);
  if (!target || target.key === currentDemo.value || !await canLeaveView()) { event.target.value = currentDemo.value; return; }
  try {
    if (target.userId && isAdmin()) await api('/api/demo/identities', { method: 'POST' });
  } catch (error) { showToast(error.message, 'error'); event.target.value = currentDemo.value; return; }
  document.cookie = target.userId ? `X-Test-User=${target.userId}; path=/; SameSite=Strict` : 'X-Test-User=; path=/; max-age=0; SameSite=Strict';
  workspaceRef.value?.allowViewUnload(true);
  dashboardRef.value?.allowUnload(true);
  location.assign('/');
}

async function switchWorkspace(id) {
  if (!await canLeaveView()) {
    const picker = document.getElementById('workspace-select');
    if (picker) picker.value = store.currentWorkspaceId;
    return;
  }
  workspaceRef.value?.allowViewUnload(true);
  localStorage.setItem(WORKSPACE_STORAGE_KEY, id);
  location.assign('/');
}

// 刪除目前的工作區（可還原），之後回到自己的個人工作區。
async function deleteWorkspace() {
  const current = store.workspaces.find(workspace => workspace.id === store.currentWorkspaceId);
  if (!current || !await confirmAction(`刪除「${current.name}」？`, '所有成員都會看不到，可在「已刪除的工作區」還原。', '刪除')) return;
  if (!await canLeaveView()) return;
  try {
    await api(`/api/workspaces/${current.id}`, { method: 'DELETE' });
    const next = store.workspaces.find(workspace => workspace.isPersonal) || store.workspaces.find(workspace => workspace.id !== current.id);
    if (next) localStorage.setItem(WORKSPACE_STORAGE_KEY, next.id);
    else localStorage.removeItem(WORKSPACE_STORAGE_KEY);
    workspaceRef.value?.allowViewUnload(true);
    dashboardRef.value?.allowUnload(true);
    location.assign('/');
  } catch (error) {
    showToast(error.message, 'error');
  }
}

async function createWorkspace() {
  try {
    const workspace = await api('/api/workspaces', { method: 'POST', body: { name: workspaceName.value.trim() } });
    localStorage.setItem(WORKSPACE_STORAGE_KEY, workspace.id);
    if (workspaceSeed.value) {
      useWorkspace(workspace.id);
      await api('/api/demo/orders', { method: 'POST' });
    }
    location.assign('/');
  } catch (error) {
    showToast(error.message, 'error');
  }
}

async function onCreated(table) {
  // 範本附了頁面（例如進銷存）：建好後照進入規則打開頁面，看得到分工。
  const pagesBefore = store.pages.length;
  await Promise.all([loadPages().catch(() => {}), loadInbox()]);
  if (store.pages.length > pagesBefore) {
    dialog.value = null;
    store.tableCache[table.id] = table;
    showToast(`已建立「${table.name}」等資料表與頁面`);
    await loadTables().catch(() => {});
    if (await canLeaveView()) firstPage();
    return;
  }
  dialog.value=null;
  store.tableCache[table.id]=table;
  if (!store.tables.some(t=>t.id===table.id)) store.tables.push(table);
  showToast(`已建立「${table.name}」`);
  try {
    if (await canLeaveView()) {
      selectedTable.value=table;
      history.replaceState(null, '', `#table-${table.id}`);
    }
    await loadTables();
  } catch(error) { showToast(`資料已建立，清單更新失敗：${error.message}`, 'error'); }
}

function openFieldSettings(field) {
  resetSchemaFeedback();
  editingField.value = field;
  dialog.value = 'field-settings';
}

async function renameField(label) {
  const table = selectedTable.value;
  const field = editingField.value;
  if (!table || !field || !label) return;
  try {
    // 只改顯示名稱。Field Key 建立後不能改，已存的 Record JSON 仍用原來的鍵。
    selectedTable.value = await api(`/api/tables/${table.id}/fields/${field.id}`, {
      method: 'PATCH',
      body: { label, expectedVersion: table.version },
    });
    store.tableCache[table.id] = selectedTable.value;
    dialog.value = null;
    editingField.value = null;
    showToast('名稱已更新');
    await loadTables();
  } catch (error) {
    schemaFailure(error);
  }
}

async function setDisplayField(fieldId) {
  const table = selectedTable.value;
  const field = table?.fields.find(item => item.id === (fieldId || editingField.value?.id));
  if (!table || !field) return;
  try {
    selectedTable.value = await api(`/api/tables/${table.id}`, {
      method: 'PATCH',
      body: { expectedVersion: table.version, displayFieldId: field.id },
    });
    store.tableCache[table.id] = selectedTable.value;
    dialog.value = null;
    showToast(`「${field.label}」設為名稱欄：別的表連到「${table.name}」時顯示這欄`);
    await loadTables();
    workspaceRef.value?.reloadRecords();
  } catch (error) {
    schemaFailure(error);
  }
}

// 連結欄的欄位設定：對既有連結補勾自動帶入欄位，沿用批次建欄（同一交易）。
async function addLookups(fields) {
  await createField({ batch: true, fields });
  // 帶入值在讀取時算出，重新讀資料才看得到。
  workspaceRef.value?.reloadRecords();
}

async function changeFormula(expression) {
  const table = selectedTable.value;
  const field = editingField.value;
  if (!table || !field) return;
  reorderBusy.value = true;
  try {
    const result = await api(`/api/tables/${table.id}/fields/${field.id}/formula`, {
      method: 'PUT',
      body: { expression, expectedVersion: table.version },
    });
    selectedTable.value = result.table;
    store.tableCache[table.id] = result.table;
    dialog.value = null;
    showToast(`已更新「${field.label}」的公式，重算了 ${result.recomputed} 筆資料`);
    await loadTables();
    workspaceRef.value?.reloadRecords();
  } catch (error) {
    schemaFailure(error);
  } finally {
    reorderBusy.value = false;
  }
}

async function changeDecimals(decimals) {
  const table = selectedTable.value;
  const field = editingField.value;
  if (!table || !field) return;
  try {
    const result = await api(`/api/tables/${table.id}/fields/${field.id}/decimals`, {
      method: 'PUT',
      body: { decimals, expectedVersion: table.version },
    });
    selectedTable.value = result.table;
    store.tableCache[table.id] = result.table;
    editingField.value = result.table.fields.find(item => item.id === field.id) || null;
    showToast(`「${field.label}」${decimals == null ? '不限小數位數' : decimals === 0 ? '取到整數' : `取到 ${decimals} 位小數`}，重算了 ${result.recomputed} 筆`);
    await loadTables();
    workspaceRef.value?.reloadRecords();
  } catch (error) {
    schemaFailure(error);
  }
}

// 改類型：後端逐筆轉換既有資料（同一交易）；轉不過去的值在使用者看過試算後才清空。
async function convertField({ type, clearInvalid }) {
  const table = selectedTable.value;
  const field = editingField.value;
  if (!table || !field) return;
  try {
    const result = await api(`/api/tables/${table.id}/fields/${field.id}/convert`, {
      method: 'POST',
      body: { type, expectedVersion: table.version, clearInvalid },
    });
    selectedTable.value = result.table;
    store.tableCache[table.id] = result.table;
    dialog.value = null;
    editingField.value = null;
    showToast(`「${field.label}」已改成${fieldTypeNames[type]}${result.failed ? `，清空 ${result.failed} 筆` : ''}`);
    await loadTables();
    workspaceRef.value?.reloadRecords();
  } catch (error) {
    schemaFailure(error.body?.code === 'field_in_use' ? { ...error, message: usageText(error.body.usages), body: error.body } : error);
  }
}

async function updateRules(payload) {
  const table = selectedTable.value;
  const field = editingField.value;
  if (!table || !field) return;
  try {
    selectedTable.value = await api(`/api/tables/${table.id}/fields/${field.id}`, {
      method: 'PATCH',
      body: { ...payload, expectedVersion: table.version },
    });
    store.tableCache[table.id] = selectedTable.value;
    editingField.value = selectedTable.value.fields.find(item => item.id === field.id) || null;
    showToast(`「${field.label}」的規則已更新`);
    await loadTables();
    workspaceRef.value?.reloadRecords();
  } catch (error) {
    schemaFailure(error);
  }
}

// 把這個欄位的類型、必填與選項存成常用欄位，之後在「＋ → 一般欄位」一點就加。
async function saveFieldPreset() {
  const field = editingField.value;
  if (!field) return;
  try {
    await api('/api/field-presets', { method: 'POST', body: {
      label: field.label, type: field.type, required: !!field.required,
      numberMode: field.type === 'number' ? field.numberMode : undefined,
      options: field.type === 'singleSelect' ? field.options.filter(option => option.isActive).map(option => option.label) : undefined,
    } });
    showToast(`已存成常用欄位「${field.label}」`);
  } catch (error) {
    schemaFailure(error);
  }
}

async function deleteFieldFromSettings() {
  const field = editingField.value;
  dialog.value = null;
  await deleteField(field);
}

async function onDetailCreated(child) {
  dialog.value = null;
  showToast(`已建立子表格「${child.name}」，打開一筆資料就能填`);
  store.tableCache[child.id] = child;
  await loadTables();
}

async function reorderFields(fieldIds) {
  const table = selectedTable.value;
  if (!table || reorderBusy.value) return;
  reorderBusy.value = true;
  try {
    selectedTable.value = await api(`/api/tables/${table.id}/fields/reorder`, {
      method: 'POST',
      body: { fieldIds, expectedVersion: table.version },
    });
    store.tableCache[table.id] = selectedTable.value;
    showToast('欄位順序已更新');
    await loadTables();
  } catch (error) {
    if (dialog.value === 'field-settings') { schemaFailure(error); return; }
    showToast(error.message, 'error');
    try {
      selectedTable.value = await api(`/api/tables/${table.id}`);
      store.tableCache[table.id] = selectedTable.value;
    } catch {
      // 還原失敗時維持目前畫面，使用者可再整理。
    }
  } finally {
    reorderBusy.value = false;
  }
}

async function removeField(table, fieldId) {
  return api(
    `/api/tables/${table.id}/fields/${fieldId}?expectedVersion=${table.version}`,
    { method: 'DELETE' },
  );
}

async function deleteField(field) {
  const table = selectedTable.value;
  if (!table || !field) return;
  const dependents = table.fields.filter(item =>
    item.type === 'lookup' && item.lookupSourceFieldId === field.id);
  if (field.type === 'link' && dependents.length) {
    const names = dependents.map(item => `「${item.label}」`).join('、');
    const confirmed = await confirmAction(
      `無法直接刪除「${field.label}」`,
      `目前這些欄位正依賴此連結：${names}。要連同它們一起刪除嗎？`,
      '連同依賴欄位一起刪除',
    );
    if (!confirmed) return;
    try {
      let current = table;
      for (const dependent of dependents) current = await removeField(current, dependent.id);
      selectedTable.value = await removeField(current, field.id);
      store.tableCache[table.id] = selectedTable.value;
      showToast(`已刪除「${field.label}」，連同自動出現的欄位`);
      await loadTables();
      workspaceRef.value?.reloadRecords();
    } catch (error) {
      showToast(error.message, 'error');
      try {
        selectedTable.value = await api(`/api/tables/${table.id}`);
      } catch {
        // 畫面維持原狀，使用者可重新整理。
      }
    }
    return;
  }
  const confirmed = await confirmAction(
    `刪除欄位「${field.label}」？`,
    '這個欄位會移除，已經填過的內容也會一併刪除。',
  );
  if (!confirmed) return;
  try {
    selectedTable.value = await removeField(table, field.id);
    store.tableCache[table.id] = selectedTable.value;
    showToast(`已刪除欄位「${field.label}」`);
    await loadTables();
    workspaceRef.value?.reloadRecords();
  } catch (error) {
    showToast(error.message, 'error');
  }
}

async function createField(payload) {
  try {
    let table = selectedTable.value;
    if (payload.batch) {
      selectedTable.value = await api(`/api/tables/${table.id}/fields/batch`, {
        method: 'POST',
        body: { expectedVersion: table.version, fields: payload.fields },
      });
      store.tableCache[table.id] = selectedTable.value;
      dialog.value = null;
      const link = payload.fields.find(field => field.type === 'link');
      const synced = payload.fields.filter(field => field.type === 'lookup').map(field => field.label);
      if (link && synced.length) showToast(`已建立「${link.label}」`);
      else if (synced.length) showToast(`已同步顯示${synced.join('、')}`);
      else if (link) showToast(`已新增欄位「${link.label}」`);
      else showToast(`已新增 ${payload.fields.length} 個欄位：${payload.fields.map(field => field.label).join('、')}`);
      await loadTables();
      return;
    }
    selectedTable.value = await api(`/api/tables/${table.id}/fields`, { method: 'POST', body: payload });
    dialog.value = null;
    showToast(`已新增欄位「${payload.label}」`);
    await loadTables();
  } catch (error) { schemaFailure(error); }
}

// 打開一筆（頁面、收件匣、表格的連結格）：單筆永遠只有一層，不疊側欄。
// 在資料區就在右欄打開（麵包屑回去）；其他地方整頁換成那一筆，上方「← 回到…」回去。
async function openLinkedRecord(payload) {
  if (!payload?.tableId || !payload?.recordId) return;
  if (area.value === 'data' && workspaceRef.value) { await workspaceRef.value.openTarget(payload); return; }
  if (detailPanel.value?.isBusy()) { showToast('儲存中，請稍候。'); return; }
  if (detailTarget.value && detailPanel.value) { detailPanel.value.open(payload); return; }
  detailTarget.value = payload;
  window.scrollTo({ top: 0 });
}
const recordBackLabel = computed(() => area.value === 'inbox' ? '回到收件匣' : area.value === 'rules' ? '回到說法規則'
  : showDashboard.value ? `回到「${store.pages.find(page => page.id === pageId.value)?.name || '頁面'}」` : '回到上一頁');
function onDetailChanged() {
  store.linkedRevision += 1;
  workspaceRef.value?.reloadRecords();
}

async function deleteTable() {
  if (!await confirmAction(`刪除「${selectedTable.value.name}」？`, '這張表和裡面的資料都會移除。')) return;
  try {
    await api(`/api/tables/${selectedTable.value.id}?expectedVersion=${selectedTable.value.version}`, { method: 'DELETE' });
    showToast('資料表已刪除');
    await loadTables();
    selectedTable.value = null;
    // 留在「資料」區，打開剩下的第一張表。
    if (store.tables[0]) await selectTable(firstMainTable(store.tables).id); else await goHome();
  } catch (error) {
    showToast(error.message, 'error');
  }
}

async function openField(mode, targetId = '') {
  // 一般入口不帶參數時回到「一般欄位」；重新讀取按鈕傳入事件物件時保留原本類型。
  if (mode === undefined) fieldMode.value = 'batch';
  else if (typeof mode === 'string') fieldMode.value = mode;
  if (typeof mode === 'string' || mode === undefined) fieldTarget.value = typeof targetId === 'string' ? targetId : '';
  resetSchemaFeedback(); dialog.value = 'field'; schemaLoading.value = true;
  try {
    const page = await api(`/api/tables/${selectedTable.value.id}/records?page=1&pageSize=1`);
    hasRecords.value = page.totalCount > 0;
  } catch (error) { schemaError.value = error.message; schemaUnavailable.value = true; }
  finally { schemaLoading.value = false; }
}

function onHash() {
  const page = pageIdFromHash();
  if (page) {
    const editing = location.hash.startsWith('#edit-page-') && canBuild();
    if (!store.previewRoleId && editing !== store.building) {
      if (editing) enterBuild('page', page);
      else { store.building = false; showPage(page); }
      return;
    }
    openPage(page); return;
  }
  if (location.hash === '#rules') { openRules(); return; }
  if (location.hash === '#members') { openMembers(); return; }

  if (location.hash === '#dashboard') { openPage(store.pages[0]?.id); return; }
  if (location.hash === '#relations') { if (!showRelations.value) openRelations(); return; }
  if (location.hash === '#inbox' || location.hash.startsWith('#inbox-')) { detailTarget.value = null; openInbox(inboxIdFromHash()); return; }
  const id = tableIdFromHash();
  if (id && id !== selectedTable.value?.id) selectTable(id, false).catch(error => showToast(error.message, 'error'));
  else if (id) routeRecordId.value = recordIdFromHash();
  if (!id) goHome();
}

onMounted(() => {
  initialize();
  window.addEventListener('hashchange', onHash);
});
onUnmounted(() => window.removeEventListener('hashchange', onHash));
</script>

<template>
  <AuthGate
    v-if="screen === 'login'"
    :error="authError"
    :busy="authBusy"
    :has-invite="Boolean(inviteToken)"
    @login="login" />

  <div v-else-if="screen === 'loading'" class="auth-gate d-flex align-items-center justify-content-center">
    <p class="text-secondary">正在確認登入狀態…</p>
  </div>

  <div v-else class="app-shell" :class="{ 'with-pages': area === 'pages', building: !usingView }">
    <header class="appbar">
      <button v-if="area === 'pages'" class="mobile-menu" aria-label="開啟頁面清單" type="button" @click="sidebarOpen = !sidebarOpen"><AppIcon name="menu" :size="20" /></button>
      <a class="brand" href="/" @click.prevent="openArea('pages')"><span class="brand-mark">T</span><span class="brand-name">TableMint</span></a>
      <WorkspaceSwitcher
        v-if="store.authEnabled || store.multiWorkspace"
        @change="switchWorkspace"
        @create="dialog = 'workspace'"
        @delete="deleteWorkspace"
        @deleted="dialog = 'deleted-workspaces'" />
      <span v-if="!usingView" class="build-badge">管理</span>
      <nav v-if="areas.length > 1" class="area-tabs" aria-label="區域">
        <button v-for="item in areas" :key="item.key" type="button" class="area-tab" :class="{ active: area === item.key }"
          :aria-current="area === item.key ? 'page' : undefined" @click="openArea(item.key)">{{ item.label }}</button>
      </nav>
      <div class="topbar-actions">
        <label v-if="store.demoIdentities" class="demo-identity" title="驗證環境才有：切換示範身分，看到的是那個人的真實權限">
          <span>示範身分</span>
          <select class="form-select form-select-sm" :value="currentDemo" @change="switchDemo">
            <option v-for="item in demoIdentities" :key="item.key" :value="item.key">{{ item.label }}</option>
          </select>
        </label>

        <button v-if="canBuild() && !store.building" class="btn btn-sm btn-outline-secondary build-toggle" type="button" title="頁面編輯、資料表、流程與規則、成員與職務" @click="enterBuild(pageId ? 'page' : 'pages', pageId)"><AppIcon name="sliders" /> 管理</button>
        <button v-else-if="canBuild()" class="btn btn-sm btn-mint build-toggle" type="button" @click="leaveBuild"><AppIcon name="check" /> 回到使用</button>
        <button class="appbar-help" type="button" @click="helpOpen = true"><AppIcon name="help" /> <span>{{ usingView ? '使用說明' : '管理說明' }}</span></button>
        <div v-if="store.user?.id" class="user-chip" :title="userRoleText">
          <span class="user-avatar">{{ userName.trim().charAt(0).toUpperCase() }}</span>
          <span><b>{{ userName }}</b><small>{{ userRoleText }}</small></span>
        </div>
        <button v-if="store.authEnabled" class="btn btn-link" type="button" @click="logout">登出</button>
      </div>
    </header>

    <button v-if="sidebarOpen" class="sidebar-backdrop" type="button" aria-label="關閉選單" @click="sidebarOpen = false"></button>
    <aside v-if="area === 'pages'" class="sidebar" :class="{ open: sidebarOpen }" aria-label="頁面">
      <template v-for="section in pageSections" :key="section.key">
        <div class="sidebar-heading">
          <span>{{ section.title }}</span>
          <button v-if="section.add && canArrangePages" class="icon-button" type="button" aria-label="新增頁面" title="新增頁面" @click="createPage"><AppIcon name="plus" /></button>
        </div>
        <nav class="table-list page-list" :aria-label="section.title">
          <a v-for="page in section.pages" :key="page.id" class="table-link" :class="{ active: page.id === pageId, 'drop-before': dropTarget === page.id }"
            :aria-current="page.id === pageId ? 'page' : undefined" :href="pageHash(page.id)" :draggable="canArrangePages"
            :title="canArrangePages ? '拖拉可排順序' : undefined" @click.prevent="openPage(page.id)"
            @dragstart="dragPageStart(page, $event)" @dragend="draggingPage = ''; dropTarget = ''"
            @dragover.prevent="dropTarget = draggingPage ? page.id : ''" @dragleave="dropTarget = ''" @drop.prevent="dropPage(page, $event)"
            @keydown.alt.up.prevent="nudgePage(section, page, -1)" @keydown.alt.down.prevent="nudgePage(section, page, 1)">{{ page.name }}<small v-if="section.roles" class="page-roles">{{ pageRoleNames(page) }}</small></a>
          <div v-if="!section.pages.length" class="text-secondary small px-2 py-2">還沒有頁面</div>
        </nav>
      </template>
      <div v-if="!pageSections.length" class="text-secondary small px-3 py-2">還沒有頁面</div>
    </aside>

    <main class="workspace" :class="`area-${area}`">
      <div v-if="previewRole" class="preview-bar" role="status">
        <span>以「{{ previewRole.name }}」預覽</span>
        <button type="button" class="btn btn-sm btn-outline-secondary" @click="startPreview('')">結束預覽</button>
      </div>
      <RecordPane v-if="detailTarget" ref="detailPanel" class="page-record panel-card" :target="detailTarget" :back-label="recordBackLabel"
        @back="detailTarget = null" @cancel="detailTarget = null" @changed="onDetailChanged" />
      <div v-show="!detailTarget" class="area-body">
      <template v-if="area === 'pages'">
        <h1 v-if="showDashboard" class="area-title">{{ pageTitle }}</h1>
        <div v-else-if="!canManageSchema() && canBuild()" class="home-panel dash-empty">
          <p>你的職務還沒有頁面。</p>
          <button type="button" class="btn btn-outline-secondary" @click="enterBuild('pages')">到管理設定頁面</button>
        </div>
        <div v-else-if="!canManageSchema()" class="home-panel dash-empty"><p>還沒有你的頁面，請管理者設定。</p></div>
        <div v-else class="home-panel dash-empty">
          <p>還沒有頁面。頁面是給倉管、出貨這些角色每天打開的畫面。</p>
          <button type="button" class="btn btn-mint" @click="createPage"><AppIcon name="plus" /> 新增頁面</button>
        </div>
        <DashboardPage v-if="showDashboard" ref="dashboardRef" :page-id="pageId" :preview-role-id="store.previewRoleId"
          @saved="onPageSaved" @deleted="onPageDeleted" @open-record="openLinkedRecord" @preview="startPreview" @open-members="openMembers"
          @edit="enterBuild('page', pageId)" @open-inbox="openInbox()" />
      </template>
      <template v-else-if="area === 'rules'">
        <h1 class="area-title">說法規則</h1>
        <InboxArea :settings="inboxSettings" mode="rules" @select="openInbox($event)" @open-record="openLinkedRecord" />
      </template>

      <template v-else-if="area === 'inbox'">
        <h1 class="area-title">收件匣</h1>
        <InboxArea :settings="inboxSettings" :item-id="inboxItemId" @select="openInbox($event)" @open-record="openLinkedRecord" />
      </template>
      <template v-else-if="area === 'members'">
        <h1 class="area-title">成員與職務</h1>
        <MembersPanel />
      </template>
      <template v-else>
        <div v-if="canSeeTables()" class="data-shell">
          <TableTabs :tables="store.tables" :selected-id="selectedTable?.id || ''" :can-manage="canManageSchema()" :can-edit="canEditRecords()"
            :relations="showRelations" :show-relations="!showFlow" :mode="showFlow ? 'flow' : 'data'"
            @select="onTabSelect" @create="openCreation" @relations="openRelations()" @rename="renameTable"
            @import="workspaceRef?.openImport()" @export="workspaceRef?.exportTable()" @recycle="workspaceRef?.openRecycle()"
            @flow="openFlow(selectedTable.id)" @data="selectTable(selectedTable.id)" @delete="deleteTable" />
          <div class="data-main">
          <RelationGraph v-if="showRelations" :focus-id="relationFocus" @open-table="selectTable" @create="openCreation"
            @add-link="graphAddField($event, 'relation')" @add-detail="graphAddField($event, 'detail')" @field-settings="graphFieldSettings" @link-to="graphLinkTo" />
          <WelcomePanel v-else-if="!selectedTable" @create="openCreation" @open="selectTable" />
          <section v-else-if="showFlow" class="flow-area" :aria-label="`${selectedTable.name}的規則與簽核`">
            <FlowMap :current-table-id="selectedTable.id" :version="flowVersion" @open-table="openFlow($event)" />
            <AutomationPanel ref="flowRef" active :table="selectedTable" @open-table="openFlow($event)" @rules-changed="flowVersion++"
              @table-updated="selectedTable = $event; store.tableCache[$event.id] = $event; loadTables(); flowVersion++" />
          </section>
          <TableWorkspace
            v-else
            ref="workspaceRef"
            :table="selectedTable"
            :route-record-id="routeRecordId"
            @record-shown="onRecordShown"
            @table-updated="selectedTable = $event; store.tableCache[$event.id] = $event; loadTables()"
            @set-display="setDisplayField($event)"
            @create-field="openField"
            @rename-field="openFieldSettings"
            @delete-field="deleteField"
            @reorder-fields="reorderFields"
            @open-dashboard="openPage($event)"
            @records-changed="hasRecords = true" />
          </div>
        </div>
      </template>
      </div>
    </main>
  </div>

  <CreatePanel v-if="dialog === 'create'" ref="creationPanel" @close="dialog=null" @created="onCreated" />

  <ModalDialog v-if="dialog === 'workspace'" title="建立工作區" @close="dialog = null">
    <form @submit.prevent="createWorkspace">
      <label class="form-field">
        <span>工作區名稱 <b>*</b></span>
        <input v-model="workspaceName" class="form-control" required maxlength="200" placeholder="例如：畢業專題組">
      </label>
      <label class="required-check mt-3">
        <input v-model="workspaceSeed" type="checkbox">
        <span>建立後帶入訂單範例</span>
      </label>
      <div class="d-flex justify-content-end gap-2 mt-3">
        <button class="btn btn-link" type="button" @click="dialog = null">取消</button>
        <button class="btn btn-mint" type="submit">建立工作區</button>
      </div>
    </form>
  </ModalDialog>

  <SchemaPanel v-if="dialog === 'field' || dialog === 'field-settings'" ref="schemaPanel"
    :title="dialog === 'field' ? (fieldMode === 'detail' ? '建立子表格' : fieldMode === 'relation' ? '連結其他資料表' : '新增欄位') : `欄位設定：${editingField.label}`"
    :dirty="!!schemaEditor?.hasDraft?.()" :busy="schemaWorking" @close="dialog = null">
    <p v-if="schemaLoading" role="status">正在讀取資料表…</p>
    <div v-if="schemaError" class="alert alert-danger" role="alert">
      {{ schemaError }}
      <template v-if="schemaConflict">
        <p>草稿已保留。載入最新結構後，請檢查內容再儲存。</p>
        <button type="button" class="btn btn-outline-danger" :disabled="schemaBusy" @click="reloadSchema">載入最新結構並保留草稿</button>
      </template>
      <button v-else-if="schemaUnavailable && dialog === 'field'" type="button" class="btn btn-link" @click="openField">重新讀取</button>
    </div>
    <fieldset v-if="!schemaLoading && !(schemaUnavailable && dialog === 'field')" :disabled="schemaWorking || schemaConflict || schemaUnavailable" class="schema-content">
      <FieldSettingsDialog v-if="dialog === 'field-settings'" :key="editingField.id" ref="schemaEditor"
        :table="selectedTable" :field="selectedTable.fields.find(item => item.id === editingField.id) || editingField" :busy="schemaBusy || reorderBusy"
        @rename="runSchemaAction(renameField, $event)" @set-display="runSchemaAction(setDisplayField, $event)" @add-lookups="runSchemaAction(addLookups, $event)"
        @open-table="dialog = null; selectTable($event).catch(error => showToast(error.message, 'error'))"
        @open-field="openFieldSettings($event)"
        @change-formula="runSchemaAction(changeFormula, $event)" @remove="deleteFieldFromSettings"
        @change-decimals="runSchemaAction(changeDecimals, $event)" @convert="runSchemaAction(convertField, $event)"
        @update-rules="runSchemaAction(updateRules, $event)" @save-preset="runSchemaAction(saveFieldPreset)" />
      <AddFieldDialog v-else ref="schemaEditor" :table="selectedTable" :initial-mode="fieldMode" :initial-target-id="fieldTarget" :has-records="hasRecords" :busy="schemaBusy"
        @save="runSchemaAction(createField, $event)" @detail-created="onDetailCreated" @close="schemaPanel.requestClose()" />
    </fieldset>
  </SchemaPanel>

  <HelpPanel v-if="helpOpen" :building="!usingView" @close="helpOpen = false" />


  <ModalDialog v-if="dialog === 'deleted-workspaces'" title="已刪除的工作區" @close="dialog = null">
    <DeletedWorkspaces @changed="loadWorkspaces().then(() => { if (!store.deletedWorkspaces.length) dialog = null; })" />
  </ModalDialog>


  <div v-if="store.confirm" class="modal d-block" tabindex="-1" @mousedown.self="store.confirm.resolve(false); store.confirm = null">
    <div class="modal-dialog">
      <div class="modal-content p-4">
        <h2 class="h5">{{ store.confirm.title }}</h2>
        <p v-if="store.confirm.message" class="text-secondary">{{ store.confirm.message }}</p>
        <div class="d-flex justify-content-end gap-2">
          <button class="btn btn-link" type="button" @click="store.confirm.resolve(false); store.confirm = null">取消</button>
          <button class="btn btn-danger" type="button" @click="store.confirm.resolve(true); store.confirm = null">{{ store.confirm.confirmLabel || '確認' }}</button>
        </div>
      </div>
    </div>
  </div>
  <div v-if="store.confirm" class="modal-backdrop show"></div>

  <div v-if="store.toast" class="toast show" :class="{ error: store.toast.tone === 'error' }"
    :role="store.toast.tone === 'error' ? 'alert' : 'status'">
    <span>{{ store.toast.message }}</span>
    <button v-if="store.toast.action" class="toast-action" type="button" @click="store.toast.action.run(); dismissToast()">{{ store.toast.action.label }}</button>
    <button v-if="store.toast.tone === 'error'" class="toast-close" type="button" aria-label="關閉提示" @click="dismissToast">×</button>
  </div>
</template>
