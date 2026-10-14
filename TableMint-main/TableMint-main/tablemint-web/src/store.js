import { reactive } from 'vue';
import { api } from './api';
import { defaultValueForPayload, numberModeOf } from './fieldDraft';
import { allocateFieldKey } from './fieldKey';

export { allocateFieldKey, defaultValueForPayload };

export const fieldTypeNames = { text: '文字', number: '數字', date: '日期', singleSelect: '單選', link: '連結' };
export const roleNames = { admin: '管理者', editor: '可編輯', viewer: '可檢視' };
export const INVITE_STORAGE_KEY = 'tablemint_invite';

export const store = reactive({
  authEnabled: false,
  user: null,
  role: 'admin',
  workspaces: [],
  currentWorkspaceId: null,
  tables: [],
  toast: null,
  confirm: null,
  // 連結欄位顯示用：tableId -> Table schema，避免每列重複讀取。
  tableCache: {},
});

export function canManageSchema() { return !store.authEnabled || store.role === 'admin'; }
export function canEditRecords() { return !store.authEnabled || ['admin', 'editor'].includes(store.role); }

let toastTimer = 0;
export function showToast(message, tone = 'normal') {
  store.toast = { message, tone };
  window.clearTimeout(toastTimer);
  toastTimer = window.setTimeout(() => { store.toast = null; }, 3500);
}

export function confirmAction(title, message) {
  return new Promise(resolve => { store.confirm = { title, message, resolve }; });
}

export async function loadTables() {
  store.tables = await api('/api/tables');
  store.tableCache = Object.fromEntries(store.tables.map(table => [table.id, table]));
}

export async function getTable(tableId) {
  if (!store.tableCache[tableId]) store.tableCache[tableId] = await api(`/api/tables/${tableId}`);
  return store.tableCache[tableId];
}

/** 連結目標的顯示欄位：目標 Table 第一個啟用中的文字欄位；沒有就顯示 Record Id 前 8 碼。 */
export function displayFieldOf(table) {
  return table?.fields.find(field => field.isActive && field.type === 'text') ?? null;
}

export function recordLabel(table, record) {
  const field = displayFieldOf(table);
  const value = field ? record?.data?.[field.fieldKey] : null;
  return value ? String(value) : `#${record?.id?.slice(0, 8) ?? '?'}`;
}

export function optionKey(label, index) {
  const ascii = label.toLowerCase().trim().replace(/\s+/g, '_').replace(/[^a-z0-9_]/g, '');
  return ascii || `option_${index + 1}`;
}

export function parseOptions(text) {
  return text.split(',')
    .map(value => value.trim())
    .filter(Boolean)
    .map((label, index) => ({ value: optionKey(label, index), label, isActive: true }));
}

export function emptyFieldDraft() {
  return {
    label: '',
    fieldKey: '',
    type: 'text',
    required: false,
    numberMode: 'decimal',
    optionsText: '',
    linkedTableId: '',
    defaultValue: '',
  };
}

/** 組成建立欄位 API 的 JSON。單選選項以逗號分隔的顯示名稱轉成固定 value。 */
export function toFieldPayload(draft, expectedVersion) {
  const field = {
    fieldKey: draft.fieldKey.trim(),
    label: draft.label.trim(),
    type: draft.type,
    required: Boolean(draft.required),
    expectedVersion,
  };
  if (draft.type === 'number') field.numberMode = numberModeOf(draft.numberMode);
  if (draft.type === 'singleSelect') field.options = parseOptions(draft.optionsText);
  if (draft.type === 'link' && draft.linkedTableId) field.linkedTableId = draft.linkedTableId;
  if (draft.includeDefault) {
    const value = defaultValueForPayload(draft);
    if (value !== undefined) field.defaultValue = value;
  }
  return field;
}

export function firstTextField(table) {
  return table?.fields.find(field => field.isActive && field.type === 'text') ?? null;
}
