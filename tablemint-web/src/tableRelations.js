// 資料表之間的關係：誰是誰的子表格、哪個欄位連到哪張表。純函式，供側欄、頁首與欄位清單共用。

/** 子表格指回上層的連結欄（isDetail）；不是子表格回傳 null。 */
export function parentLinkOf(table) {
  return (table?.fields || []).find(field =>
    field.isActive && field.type === 'link' && field.isDetail && field.linkedTableId && field.linkedTableId !== table.id) || null;
}

/** 上層資料表；找不到（不是子表格或上層已刪除）回傳 null。 */
export function parentTableOf(table, tables) {
  const link = parentLinkOf(table);
  return link ? (tables || []).find(item => item.id === link.linkedTableId) || null : null;
}

/** 這張表的子表格（依清單原順序）。 */
export function childTablesOf(table, tables) {
  return (tables || []).filter(item => item.id !== table?.id && parentLinkOf(item)?.linkedTableId === table?.id);
}

/**
 * 側欄用：子表格排在上層正下方並縮排。保留原本順序；上層不存在或成環時當作最上層。
 * 回傳 [{ table, depth }]。
 */
export function tableTree(tables) {
  const list = tables || [];
  const ids = new Set(list.map(table => table.id));
  const parentId = new Map();
  for (const table of list) {
    const link = parentLinkOf(table);
    if (link && ids.has(link.linkedTableId)) parentId.set(table.id, link.linkedTableId);
  }
  // 成環（A 是 B 的子表、B 又是 A 的子表）時，環上的表都當最上層。
  for (const table of list) {
    const seen = new Set([table.id]);
    let current = parentId.get(table.id);
    while (current) {
      if (seen.has(current)) { for (const id of seen) parentId.delete(id); break; }
      seen.add(current);
      current = parentId.get(current);
    }
  }
  const children = new Map();
  for (const table of list) {
    const parent = parentId.get(table.id);
    if (parent) children.set(parent, [...(children.get(parent) || []), table]);
  }
  const out = [];
  const visit = (table, depth) => {
    out.push({ table, depth });
    for (const child of children.get(table.id) || []) visit(child, depth + 1);
  };
  for (const table of list) if (!parentId.has(table.id)) visit(table, 0);
  return out;
}

/**
 * 欄位清單的類型文字，寫出關係對象：連到「客戶名單」、上層「訂單主檔」、從「客戶」帶入。
 * 其他類型回傳 null，由呼叫端用一般類型名稱。
 */
export function relationText(field, table, tables) {
  const nameOf = id => (tables || []).find(item => item.id === id)?.name || '已刪除的資料表';
  if (field.type === 'link' && field.linkedTableId) {
    return field.isDetail ? `上層「${nameOf(field.linkedTableId)}」` : `連到「${nameOf(field.linkedTableId)}」`;
  }
  if (field.type === 'lookup') {
    const source = (table?.fields || []).find(item => item.id === field.lookupSourceFieldId);
    return source ? `從「${source.label}」帶入` : null;
  }
  return null;
}
