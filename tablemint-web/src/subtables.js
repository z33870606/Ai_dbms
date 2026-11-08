/** 合併清單與快取。同一張 Table 以快取為準，因為單筆讀取可能比清單新。 */
export function listWorkspaceTables(tables, cache) {
  const byId = new Map();
  for (const table of tables || []) {
    if (table?.id) byId.set(table.id, table);
  }
  for (const table of Object.values(cache || {})) {
    if (table?.id) byId.set(table.id, table);
  }
  return [...byId.values()];
}

/**
 * 子表格：Workspace 裡另一張 Table，有啟用中的 Link 指向目前這張 Table。
 * 同一張子表若有多個這樣的 Link，每個 Link 各算一個區塊。
 */
export function subtablesOf(parent, tables) {
  if (!parent?.id) return [];
  const found = [];
  for (const table of tables || []) {
    if (!table?.id || table.id === parent.id) continue;
    for (const field of table.fields || []) {
      if (field.isActive && field.type === 'link' && field.linkedTableId === parent.id) {
        found.push({ table, linkField: field });
      }
    }
  }
  found.sort((left, right) => {
    // 明細（isDetail）排前面，「連到這筆的其他資料」排後面。
    const byKind = Number(!!right.linkField.isDetail) - Number(!!left.linkField.isDetail);
    if (byKind !== 0) return byKind;
    const byName = (left.table.name || '').localeCompare(right.table.name || '', 'zh-Hant');
    if (byName !== 0) return byName;
    return (left.linkField.fieldKey || '').localeCompare(right.linkField.fieldKey || '');
  });
  return found;
}

/** 子表格欄位：隱藏指向母表的 Link，以及從那個 Link 帶出的 Lookup。 */
export function subtableColumns(table, linkField) {
  return (table?.fields || []).filter(field => {
    if (!field.isActive) return false;
    if (linkField && field.id === linkField.id) return false;
    if (field.type === 'lookup' && linkField && field.lookupSourceFieldId === linkField.id) return false;
    return true;
  });
}

/** 明細區標題：明細直接用表名；一般連結的反向清單寫「連到這筆的〔表名〕」。 */
export function subtableTitle(entry, entries) {
  const heading = subtableHeading(entry, entries);
  return entry.linkField.isDetail ? heading : `連到這筆的${heading}`;
}

export function subtableHeading(entry, entries) {
  const name = entry.table.name || '子表';
  const duplicates = (entries || []).filter(item => item.table.id === entry.table.id).length > 1;
  const title = duplicates ? `${name}（${entry.linkField.label || entry.linkField.fieldKey}）` : name;
  return title;
}
