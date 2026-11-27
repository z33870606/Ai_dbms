export const defaultVisibleColumnCount = 12;

/** 公式（含統計明細的加總／筆數）是這張表算出的結果，預設一律顯示。 */
const computedTypes = new Set(['formula']);

/**
 * 沒有存過時顯示前 12 個啟用欄位（不含自動帶入欄），再加上之後的所有計算欄，依原欄位順序；
 * 存的鍵都已不在這張表上時改顯示全部。
 * 自動帶入欄是別張表的資料，預設不擠在表格上：在「顯示欄位」勾選，或打開一筆就看得到。
 */
export function visibleFieldKeys(fields, stored) {
  const activeFields = (fields || []).filter(field => field.isActive);
  const active = activeFields.map(field => field.fieldKey);
  if (!Array.isArray(stored)) {
    return activeFields
      .filter(field => field.type !== 'lookup')
      .filter((field, index) => index < defaultVisibleColumnCount || computedTypes.has(field.type))
      .map(field => field.fieldKey);
  }
  const kept = stored.filter(key => active.includes(key));
  if (!kept.length) return active;
  return active.filter(key => kept.includes(key));
}

/**
 * 可收放的連結欄：目前顯示的欄位中，有自動帶入欄以它為來源的連結欄 Id。
 * 沒有帶入欄的連結欄不給收放按鈕。
 */
export function collapsibleLinkIds(fields) {
  const shown = fields || [];
  const linkIds = new Set(shown.filter(field => field.type === 'link').map(field => field.id));
  return [...new Set(shown
    .filter(field => field.type === 'lookup' && linkIds.has(field.lookupSourceFieldId))
    .map(field => field.lookupSourceFieldId))];
}

/** 收起的連結欄，其自動帶入欄從格線隱藏；其他欄位與順序不變。 */
export function hideCollapsedLookups(fields, collapsedIds) {
  const collapsed = new Set(collapsedIds || []);
  return (fields || []).filter(field => !(field.type === 'lookup' && collapsed.has(field.lookupSourceFieldId)));
}

/** 切換一個連結欄的收放；回傳新的收起清單。 */
export function toggleCollapsedLink(collapsedIds, linkId) {
  const current = new Set(collapsedIds || []);
  if (current.has(linkId)) current.delete(linkId); else current.add(linkId);
  return [...current];
}


/**
 * 名稱欄（別的表連過來時顯示這欄）固定在表格第一欄，而且一定顯示（同 Airtable 的主要欄位）。
 * fields：要顯示的欄位（依順序）；nameField：名稱欄，沒有時原樣回傳。
 */
export function pinNameField(fields, nameField) {
  if (!nameField) return fields || [];
  return [nameField, ...(fields || []).filter(field => field.id !== nameField.id)];
}

/** 把 id 移到 beforeId 前面；beforeId 不在清單裡時放最後。回傳新順序（不改原陣列）。 */
export function moveIdBefore(ids, id, beforeId) {
  if (id === beforeId || !ids.includes(id)) return [...ids];
  const rest = ids.filter(item => item !== id);
  const index = rest.indexOf(beforeId);
  if (index < 0) return [...rest, id];
  rest.splice(index, 0, id);
  return rest;
}
