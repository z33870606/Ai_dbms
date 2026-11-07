import { api, buildQuery } from './api';
import { getTable, recordLabel } from './store';
import { linkIds, missingLinkLabel } from './history';

/** 查連結值的名稱；查不到的（已刪除或不存在）標示「已刪除」。回傳 { `${fieldKey}:${id}`: 名稱 }。 */
export async function loadLinkLabels(table, items) {
  const labels = {};
  for (const { field, ids } of linkIds(table, items)) {
    try {
      const target = await getTable(field.linkedTableId);
      const page = await api(`/api/tables/${field.linkedTableId}/records?${buildQuery({ page: 1, pageSize: 100, ids: ids.join(',') })}`);
      for (const record of page.items) labels[`${field.fieldKey}:${record.id}`] = recordLabel(target, record);
      // 一次查完整批時，沒回來的就是已刪除（在回收區）或不存在的資料，直接說明而不是只露出 Id。
      if (ids.length <= 100) {
        for (const id of ids) labels[`${field.fieldKey}:${id}`] ??= missingLinkLabel(id);
      }
    } catch { /* 名稱查不到不影響紀錄顯示 */ }
  }
  return labels;
}
