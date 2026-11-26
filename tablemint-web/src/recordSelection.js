// 資料表格線的勾選：勾了才出現「刪除所選」。只記 Id，換頁或重新讀取後只保留還在畫面上的。

/** 勾選或取消一筆。 */
export function toggleSelected(ids, id) {
  return ids.includes(id) ? ids.filter(item => item !== id) : [...ids, id];
}

/** 表頭的全選：這一頁都勾了就全部取消，否則把這一頁全部勾上。 */
export function toggleAllSelected(ids, pageIds) {
  const all = pageIds.length > 0 && pageIds.every(id => ids.includes(id));
  return all ? ids.filter(id => !pageIds.includes(id)) : [...new Set([...ids, ...pageIds])];
}

/** 重新讀取後，只保留還在這一頁的勾選。 */
export function keepSelected(ids, pageIds) {
  return ids.filter(id => pageIds.includes(id));
}

/** 送審中或已核准的資料不能刪除（與後端規則相同，前端只是不讓它被勾）。 */
export function canDeleteRecord(record) {
  return !['pending', 'approved'].includes(record?.approval?.state);
}
