// 資料區（2026-11-29 第二批）：左邊的樹狀目錄、清單＋表單的左欄清單。純函式，畫面與測試共用。
import { tableTree } from './tableRelations.js';
import { displayFieldOf } from './recordNames.js';
import { fixedNumber } from './fieldTypes.js';

/** 清單在名稱欄後面最多幾個摘要欄位（加上名稱共 5 欄，與後端 MaxSummaryFields 相同）。 */
export const MAX_SUMMARY_FIELDS = 4;

/**
 * 樹狀目錄的分組：明細表（isDetail 連結）縮排在主表底下；被兩張以上的表參照、本身不是明細的表歸進「基本資料」。
 * 分組完全由連結判斷，不需要設定。回傳 [{ key, label, rows: [{ table, depth }] }]，空的組不回傳。
 */
export function dataDirectory(tables) {
  const list = tables || [];
  const rows = tableTree(list);
  const referrers = new Map();
  for (const table of list) {
    for (const field of table.fields || []) {
      if (!field.isActive || field.type !== 'link' || !field.linkedTableId || field.linkedTableId === table.id) continue;
      referrers.set(field.linkedTableId, new Set([...(referrers.get(field.linkedTableId) || []), table.id]));
    }
  }
  // 依最上層的表分段：最上層被兩張以上的表參照就整段（含它的明細）歸進基本資料。
  const main = [], basics = [];
  let target = main;
  for (const row of rows) {
    if (row.depth === 0) target = (referrers.get(row.table.id)?.size || 0) >= 2 ? basics : main;
    target.push(row);
  }
  return [
    { key: 'main', label: '', rows: main },
    { key: 'basics', label: '基本資料', rows: basics },
  ].filter(group => group.rows.length);
}

const autoTypes = ['date', 'singleSelect'];
/**
 * 左欄清單在名稱欄後面顯示的欄位：管理者勾選的（依順序），沒勾就自動挑必填、日期、單選（狀態）欄，最多 4 個。
 */
export function summaryFields(table) {
  const active = (table?.fields || []).filter(field => field.isActive);
  const name = displayFieldOf(table);
  const chosen = (table?.summaryFieldIds || []).map(id => active.find(field => field.id === id)).filter(field => field && field.id !== name?.id);
  if (chosen.length) return chosen.slice(0, MAX_SUMMARY_FIELDS);
  const ordered = [...active].sort((a, b) => (a.position ?? 0) - (b.position ?? 0)).filter(field => field.id !== name?.id);
  const picked = ordered.filter(field => (field.required && field.type !== 'link' && field.type !== 'lookup') || autoTypes.includes(field.type));
  return picked.slice(0, MAX_SUMMARY_FIELDS);
}

/** 清單一格的文字：單選顯示選項名稱、連結顯示對方名稱（labels：`${fieldKey}:${id}` → 名稱）、帶入用讀出的值、計算欄照小數位數。 */
export function cellText(field, record, labels = {}) {
  if (!field || !record) return '';
  if (field.type === 'lookup') return record.lookups?.[field.fieldKey] ?? '';
  const value = record.data?.[field.fieldKey];
  if (value == null || value === '') return '';
  if (field.type === 'singleSelect') return field.options?.find(option => option.value === value)?.label ?? String(value);
  if (field.type === 'link') return labels[`${field.fieldKey}:${value}`] || '…';
  if (field.type === 'number' || field.type === 'formula') return fixedNumber(field, value);
  return String(value);
}

/** 切換摘要欄位（欄名選單「顯示在清單」）：加在最後、拿掉時保留其他順序；超過上限回 null。 */
export function toggleSummary(table, fieldId) {
  const current = (table?.summaryFieldIds?.length ? table.summaryFieldIds : summaryFields(table).map(field => field.id))
    .filter(id => (table?.fields || []).some(field => field.id === id && field.isActive));
  if (current.includes(fieldId)) return current.filter(id => id !== fieldId);
  if (current.length >= MAX_SUMMARY_FIELDS) return null;
  return [...current, fieldId];
}

/** 上一筆、下一筆（目前這頁的清單順序）；到頭回 ''。 */
export function neighbour(ids, id, step) {
  const index = (ids || []).indexOf(id);
  if (index < 0) return '';
  return ids[index + step] || '';
}
