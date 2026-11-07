import { reactive } from 'vue';
import { api } from './api';
import { defaultValueForPayload, numberModeOf } from './fieldDraft';
import { allocateFieldKey } from './fieldKey';

export { allocateFieldKey, defaultValueForPayload };

export { fieldTypeLabel, fieldTypeNames } from './fieldTypes';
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
  linkedRevision: 0,
  // 連結欄位顯示用：tableId -> Table schema，避免每列重複讀取。
  tableCache: {},
});

export function canManageSchema() { return !store.authEnabled || store.role === 'admin'; }
export function canEditRecords() { return !store.authEnabled || ['admin', 'editor'].includes(store.role); }

let toastTimer = 0;
// 錯誤要讓人讀得完：停留較久且可手動關閉；一般成功提示維持短暫。
export const TOAST_DURATION = { normal: 3500, error: 9000 };
/** action：可選的按鈕 { label, run }，例如刪除被擋時「查看」。 */
export function showToast(message, tone = 'normal', action = null) {
  store.toast = { message, tone, action };
  window.clearTimeout(toastTimer);
  toastTimer = window.setTimeout(() => { store.toast = null; }, TOAST_DURATION[tone] ?? TOAST_DURATION.normal);
}
export function dismissToast() {
  window.clearTimeout(toastTimer);
  store.toast = null;
}

export function confirmAction(title, message, confirmLabel = '確認') {
  return new Promise(resolve => { store.confirm = { title, message, confirmLabel, resolve }; });
}

export async function loadTables() {
  store.tables = await api('/api/tables');
  store.tableCache = Object.fromEntries(store.tables.map(table => [table.id, table]));
}

export async function getTable(tableId) {
  if (!store.tableCache[tableId]) store.tableCache[tableId] = await api(`/api/tables/${tableId}`);
  return store.tableCache[tableId];
}

/** 連結目標的顯示欄位：Table 設定的顯示欄位，未設定時用第一個啟用中的文字欄位；都沒有就顯示 Record Id 前 8 碼。 */
export function displayFieldOf(table) {
  const chosen = table?.displayFieldId && table.fields.find(field => field.id === table.displayFieldId && field.isActive);
  return chosen || (table?.fields.find(field => field.isActive && field.type === 'text') ?? null);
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
    lookupSourceFieldId: '',
    lookupTargetFieldId: '',
    formulaMode: 'expression',
    expression: '',
    rollupLinkFieldId: '',
    rollupSourceFieldId: '',
    defaultValue: '',
  };
}

/** 查找欄的顯示文字。目標欄位停用、缺少或沒有值時回傳空字串。 */
export function lookupDisplay(table, targetFieldId, record) {
  const field = table?.fields.find(item => item.id === targetFieldId);
  if (!field?.isActive || !['text', 'number', 'date', 'singleSelect'].includes(field.type)) return '';
  const value = record?.data?.[field.fieldKey];
  if (value == null || value === '') return '';
  if (field.type === 'singleSelect') {
    return field.options.find(option => option.value === value)?.label || '';
  }
  return String(value);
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
  if (draft.type === 'lookup') {
    field.required = false;
    if (draft.lookupSourceFieldId) field.lookupSourceFieldId = draft.lookupSourceFieldId;
    if (draft.lookupTargetFieldId) field.lookupTargetFieldId = draft.lookupTargetFieldId;
  }
  if (draft.type === 'formula') {
    field.required = false;
    if (draft.formulaMode === 'rollup') {
      if (draft.rollupLinkFieldId) field.rollupLinkFieldId = draft.rollupLinkFieldId;
      if (draft.rollupSourceFieldId) field.rollupSourceFieldId = draft.rollupSourceFieldId;
    } else if (draft.expression?.trim()) {
      field.expression = draft.expression.trim();
    }
  }
  if (draft.includeDefault) {
    const value = defaultValueForPayload(draft);
    if (value !== undefined) field.defaultValue = value;
  }
  return field;
}

export function firstTextField(table) {
  return table?.fields.find(field => field.isActive && field.type === 'text') ?? null;
}
