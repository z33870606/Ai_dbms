<script setup>
import { computed, onMounted, onUnmounted, ref } from 'vue';
import authgear from '@authgear/web';
import { api, useAuthClient, useWorkspace, WORKSPACE_STORAGE_KEY } from './api';
import {
  canEditRecords,
  canManageSchema,
  confirmAction,
  INVITE_STORAGE_KEY,
  loadTables,
  roleNames,
  showToast,
  store,
} from './store';
import AuthGate from './components/AuthGate.vue';
import AddFieldDialog from './components/AddFieldDialog.vue';
import FieldSettingsDialog from './components/FieldSettingsDialog.vue';
import MembersPanel from './components/MembersPanel.vue';
import ModalDialog from './components/ModalDialog.vue';
import RecordForm from './components/RecordForm.vue';
import ImportForm from './components/ImportForm.vue';
import PresetsPanel from './components/PresetsPanel.vue';
import TableForm from './components/TableForm.vue';
import TableList from './components/TableList.vue';
import TableWorkspace from './components/TableWorkspace.vue';
import LinkedRecordModal from './components/LinkedRecordModal.vue';
import WelcomePanel from './components/WelcomePanel.vue';
import WorkspaceSwitcher from './components/WorkspaceSwitcher.vue';

const selectedTable = ref(null);
const workspaceRef = ref(null);
const sidebarOpen = ref(false);
const authBusy = ref(false);
const authError = ref('');
const screen = ref('loading');
const dialog = ref(null);
const editingRecord = ref(null);
const editingField = ref(null);
const workspaceName = ref('');
const workspaceSeed = ref(false);
const hasRecords = ref(false);
const reorderBusy = ref(false);
const presetRevision = ref(0);
function readInvite() {
  const fromUrl = new URLSearchParams(location.search).get('invite');
  if (fromUrl) sessionStorage.setItem(INVITE_STORAGE_KEY, fromUrl);
  return fromUrl || sessionStorage.getItem(INVITE_STORAGE_KEY) || '';
}

const inviteToken = ref(readInvite());
let authClient = null;

const pageTitle = computed(() => selectedTable.value?.name || store.user?.workspace?.name || '工作台');
const userName = computed(() => store.user?.displayName || '使用者');
const profile = { name: '', email: '' };

function tableIdFromHash() {
  return location.hash.startsWith('#table-') ? location.hash.slice(7) : '';
}

async function selectTable(tableId, updateHash = true) {
  selectedTable.value = await api(`/api/tables/${tableId}`);
  store.tableCache[tableId] = selectedTable.value;
  if (updateHash) history.replaceState(null, '', `#table-${tableId}`);
  sidebarOpen.value = false;
}

async function refreshTables(selectId) {
  await loadTables();
  const target = selectId || tableIdFromHash();
  if (target && store.tables.some(table => table.id === target)) await selectTable(target, false);
  else selectedTable.value = null;
}

async function afterWorkspaceReady() {
  store.workspaces = store.authEnabled ? await api('/api/workspaces') : [{ id: 'local', name: '本機工作區', role: 'admin' }];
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
      store.role = 'admin';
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
  await authClient.logout({ redirectURI: `${location.origin}/` });
  location.assign('/');
}

async function switchWorkspace(id) {
  localStorage.setItem(WORKSPACE_STORAGE_KEY, id);
  location.assign('/');
}

async function importDemo() {
  try {
    await api('/api/demo/orders', { method: 'POST' });
    showToast('已匯入訂單範例');
    await loadTables();
    const orders = store.tables.find(table => table.name === '訂單主檔');
    if (orders) await selectTable(orders.id);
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

async function createTable(payload) {
  try {
    const table = await api('/api/tables', { method: 'POST', body: payload });
    dialog.value = null;
    showToast(`已建立「${table.name}」`);
    await refreshTables(table.id);
  } catch (error) {
    showToast(error.message, 'error');
  }
}

async function onImported(table) {
  dialog.value = null;
  showToast(`已建立「${table.name}」`);
  await refreshTables(table.id);
}

function openFieldSettings(field) {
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
    showToast('顯示名稱已更新');
    await loadTables();
  } catch (error) {
    showToast(error.message, 'error');
  }
}

async function setDisplayField() {
  const table = selectedTable.value;
  const field = editingField.value;
  if (!table || !field) return;
  try {
    selectedTable.value = await api(`/api/tables/${table.id}`, {
      method: 'PATCH',
      body: { expectedVersion: table.version, displayFieldId: field.id },
    });
    store.tableCache[table.id] = selectedTable.value;
    dialog.value = null;
    showToast(`其他表連到「${table.name}」時，會顯示「${field.label}」`);
    await loadTables();
    workspaceRef.value?.reloadRecords();
  } catch (error) {
    showToast(error.message, 'error');
  }
}

async function moveField(delta) {
  const table = selectedTable.value;
  const field = editingField.value;
  if (!table || !field) return;
  const ids = [...table.fields].sort((a, b) => a.position - b.position).map(item => item.id);
  const index = ids.indexOf(field.id);
  const target = index + delta;
  if (index < 0 || target < 0 || target >= ids.length) return;
  [ids[index], ids[target]] = [ids[target], ids[index]];
  await reorderFields(ids);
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
    showToast(error.message, 'error');
  } finally {
    reorderBusy.value = false;
  }
}

async function deleteFieldFromSettings() {
  const field = editingField.value;
  dialog.value = null;
  await deleteField(field);
}

async function onDetailCreated(child) {
  dialog.value = null;
  showToast(`已建立「${child.name}」，打開任一筆「${selectedTable.value.name}」即可在下方編輯明細`);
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
      if (link && synced.length) showToast(`已建立「${link.label}」，並同步顯示${synced.join('、')}`);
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
  } catch (error) {
    showToast(error.message, 'error');
    try {
      selectedTable.value = await api(`/api/tables/${selectedTable.value.id}`);
      await loadTables();
    } catch {
      // 新增到一半失敗時，仍盡量刷新欄位，避免再重複建立選擇欄位。
    }
  }
}

const linkedPreview = ref(null);

function openLinkedRecord(payload) {
  if (!payload?.tableId || !payload?.recordId) return;
  linkedPreview.value = payload;
}

function onRecordSynced(record) {
  editingRecord.value = record;
  workspaceRef.value?.reloadRecords();
}

function onLinkedSaved() {
  linkedPreview.value = null;
  store.linkedRevision += 1;
  workspaceRef.value?.reloadRecords();
}

const recordDialogTitle = computed(() => {
  if (!canEditRecords()) return '檢視資料';
  return editingRecord.value ? '修改資料' : '新增資料';
});

async function saveRecord(payload) {
  const data = payload?.data;
  const childDrafts = Array.isArray(payload?.childDrafts) ? payload.childDrafts : [];
  if (!data) return;
  const table = selectedTable.value;
  try {
    if (editingRecord.value) {
      await api(`/api/tables/${table.id}/records/${editingRecord.value.id}`, {
        method: 'PATCH',
        body: { data, expectedVersion: editingRecord.value.version },
      });
      showToast('資料已更新');
    } else {
      const created = await api(`/api/tables/${table.id}/records`, { method: 'POST', body: { data } });
      const failed = [];
      for (const draft of childDrafts) {
        try {
          await api(`/api/tables/${draft.tableId}/records`, {
            method: 'POST',
            body: { data: { ...draft.data, [draft.linkFieldKey]: created.id } },
          });
        } catch (error) {
          failed.push(error.message);
        }
      }
      if (failed.length) {
        showToast(`主表已建立，但有 ${failed.length} 筆明細沒有寫入。請開啟這筆資料補上。`, 'error');
      } else {
        showToast(childDrafts.length ? '資料與明細已新增' : '資料已新增');
      }
    }
    dialog.value = null;
    editingRecord.value = null;
    try {
      selectedTable.value = await api(`/api/tables/${table.id}`);
      workspaceRef.value?.reloadRecords();
    } catch (error) {
      showToast(error.message, 'error');
    }
  } catch (error) {
    showToast(error.message, 'error');
  }
}

async function deleteTable() {
  if (!await confirmAction(`刪除「${selectedTable.value.name}」？`, '這張表和裡面的資料都會移除。')) return;
  try {
    await api(`/api/tables/${selectedTable.value.id}?expectedVersion=${selectedTable.value.version}`, { method: 'DELETE' });
    showToast('Table 已刪除');
    history.replaceState(null, '', location.pathname);
    await refreshTables();
  } catch (error) {
    showToast(error.message, 'error');
  }
}

function openRecord(record = null) {
  if (!record && !canEditRecords()) {
    showToast('你的帳號只有檢視權限', 'error');
    return;
  }
  editingRecord.value = record;
  dialog.value = 'record';
}

async function openField() {
  const page = await api(`/api/tables/${selectedTable.value.id}/records?page=1&pageSize=1`);
  hasRecords.value = page.totalCount > 0;
  dialog.value = 'field';
}

function onHash() {
  const id = tableIdFromHash();
  if (id && id !== selectedTable.value?.id) selectTable(id, false).catch(error => showToast(error.message, 'error'));
  if (!id) selectedTable.value = null;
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

  <div v-else class="app-shell">
    <button v-if="sidebarOpen" class="sidebar-backdrop" type="button" aria-label="關閉選單" @click="sidebarOpen = false"></button>
    <aside class="sidebar" :class="{ open: sidebarOpen }">
      <a class="brand" href="/" @click.prevent="selectedTable = null; history.replaceState(null, '', location.pathname)">
        <span class="brand-mark">T</span>
        <span>TableMint</span>
      </a>
      <WorkspaceSwitcher
        v-if="store.authEnabled"
        @change="switchWorkspace"
        @create="dialog = 'workspace'"
        @members="dialog = 'members'" />
      <div class="sidebar-heading">
        <span>資料表</span>
        <button v-if="canManageSchema()" class="icon-button" type="button" @click="dialog = 'table'">＋</button>
      </div>
      <TableList :tables="store.tables" :selected-id="selectedTable?.id" @select="selectTable" />
      <button
        v-if="canManageSchema() && selectedTable"
        class="sidebar-nav"
        type="button"
        @click="dialog = 'presets'">常用欄位</button>
      <button
        v-if="canManageSchema()"
        class="sidebar-import"
        type="button"
        @click="importDemo">
        <b>匯入訂單範例</b>
        <span>客戶、商品、訂單與明細</span>
      </button>
      <button
        v-if="canManageSchema()"
        class="sidebar-import"
        type="button"
        @click="dialog = 'import'">
        <b>匯入 Excel</b>
        <span>用試算表建立 Table</span>
      </button>
      <div class="sidebar-footer">
        <span class="status-dot"></span>
        <span>{{ store.user?.workspace?.name || '工作區' }}</span>
      </div>
    </aside>

    <main class="workspace">
      <header class="topbar">
        <button class="mobile-menu" type="button" @click="sidebarOpen = !sidebarOpen">☰</button>
        <div>
          <p class="eyebrow">資料工作台</p>
          <h1>{{ pageTitle }}</h1>
        </div>
        <div class="topbar-actions">
          <div v-if="store.authEnabled && store.user" class="user-chip">
            <span class="user-avatar">{{ userName.trim().charAt(0).toUpperCase() }}</span>
            <span>
              <b>{{ userName }}</b>
              <small>{{ roleNames[store.role] || store.role }}</small>
            </span>
          </div>
          <button v-if="store.authEnabled" class="btn btn-link" type="button" @click="logout">登出</button>
        </div>
      </header>

      <div class="workspace-body">
        <WelcomePanel
          v-if="!selectedTable"
          :key="presetRevision"
          @create="dialog = 'table'"
          @import="dialog = 'import'"
          @demo="importDemo"
          @open="selectTable"
          @presets="dialog = 'presets'" />
        <TableWorkspace
          v-else
          ref="workspaceRef"
          :table="selectedTable"
          :reorder-busy="reorderBusy"
            @table-updated="selectedTable = $event; store.tableCache[$event.id] = $event"
          @create-record="openRecord()"
          @edit-record="openRecord"
          @create-field="openField"
          @open-link="openLinkedRecord"
          @rename-field="openFieldSettings"
          @delete-field="deleteField"
          @reorder-fields="reorderFields"
          @delete-table="deleteTable"
          @records-changed="hasRecords = true" />
      </div>
    </main>
  </div>

  <ModalDialog v-if="dialog === 'presets'" title="常用欄位" @close="dialog = null; presetRevision += 1">
    <PresetsPanel :show-title="false" />
  </ModalDialog>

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

  <ModalDialog
    v-if="dialog === 'table'"
    title="建立新的 Table"
    size="lg"
    @close="dialog = null">
    <TableForm @save="createTable" @close="dialog = null" />
  </ModalDialog>

  <ModalDialog v-if="dialog === 'import'" title="匯入 Excel" size="xl" @close="dialog = null">
    <ImportForm @imported="onImported" @close="dialog = null" />
  </ModalDialog>

  <ModalDialog v-if="dialog === 'field-settings' && editingField" :title="`欄位設定：${editingField.label}`" size="lg" @close="dialog = null">
    <FieldSettingsDialog
      :table="selectedTable"
      :field="selectedTable.fields.find(item => item.id === editingField.id) || editingField"
      :busy="reorderBusy"
      @rename="renameField"
      @set-display="setDisplayField"
      @move="moveField"
      @change-formula="changeFormula"
      @remove="deleteFieldFromSettings" />
  </ModalDialog>

  <ModalDialog v-if="dialog === 'field'" title="新增欄位" size="lg" @close="dialog = null">
    <AddFieldDialog
      :table="selectedTable"
      :has-records="hasRecords"
      @save="createField"
      @detail-created="onDetailCreated"
      @close="dialog = null" />
  </ModalDialog>

  <ModalDialog
    v-if="dialog === 'record'"
    :title="recordDialogTitle"
    size="record"
    @close="dialog = null">
    <RecordForm
      :table="selectedTable"
      :record="editingRecord"
      :readonly="!canEditRecords()"
      @save="saveRecord"
      @synced="onRecordSynced"
      @open-source="openLinkedRecord"
      @close="dialog = null" />
  </ModalDialog>

  <LinkedRecordModal
    v-if="linkedPreview"
    :table-id="linkedPreview.tableId"
    :record-id="linkedPreview.recordId"
    :label="linkedPreview.label || ''"
    @open-source="openLinkedRecord"
    @saved="onLinkedSaved"
    @close="linkedPreview = null" />

  <ModalDialog v-if="dialog === 'members'" title="成員與權限" @close="dialog = null">
    <MembersPanel />
  </ModalDialog>

  <div v-if="store.confirm" class="modal d-block" tabindex="-1" @mousedown.self="store.confirm.resolve(false); store.confirm = null">
    <div class="modal-dialog">
      <div class="modal-content p-4">
        <h2 class="h5">{{ store.confirm.title }}</h2>
        <p class="text-secondary">{{ store.confirm.message }}</p>
        <div class="d-flex justify-content-end gap-2">
          <button class="btn btn-link" type="button" @click="store.confirm.resolve(false); store.confirm = null">取消</button>
          <button class="btn btn-danger" type="button" @click="store.confirm.resolve(true); store.confirm = null">{{ store.confirm.confirmLabel || '確認' }}</button>
        </div>
      </div>
    </div>
  </div>
  <div v-if="store.confirm" class="modal-backdrop show"></div>

  <div v-if="store.toast" class="toast show" :class="{ error: store.toast.tone === 'error' }">{{ store.toast.message }}</div>
</template>
