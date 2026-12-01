// 資料區（2026-11-29 第二批）：左邊的樹狀目錄、清單＋表單的左欄清單。純函式，畫面與測試共用。
import { tableTree } from './tableRelations.js';
import { displayFieldOf } from './recordNames.js';
import { fixedNumber } from './fieldTypes.js';

/** 清單在名稱欄後面最多幾個摘要欄位（與後端 MaxSummaryFields 相同）；自動挑最多 AUTO_SUMMARY_FIELDS 個。 */
export const MAX_SUMMARY_FIELDS = 8;
export const AUTO_SUMMARY_FIELDS = 7;

/**
 * 樹狀目錄的分組：明細表（isDetail 連結）縮排在主表底下；被別的表參照（明細指回主表的連結不算）、本身不是明細的表
 * 歸進「基本資料」（2026-12-01，例如客戶、商品、供應商）。
 * 分組完全由連結判斷，不需要設定。回傳 [{ key, label, rows: [{ table, depth }] }]，空的組不回傳。
 */
export function dataDirectory(tables) {
  const list = tables || [];
  const rows = tableTree(list);
  const referrers = new Map();
  for (const table of list) {
    for (const field of table.fields || []) {
      if (!field.isActive || field.type !== 'link' || field.isDetail || !field.linkedTableId || field.linkedTableId === table.id) continue;
      referrers.set(field.linkedTableId, new Set([...(referrers.get(field.linkedTableId) || []), table.id]));
    }
  }
  // 依最上層的表分段：最上層被別的表參照就整段（含它的明細）歸進基本資料。
  const main = [], basics = [];
  let target = main;
  for (const row of rows) {
    if (row.depth === 0) target = (referrers.get(row.table.id)?.size || 0) >= 1 ? basics : main;
    target.push(row);
  }
  return [
    { key: 'main', label: '', rows: main },
    { key: 'basics', label: '基本資料', rows: basics },
  ].filter(group => group.rows.length);
}

/**
 * 清單頁在名稱欄後面顯示的欄位：管理者勾選的（依順序，最多 8 個）；沒勾就自動挑最多 7 個（2026-12-01）：
 * 第一個連結欄（例如出貨單的客戶）、必填、日期、單選（狀態）、數字與計算欄，依表上的欄位順序排。
 */
export function summaryFields(table) {
  const active = (table?.fields || []).filter(field => field.isActive);
  const name = displayFieldOf(table);
  const chosen = (table?.summaryFieldIds || []).map(id => active.find(field => field.id === id)).filter(field => field && field.id !== name?.id);
  if (chosen.length) return chosen.slice(0, MAX_SUMMARY_FIELDS);
  const ordered = [...active].sort((a, b) => (a.position ?? 0) - (b.position ?? 0)).filter(field => field.id !== name?.id);
  const firstLink = ordered.find(field => field.type === 'link');
  const rank = field => field === firstLink ? 0
    : field.required && !['link', 'lookup'].includes(field.type) ? 1
      : field.type === 'date' ? 2 : field.type === 'singleSelect' ? 3 : ['number', 'formula'].includes(field.type) ? 4 : 9;
  const picked = ordered.filter(field => rank(field) < 9).sort((a, b) => rank(a) - rank(b)).slice(0, AUTO_SUMMARY_FIELDS);
  return ordered.filter(field => picked.includes(field));
}

/** 清單頁預設的排序：有日期欄的表依第一個日期欄（必填的優先）新的在前；沒有就依建立時間新的在前。 */
export function newestSort(table) {
  const dates = (table?.fields || []).filter(field => field.isActive && field.type === 'date').sort((a, b) => (a.position ?? 0) - (b.position ?? 0));
  const field = dates.find(item => item.required) || dates[0];
  return field ? [{ fieldId: field.id, direction: 'desc' }] : [];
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

/** 資料區一進去先開的表：上面那組（不是基本資料）裡第一張有明細表的主表（例如出貨單）；沒有就第一張。 */
export function firstMainTable(tables) {
  const groups = dataDirectory(tables);
  const rows = groups.find(group => group.key === 'main')?.rows || groups[0]?.rows || [];
  const withChildren = rows.find((row, index) => row.depth === 0 && rows[index + 1]?.depth > 0);
  return (withChildren || rows[0])?.table || null;
}
