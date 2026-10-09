const state = {
  tables: [], selectedTable: null, records: [], activeTab: 'records', editingRecord: null,
  authClient: null, authConfig: null, user: null, roles: [], workspaces: [], currentWorkspaceId: null
};
const elements = {
  tableList: document.querySelector('#table-list'), tableCount: document.querySelector('#table-count'),
  overviewTableList: document.querySelector('#overview-table-list'), overviewTableCount: document.querySelector('#overview-table-count'),
  pageTitle: document.querySelector('#page-title'), appContent: document.querySelector('#app-content'),
  sidebar: document.querySelector('.sidebar'), toast: document.querySelector('#toast'),
  tableDialog: document.querySelector('#table-dialog'), tableForm: document.querySelector('#table-form'),
  tableName: document.querySelector('#table-name'), fieldBuilder: document.querySelector('#field-builder'),
  recordDialog: document.querySelector('#record-dialog'), recordFields: document.querySelector('#record-fields'),
  fieldDialog: document.querySelector('#field-dialog'), fieldForm: document.querySelector('#field-form'),
  newFieldLabel: document.querySelector('#new-field-label'), newFieldKey: document.querySelector('#new-field-key'),
  newFieldType: document.querySelector('#new-field-type'), newFieldOptions: document.querySelector('#new-field-options'),
  newFieldOptionsWrap: document.querySelector('#new-field-options-wrap'), newFieldRequired: document.querySelector('#new-field-required'),
  fieldRequiredNote: document.querySelector('#field-required-note'),
  confirmDialog: document.querySelector('#confirm-dialog'), appShell: document.querySelector('#app-shell'),
  authGate: document.querySelector('#auth-gate'), authMessage: document.querySelector('#auth-message'),
  authError: document.querySelector('#auth-error'), loginButton: document.querySelector('#login-button'),
  logoutButton: document.querySelector('#logout-button'), userChip: document.querySelector('#user-chip'),
  userName: document.querySelector('#user-name'), userRole: document.querySelector('#user-role'),
  userAvatar: document.querySelector('#user-avatar'), workspaceName: document.querySelector('#workspace-name'),
  workspaceSwitcher: document.querySelector('#workspace-switcher'), workspaceSelect: document.querySelector('#workspace-select'),
  workspaceDialog: document.querySelector('#workspace-dialog'), workspaceForm: document.querySelector('#workspace-form'),
  workspaceInput: document.querySelector('#workspace-input')
};
const fieldTypeNames = { text: '文字', number: '數字', date: '日期', singleSelect: '單選' };
const roleNames = { admin: '管理員', editor: '編輯者', viewer: '檢視者' };

function hasRole(...roles) { return roles.some(role => state.roles.includes(role)); }
function canManageSchema() { return !state.authConfig?.enabled || hasRole('admin'); }
function canEditRecords() { return !state.authConfig?.enabled || hasRole('admin', 'editor'); }

function escapeHtml(value) {
  return String(value ?? '').replace(/[&<>'"]/g, character => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', "'": '&#39;', '"': '&quot;' })[character]);
}

function showToast(message, tone = 'normal') {
  elements.toast.textContent = message;
  elements.toast.style.background = tone === 'error' ? '#a64238' : '';
  elements.toast.classList.add('show');
  window.setTimeout(() => elements.toast.classList.remove('show'), 3000);
}

async function api(path, options = {}) {
  const request = state.authConfig?.enabled ? state.authClient.fetch.bind(state.authClient) : fetch;
  const headers = { ...options.headers };
  if (options.body) headers['Content-Type'] = 'application/json';
  if (state.currentWorkspaceId) headers['X-Workspace-Id'] = state.currentWorkspaceId;
  const response = await request(path, { ...options, headers });
  if (response.status === 204) return null;
  const body = await response.json().catch(() => null);
  if (!response.ok) {
    const fieldErrors = body?.errors?.map(error => error.message).join('、');
    const message = response.status === 403
      ? '你的帳號沒有執行這項操作的權限'
      : fieldErrors || body?.detail || `操作失敗（${response.status}）`;
    const error = new Error(message); error.status = response.status; throw error;
  }
  return body;
}

async function initializeAuth() {
  try {
    const response = await fetch('/api/auth/config');
    if (!response.ok) throw new Error('無法取得登入設定');
    state.authConfig = await response.json();

    if (!state.authConfig.enabled) {
      state.roles = ['admin'];
      showWorkspace();
      await loadTables();
      return;
    }

    if (!window.authgear?.default) throw new Error('Authgear SDK 載入失敗，請檢查網路連線');
    state.authClient = window.authgear.default;
    await state.authClient.configure({
      endpoint: state.authConfig.endpoint,
      clientID: state.authConfig.clientId,
      sessionType: 'refresh_token'
    });

    if (new URLSearchParams(location.search).has('code')) {
      await state.authClient.finishAuthentication();
      history.replaceState({}, document.title, `${location.pathname}${location.hash}`);
    }

    if (state.authClient.sessionState !== 'AUTHENTICATED') {
      showLogin();
      return;
    }

    await state.authClient.fetchUserInfo();
    state.currentWorkspaceId = localStorage.getItem('tablemint_workspace_id');
    try {
      state.user = await api('/api/auth/me');
    } catch (error) {
      if (error.status !== 403 || !state.currentWorkspaceId) throw error;
      state.currentWorkspaceId = null;
      localStorage.removeItem('tablemint_workspace_id');
      state.user = await api('/api/auth/me');
    }
    state.currentWorkspaceId = state.user.workspace.id;
    localStorage.setItem('tablemint_workspace_id', state.currentWorkspaceId);
    state.roles = Array.isArray(state.user.roles) ? state.user.roles : [];
    showWorkspace();
    applyPermissions();
    await loadWorkspaces();
    await loadTables();
  } catch (error) {
    showLogin(error.message);
  }
}

function showLogin(errorMessage = '') {
  document.body.className = errorMessage ? 'auth-failed' : 'auth-required';
  elements.appShell.setAttribute('aria-hidden', 'true');
  elements.authMessage.textContent = errorMessage ? '目前無法完成登入。' : '使用 Authgear 安全登入後，即可進入你的資料工作區。';
  elements.loginButton.hidden = false;
  elements.authError.hidden = !errorMessage;
  elements.authError.textContent = errorMessage;
}

function showWorkspace() {
  document.body.className = '';
  elements.appShell.setAttribute('aria-hidden', 'false');
  if (!state.authConfig?.enabled) return;
  const displayName = state.user.name || state.user.email || '使用者';
  elements.userName.textContent = displayName;
  elements.userAvatar.textContent = displayName.trim().charAt(0).toUpperCase() || 'U';
  elements.userRole.textContent = state.roles.map(role => roleNames[role] || role).join('・') || '尚未設定角色';
  elements.workspaceName.textContent = state.user.workspace?.name || '我的工作區';
  elements.workspaceSwitcher.hidden = false;
  elements.userChip.hidden = false;
  elements.logoutButton.hidden = false;
}

async function loadWorkspaces() {
  state.workspaces = await api('/api/workspaces');
  elements.workspaceSelect.innerHTML = state.workspaces
    .map(workspace => `<option value="${workspace.id}" ${workspace.id === state.currentWorkspaceId ? 'selected' : ''}>${escapeHtml(workspace.name)}</option>`)
    .join('');
}

function openWorkspaceDialog() {
  elements.workspaceForm.reset();
  elements.workspaceDialog.showModal();
  elements.workspaceInput.focus();
}

async function createWorkspace() {
  if (!elements.workspaceForm.reportValidity()) return;
  try {
    setBusy('#save-workspace-button', true, '建立中…');
    const workspace = await api('/api/workspaces', {
      method: 'POST',
      body: JSON.stringify({ name: elements.workspaceInput.value.trim() })
    });
    localStorage.setItem('tablemint_workspace_id', workspace.id);
    elements.workspaceDialog.close();
    location.assign('/');
  } catch (error) {
    showToast(error.message, 'error');
  } finally {
    setBusy('#save-workspace-button', false, '建立工作區');
  }
}

function applyPermissions() {
  document.querySelectorAll('#new-table-button, #header-new-table, #hero-new-table')
    .forEach(button => button.classList.toggle('permission-hidden', !canManageSchema()));
}

async function loadTables(selectId) {
  try {
    state.tables = await api('/api/tables');
    elements.tableCount.textContent = String(state.tables.length);
    renderSidebar();
    renderOverviewTableList();
    const targetId = selectId || location.hash.replace('#table-', '');
    if (targetId && state.tables.some(table => table.id === targetId)) await selectTable(targetId, false);
  } catch (error) {
    elements.tableList.innerHTML = '<div class="table-list-loading">暫時無法連線</div>';
    if (error.status === 403) {
      elements.appContent.innerHTML = `<div class="panel-card empty-state"><div class="empty-state-icon">!</div><h3>尚未取得工作區權限</h3><p>請管理員在 Authgear 將你的帳號加入 admin、editor 或 viewer 角色。</p></div>`;
    }
    showToast(error.message, 'error');
  }
}

function renderSidebar() {
  elements.tableList.innerHTML = state.tables.length
    ? state.tables.map(table => `<a class="table-link ${state.selectedTable?.id === table.id ? 'active' : ''}" href="#table-${table.id}" data-table-id="${table.id}">${escapeHtml(table.name)}</a>`).join('')
    : '<div class="table-list-loading">尚未建立 Table</div>';
}

function renderOverviewTableList() {
  elements.overviewTableCount.textContent = `${state.tables.length} 張`;
  elements.overviewTableList.innerHTML = state.tables.length
    ? state.tables.map(table => `<a href="#table-${table.id}" data-table-id="${table.id}"><span>${escapeHtml(table.name)}</span><b aria-hidden="true">→</b></a>`).join('')
    : '<small>尚未建立 Table</small>';
}

async function selectTable(tableId, updateHash = true) {
  elements.appContent.innerHTML = '<div class="panel-card loading-panel">正在讀取 Table…</div>';
  try {
    state.selectedTable = await api(`/api/tables/${tableId}`);
    state.activeTab = 'records';
    if (updateHash) history.replaceState(null, '', `#table-${tableId}`);
    elements.pageTitle.textContent = state.selectedTable.name;
    renderSidebar();
    await loadRecords();
  } catch (error) {
    showToast(error.message, 'error');
    location.reload();
  }
}

async function loadRecords() {
  try {
    const page = await api(`/api/tables/${state.selectedTable.id}/records?page=1&pageSize=100&sortBy=updatedAt&sortDirection=descending`);
    state.records = page.items;
    renderTableWorkspace();
  } catch (error) {
    state.records = [];
    renderTableWorkspace(error.message);
  }
}

function renderTableWorkspace(errorMessage = '') {
  const table = state.selectedTable;
  const tableActions = `<div class="table-actions">
    ${canManageSchema() ? '<button class="secondary-button" data-action="delete-table" type="button">刪除 Table</button>' : ''}
    ${state.activeTab === 'fields' && canManageSchema() ? '<button class="primary-button" data-action="new-field" type="button">＋ 新增欄位</button>' : ''}
    ${state.activeTab === 'records' && canEditRecords() ? '<button class="primary-button" data-action="new-record" type="button">＋ 新增資料</button>' : ''}
  </div>`;
  elements.appContent.innerHTML = `<section class="workspace-panel">
    <div class="table-header"><div><h2>${escapeHtml(table.name)}</h2><div class="table-meta"><span>${table.fields.length} 個 Fields</span><span>${state.records.length} 筆 Records</span><span>Schema v${table.schemaVersion}</span></div></div>
      ${tableActions}</div>
    <div class="tabs" role="tablist"><button class="tab-button ${state.activeTab === 'records' ? 'active' : ''}" data-tab="records" role="tab">Records</button><button class="tab-button ${state.activeTab === 'fields' ? 'active' : ''}" data-tab="fields" role="tab">Fields</button></div>
    ${errorMessage ? `<div class="error-banner">${escapeHtml(errorMessage)}</div>` : ''}<div id="tab-content">${state.activeTab === 'records' ? recordsMarkup() : fieldsMarkup()}</div></section>`;
}

function recordsMarkup() {
  const fields = state.selectedTable.fields.filter(field => field.isActive);
  if (!state.records.length) return `<div class="panel-card empty-state"><div class="empty-state-icon">＋</div><h3>還沒有資料</h3><p>${canEditRecords() ? '新增第一筆 Record，開始使用這張 Table。' : '目前沒有可顯示的 Record。'}</p>${canEditRecords() ? '<button class="primary-button" data-action="new-record" type="button">新增第一筆資料</button>' : ''}</div>`;
  return `<div class="panel-card"><div class="panel-toolbar"><div class="search-box"><input id="record-search" placeholder="搜尋目前顯示的資料"></div>${canEditRecords() ? '<button class="primary-button" data-action="new-record" type="button">＋ 新增資料</button>' : ''}</div>
    <div class="data-scroll"><table class="data-table"><thead><tr>${fields.map(field => `<th>${escapeHtml(field.label)}</th>`).join('')}<th>更新時間</th><th></th></tr></thead><tbody id="record-rows">${recordRowsMarkup(state.records, fields)}</tbody></table></div></div>`;
}

function recordRowsMarkup(records, fields) {
  return records.map(record => `<tr data-search="${escapeHtml(Object.values(record.data).join(' ').toLowerCase())}">
    ${fields.map(field => `<td>${formatValue(record.data[field.fieldKey], field)}</td>`).join('')}<td>${formatDateTime(record.updatedAt)}</td>
    <td><div class="row-actions">${canEditRecords() ? `<button class="row-button" data-action="edit-record" data-record-id="${record.id}" title="編輯" aria-label="編輯">✎</button><button class="row-button" data-action="delete-record" data-record-id="${record.id}" title="刪除" aria-label="刪除">×</button>` : ''}</div></td></tr>`).join('');
}

function formatValue(value, field) {
  if (value === null || value === undefined || value === '') return '<span class="muted">—</span>';
  if (field.type === 'singleSelect') {
    const option = field.options.find(candidate => candidate.value === value);
    return `<span class="pill">${escapeHtml(option?.label || value)}</span>`;
  }
  return escapeHtml(value);
}

function formatDateTime(value) {
  return new Intl.DateTimeFormat('zh-TW', { month: 'numeric', day: 'numeric', hour: '2-digit', minute: '2-digit' }).format(new Date(value));
}

function fieldsMarkup() {
  const fields = state.selectedTable.fields;
  return `<div class="panel-card field-list">${fields.map((field, index) => `<div class="field-item"><span class="field-position">${index + 1}</span><div class="field-name"><b>${escapeHtml(field.label)}</b><code>${escapeHtml(field.fieldKey)}</code></div><span class="field-type">${fieldTypeNames[field.type] || field.type}${field.required ? '・必填' : ''}</span><span class="field-rules">${escapeHtml(ruleDescription(field))}</span></div>`).join('') || '<div class="empty-state"><h3>尚未設定 Fields</h3><p>請建立一張包含 Fields 的新 Table。</p></div>'}</div>`;
}

function ruleDescription(field) {
  if (!field.isActive) return '已停用';
  if (field.type === 'text') return [field.minLength != null && `至少 ${field.minLength} 字`, field.maxLength != null && `最多 ${field.maxLength} 字`, field.textFormat === 'email' && 'Email 格式'].filter(Boolean).join('・') || '一般文字';
  if (field.type === 'number') return [field.numberMode === 'integer' ? '整數' : '小數', field.min != null && `最小 ${field.min}`, field.max != null && `最大 ${field.max}`].filter(Boolean).join('・');
  if (field.type === 'singleSelect') return `${field.options.filter(option => option.isActive).length} 個可用選項`;
  return 'YYYY-MM-DD';
}

function openTableDialog() {
  if (!canManageSchema()) return showToast('只有管理員可以建立 Table', 'error');
  elements.tableForm.reset(); elements.fieldBuilder.innerHTML = ''; addFieldBuilderRow();
  elements.tableDialog.showModal(); elements.tableName.focus();
}

function addFieldBuilderRow(values = {}) {
  const row = document.createElement('div'); row.className = 'field-builder-row';
  row.innerHTML = `<label class="compact-field">顯示名稱<input class="field-label" required placeholder="例如：專案名稱" value="${escapeHtml(values.label || '')}"></label>
    <label class="compact-field">Field Key<input class="field-key" required pattern="[A-Za-z][A-Za-z0-9_]*" placeholder="project_name" value="${escapeHtml(values.fieldKey || '')}"></label>
    <label class="compact-field">型態<select class="field-type-input"><option value="text">文字</option><option value="number">數字</option><option value="date">日期</option><option value="singleSelect">單選</option></select></label>
    <button class="remove-field" type="button" aria-label="移除欄位">×</button><label class="compact-field option-input" hidden>選項（以半形逗號分隔）<input class="field-options" placeholder="待處理,進行中,已完成"></label>
    <label class="required-check"><input class="field-required" type="checkbox" ${values.required ? 'checked' : ''}> 必填欄位</label>`;
  row.querySelector('.field-type-input').value = values.type || 'text'; toggleOptionInput(row); elements.fieldBuilder.append(row);
}

function toggleOptionInput(row) { row.querySelector('.option-input').hidden = row.querySelector('.field-type-input').value !== 'singleSelect'; }

function openFieldDialog() {
  if (!canManageSchema()) return showToast('只有管理員可以新增欄位', 'error');
  elements.fieldForm.reset();
  elements.newFieldOptionsWrap.hidden = true;
  const hasRecords = state.records.length > 0;
  elements.newFieldRequired.disabled = hasRecords;
  elements.fieldRequiredNote.hidden = !hasRecords;
  elements.fieldDialog.showModal();
  elements.newFieldLabel.focus();
}

function toggleNewFieldOptions() {
  const isSingleSelect = elements.newFieldType.value === 'singleSelect';
  elements.newFieldOptionsWrap.hidden = !isSingleSelect;
  elements.newFieldOptions.required = isSingleSelect;
}

async function createField() {
  toggleNewFieldOptions();
  if (!elements.fieldForm.reportValidity()) return;
  const type = elements.newFieldType.value;
  const field = {
    fieldKey: elements.newFieldKey.value.trim(),
    label: elements.newFieldLabel.value.trim(),
    type,
    required: elements.newFieldRequired.checked,
    expectedVersion: state.selectedTable.version
  };
  if (type === 'number') field.numberMode = 'decimal';
  if (type === 'singleSelect') {
    field.options = elements.newFieldOptions.value.split(',')
      .map(value => value.trim())
      .filter(Boolean)
      .map((label, index) => ({ value: optionKey(label, index), label, isActive: true }));
    if (!field.options.length) return showToast('單選欄位至少需要一個選項', 'error');
  }
  try {
    setBusy('#save-field-button', true, '新增中…');
    state.selectedTable = await api(`/api/tables/${state.selectedTable.id}/fields`, {
      method: 'POST',
      body: JSON.stringify(field)
    });
    elements.fieldDialog.close();
    showToast(`已新增欄位「${field.label}」`);
    renderTableWorkspace();
  } catch (error) {
    showToast(error.message, 'error');
  } finally {
    setBusy('#save-field-button', false, '新增欄位');
  }
}

async function createTable() {
  if (!elements.tableForm.reportValidity()) return;
  const rows = [...elements.fieldBuilder.querySelectorAll('.field-builder-row')];
  const fields = rows.map(row => {
    const type = row.querySelector('.field-type-input').value;
    const field = { fieldKey: row.querySelector('.field-key').value.trim(), label: row.querySelector('.field-label').value.trim(), type, required: row.querySelector('.field-required').checked };
    if (type === 'number') field.numberMode = 'decimal';
    if (type === 'singleSelect') {
      field.options = row.querySelector('.field-options').value.split(',').map(value => value.trim()).filter(Boolean).map((label, index) => ({ value: optionKey(label, index), label, isActive: true }));
      if (!field.options.length) throw new Error('單選欄位至少需要一個選項');
    }
    return field;
  });
  try {
    setBusy('#save-table-button', true, '建立中…');
    const table = await api('/api/tables', { method: 'POST', body: JSON.stringify({ name: elements.tableName.value.trim(), fields }) });
    elements.tableDialog.close(); showToast(`已建立「${table.name}」`); await loadTables(table.id);
  } catch (error) { showToast(error.message, 'error'); }
  finally { setBusy('#save-table-button', false, '建立 Table'); }
}

function optionKey(label, index) { const ascii = label.toLowerCase().trim().replace(/\s+/g, '_').replace(/[^a-z0-9_]/g, ''); return ascii || `option_${index + 1}`; }

function openRecordDialog(record = null) {
  if (!canEditRecords()) return showToast('你的帳號只有檢視權限', 'error');
  const fields = state.selectedTable.fields.filter(field => field.isActive);
  if (!fields.length) return showToast('請先替 Table 建立至少一個 Field', 'error');
  state.editingRecord = record;
  document.querySelector('#record-dialog-kicker').textContent = record ? 'EDIT RECORD' : 'NEW RECORD';
  document.querySelector('#record-dialog-title').textContent = record ? '修改資料' : '新增資料';
  document.querySelector('#save-record-button').textContent = record ? '儲存變更' : '儲存資料';
  elements.recordFields.innerHTML = fields.map(field => recordFieldMarkup(field, record?.data[field.fieldKey])).join(''); elements.recordDialog.showModal();
}

function recordFieldMarkup(field, value) {
  const required = field.required ? 'required' : ''; const requiredMark = field.required ? '<b>*</b>' : '';
  if (field.type === 'singleSelect') return `<label class="form-field"><span>${escapeHtml(field.label)} ${requiredMark}</span><select name="${escapeHtml(field.fieldKey)}" data-type="singleSelect" ${required}><option value="">請選擇</option>${field.options.filter(option => option.isActive || option.value === value).map(option => `<option value="${escapeHtml(option.value)}" ${option.value === value ? 'selected' : ''}>${escapeHtml(option.label)}</option>`).join('')}</select></label>`;
  const inputType = field.type === 'date' ? 'date' : field.type === 'number' ? 'number' : field.textFormat === 'email' ? 'email' : 'text';
  const numberAttrs = field.type === 'number' ? `step="${field.numberMode === 'integer' ? '1' : 'any'}" ${field.min != null ? `min="${field.min}"` : ''} ${field.max != null ? `max="${field.max}"` : ''}` : '';
  const textAttrs = field.type === 'text' ? `${field.minLength != null ? `minlength="${field.minLength}"` : ''} ${field.maxLength != null ? `maxlength="${field.maxLength}"` : ''}` : '';
  return `<label class="form-field"><span>${escapeHtml(field.label)} ${requiredMark}</span><input name="${escapeHtml(field.fieldKey)}" data-type="${field.type}" type="${inputType}" value="${escapeHtml(value ?? '')}" ${required} ${numberAttrs} ${textAttrs}></label>`;
}

async function saveRecord() {
  const form = document.querySelector('#record-form'); if (!form.reportValidity()) return;
  const data = {}; elements.recordFields.querySelectorAll('[name]').forEach(input => { if (input.value !== '') data[input.name] = input.dataset.type === 'number' ? Number(input.value) : input.value; });
  const record = state.editingRecord;
  try {
    setBusy('#save-record-button', true, '儲存中…');
    if (record) await api(`/api/tables/${state.selectedTable.id}/records/${record.id}`, { method: 'PATCH', body: JSON.stringify({ data, expectedVersion: record.version }) });
    else await api(`/api/tables/${state.selectedTable.id}/records`, { method: 'POST', body: JSON.stringify({ data }) });
    elements.recordDialog.close(); showToast(record ? '資料已更新' : '資料已新增'); await loadRecords();
  } catch (error) { showToast(error.message, 'error'); }
  finally { setBusy('#save-record-button', false, record ? '儲存變更' : '儲存資料'); }
}

function setBusy(selector, busy, label) { const button = document.querySelector(selector); button.disabled = busy; button.textContent = label; }

function confirmAction(title, message, action) {
  document.querySelector('#confirm-title').textContent = title; document.querySelector('#confirm-message').textContent = message; elements.confirmDialog.returnValue = ''; elements.confirmDialog.showModal();
  elements.confirmDialog.addEventListener('close', async function handler() { elements.confirmDialog.removeEventListener('close', handler); if (elements.confirmDialog.returnValue === 'confirm') await action(); });
}

async function deleteRecord(record) {
  try { await api(`/api/tables/${state.selectedTable.id}/records/${record.id}?expectedVersion=${record.version}`, { method: 'DELETE' }); showToast('資料已刪除'); await loadRecords(); }
  catch (error) { showToast(error.message, 'error'); }
}

async function deleteTable() {
  try { await api(`/api/tables/${state.selectedTable.id}?expectedVersion=${state.selectedTable.version}`, { method: 'DELETE' }); showToast('Table 已刪除'); history.replaceState(null, '', location.pathname); location.reload(); }
  catch (error) { showToast(error.message, 'error'); }
}

document.addEventListener('click', event => {
  const closeButton = event.target.closest('[data-close-dialog]');
  if (closeButton) {
    document.querySelector(closeButton.dataset.closeDialog)?.close();
    return;
  }
  const tableLink = event.target.closest('[data-table-id]');
  if (tableLink) { event.preventDefault(); selectTable(tableLink.dataset.tableId); elements.sidebar.classList.remove('open'); return; }
  const actionElement = event.target.closest('[data-action]'); const action = actionElement?.dataset.action;
  if (action === 'new-record') openRecordDialog();
  if (action === 'new-field') openFieldDialog();
  if (action === 'edit-record') openRecordDialog(state.records.find(record => record.id === actionElement.dataset.recordId));
  if (action === 'delete-record') { const record = state.records.find(item => item.id === actionElement.dataset.recordId); confirmAction('刪除這筆資料？', '刪除後將不會出現在 Record 清單中。', () => deleteRecord(record)); }
  if (action === 'delete-table') confirmAction(`刪除「${state.selectedTable.name}」？`, '這張 Table 將不會再出現在一般查詢中。', deleteTable);
  const tab = event.target.closest('[data-tab]')?.dataset.tab; if (tab) { state.activeTab = tab; renderTableWorkspace(); }
});

document.addEventListener('input', event => {
  if (event.target.id !== 'record-search') return;
  const query = event.target.value.trim().toLowerCase(); document.querySelectorAll('#record-rows tr').forEach(row => { row.hidden = !row.dataset.search.includes(query); });
});

document.querySelector('#mobile-menu').addEventListener('click', () => elements.sidebar.classList.toggle('open'));
document.addEventListener('click', event => {
  const clickedMenuButton = event.target.closest('#mobile-menu');
  const clickedSidebar = event.target.closest('.sidebar');
  if (!clickedMenuButton && !clickedSidebar) elements.sidebar.classList.remove('open');
});
document.addEventListener('keydown', event => {
  if (event.key === 'Escape') elements.sidebar.classList.remove('open');
});
document.querySelector('#new-workspace-button').addEventListener('click', openWorkspaceDialog);
elements.workspaceSelect.addEventListener('change', () => {
  localStorage.setItem('tablemint_workspace_id', elements.workspaceSelect.value);
  location.assign('/');
});
document.querySelector('#save-workspace-button').addEventListener('click', createWorkspace);
document.querySelectorAll('#new-table-button, #header-new-table, #hero-new-table').forEach(button => button.addEventListener('click', openTableDialog));
document.querySelector('#add-field-button').addEventListener('click', () => addFieldBuilderRow());
elements.fieldBuilder.addEventListener('change', event => { if (event.target.classList.contains('field-type-input')) toggleOptionInput(event.target.closest('.field-builder-row')); });
elements.fieldBuilder.addEventListener('click', event => { if (event.target.classList.contains('remove-field')) event.target.closest('.field-builder-row').remove(); });
document.querySelector('#save-table-button').addEventListener('click', () => createTable().catch(error => showToast(error.message, 'error')));
elements.newFieldType.addEventListener('change', toggleNewFieldOptions);
document.querySelector('#save-field-button').addEventListener('click', createField);
document.querySelector('#save-record-button').addEventListener('click', saveRecord);
elements.loginButton.addEventListener('click', async () => {
  try {
    elements.loginButton.disabled = true;
    elements.loginButton.textContent = '前往登入…';
    await state.authClient.startAuthentication({
      redirectURI: `${location.origin}/`,
      prompt: 'login'
    });
  } catch (error) {
    showLogin(error.message);
    elements.loginButton.disabled = false;
    elements.loginButton.textContent = '登入或註冊';
  }
});
elements.logoutButton.addEventListener('click', async () => {
  elements.logoutButton.disabled = true;
  elements.logoutButton.textContent = '登出中…';
  try {
    await state.authClient.logout({ redirectURI: `${location.origin}/` });
    location.assign('/');
  } catch (error) {
    showToast(error.message, 'error');
    elements.logoutButton.disabled = false;
    elements.logoutButton.textContent = '登出';
  }
});

initializeAuth();
