import { api, buildQuery } from './api';
import { getTable, recordLabel } from './store';

// 分組統計、頁面依連結欄分組時，伺服器回傳的是資料 Id；畫面上換成那筆資料的名稱（同格線與詳情的命名規則）。
// 找不到的 Id（已刪除或在回收區）標成「已刪除的資料」。
export async function fetchRecordNames(tableId, ids) {
  const wanted = [...new Set((ids || []).filter(Boolean))];
  if (!tableId || !wanted.length) return {};
  const table = await getTable(tableId);
  const names = {};
  for (let start = 0; start < wanted.length; start += 100) {
    const chunk = wanted.slice(start, start + 100);
    const page = await api(`/api/tables/${tableId}/records?${buildQuery({ page: 1, pageSize: 100, ids: chunk.join(',') })}`);
    for (const record of page.items) names[record.id] = recordLabel(table, record);
  }
  for (const id of wanted) if (!names[id]) names[id] = '（已刪除的資料）';
  return names;
}
