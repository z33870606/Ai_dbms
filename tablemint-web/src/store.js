import { reactive } from 'vue';
import { api } from './api';
import { defaultValueForPayload, numberModeOf } from './fieldDraft';
import { allocateFieldKey } from './fieldKey';

export { allocateFieldKey, defaultValueForPayload };

export const fieldTypeNames = {
  text: '文字',
  number: '數字',
  date: '日期',
  singleSelect: '單選',
  link: '連結其他表單',
  lookup: '同步帶入',
};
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
export function showToast(message, tone = 'normal') {
  store.toast = { message, tone };
  window.clearTimeout(toastTimer);
  toastTimer = window.setTimeout(() => { store.toast = null; }, 3500);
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
    lookupSourceFieldId: '',
    lookupTargetFieldId: '',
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
  if (draft.includeDefault) {
    const value = defaultValueForPayload(draft);
    if (value !== undefined) field.defaultValue = value;
  }
  return field;
}

export function firstTextField(table) {
  return table?.fields.find(field => field.isActive && field.type === 'text') ?? null;
}

function linkedTableOf(tableId) {
  if (!tableId) return null;
  return store.tables.find(item => item.id === tableId) || store.tableCache[tableId] || null;
}

/** 欄位列表與表頭用的關聯說明。一般欄位回傳 null。 */
export function fieldRelation(table, field) {
  if (field.type === 'link') {
    const name = linkedTableOf(field.linkedTableId)?.name || '未指定';
    return { icon: '🔗', text: `連結至：${name}` };
  }
  if (field.type === 'lookup') {
    const source = table?.fields?.find(item => item.id === field.lookupSourceFieldId);
    const linked = linkedTableOf(source?.linkedTableId);
    const target = linked?.fields?.find(item => item.id === field.lookupTargetFieldId);
    return { icon: '🔒', text: `同步自：${source?.label || '連結'} > ${target?.label || '欄位'}` };
  }
  return null;
}

export function lookupTooltip(table, field) {
  const source = table?.fields?.find(item => item.id === field.lookupSourceFieldId);
  const name = linkedTableOf(source?.linkedTableId)?.name || source?.label || '來源表單';
  return `此欄位由「${name}」自動同步，點擊關聯標籤即可修改原始資料`;
}
