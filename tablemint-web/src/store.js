import { reactive } from 'vue';
import { api } from './api';
import { numberModeOf } from './fieldDraft';
import { allocateFieldKey } from './fieldKey';

export { allocateFieldKey };

export { fieldTypeLabel, fieldTypeNames } from './fieldTypes';
export { displayFieldOf, recordLabel } from './recordNames';
export const roleNames = { admin: '管理者', editor: '可編輯', viewer: '可檢視' };
export const INVITE_STORAGE_KEY = 'tablemint_invite';

export const store = reactive({
  authEnabled: false,
  // 免登入但可切換工作區（5090 驗證環境）。
  multiWorkspace: false,
  // 驗證環境（5090）的示範身分切換；正式環境沒有。
  demoIdentities: false,
  // 自己是管理者、已刪除的工作區（下拉選單「已刪除的工作區」）。
  deletedWorkspaces: [],
  user: null,
  role: 'admin',
  workspaces: [],
  currentWorkspaceId: null,
  tables: [],
  // 頁面：側欄列出目前的人看得到的頁面；previewRoleId 是管理者「以〔職務〕預覽」中的職務。
  pages: [],
  previewRoleId: '',
  // 使用與建置分開：所有人預設在「使用」（自己的頁面與收件匣）；管理者按「管理」或「編輯這一頁」才進「建置」。
  building: false,
  // 工作區的職務（倉管、出貨……）；myJobRoles 是自己的職務，canOpenTables 決定側欄是否列出資料表與關聯圖。
  jobRoles: [],
  myJobRoles: [],
  canOpenTables: true,
  toast: null,
  confirm: null,
  linkedRevision: 0,
  // 連結欄位顯示用：tableId -> Table schema，避免每列重複讀取。
  tableCache: {},
});

/** 管理者（建置者）本人，不受預覽影響：用在「以〔職務〕預覽」選單與結束預覽。 */
export function isAdmin() { return store.role === 'admin'; }
/** 能不能進「建置」（管理）：管理者本人，預覽職務時不行。 */
export function canBuild() { return store.role === 'admin' && !store.previewRoleId; }
/** 能不能顯示建置用的按鈕：只在「建置」裡。「使用」與預覽職務時一律隱藏，讓畫面跟成員本人看到的一樣（授權仍在後端）。 */
export function canManageSchema() { return canBuild() && store.building; }
export function canEditRecords() { return ['admin', 'editor'].includes(store.role); }
/** 能不能開「資料」區：管理者在建置裡可以（預覽時依該職務）；其他人要職務勾了「也能開資料表」（在使用端）。 */
export function canSeeTables() {
  if (store.previewRoleId) return !!store.jobRoles.find(role => role.id === store.previewRoleId)?.canOpenTables;
  return store.role === 'admin' ? store.building : store.canOpenTables;
}

export async function loadJobRoles() {
  try { store.jobRoles = await api('/api/job-roles'); } catch { store.jobRoles = []; }
}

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

/** 建表面板的欄位 JSON（文字、數字、日期、單選）。單選選項以逗號分隔的顯示名稱轉成固定 value。 */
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
  return field;
}

export function firstTextField(table) {
  return table?.fields.find(field => field.isActive && field.type === 'text') ?? null;
}
