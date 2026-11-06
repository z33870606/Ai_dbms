import { api, buildQuery } from './api';
import { getTable, recordLabel } from './store';
import { linkIds } from './history';

/** 查連結值的名稱（含已刪除時查不到者略過，畫面改顯示 Id 前 8 碼）。回傳 { `${fieldKey}:${id}`: 名稱 }。 */
export async function loadLinkLabels(table, items) {
  const labels = {};
  for (const { field, ids } of linkIds(table, items)) {
    try {
      const target = await getTable(field.linkedTableId);
      const page = await api(`/api/tables/${field.linkedTableId}/records?${buildQuery({ page: 1, pageSize: 100, ids: ids.join(',') })}`);
      for (const record of page.items) labels[`${field.fieldKey}:${record.id}`] = recordLabel(target, record);
    } catch { /* 名稱查不到不影響紀錄顯示 */ }
  }
  return labels;
}
