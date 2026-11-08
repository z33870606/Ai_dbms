// 一筆資料在畫面上的名稱（確認框、回收區、詳情頁首、連結選單）。

/** 連結目標的顯示欄位：Table 設定的顯示欄位，未設定時用第一個啟用中的文字欄位。 */
export function displayFieldOf(table) {
  const chosen = table?.displayFieldId && table.fields.find(field => field.id === table.displayFieldId && field.isActive);
  return chosen || (table?.fields.find(field => field.isActive && field.type === 'text') ?? null);
}

/**
 * 有顯示欄位就用它；沒有時（例如訂單明細只有連結與數字）改用連結對象的名稱與帶入的文字組成，
 * 例如「ORD20260098 · 藍牙耳機」，最多兩段。linkLabels 是 `${fieldKey}:${recordId}` → 名稱。
 * 都沒有才顯示 Id 前 8 碼。
 */
export function recordLabel(table, record, linkLabels = null) {
  const field = displayFieldOf(table);
  const value = field ? record?.data?.[field.fieldKey] : null;
  if (value) return String(value);
  const fields = [...(table?.fields || [])].filter(item => item.isActive).sort((a, b) => a.position - b.position);
  const parts = [];
  for (const item of fields) {
    if (item.type !== 'link') continue;
    const id = record?.data?.[item.fieldKey];
    const label = id && linkLabels?.[`${item.fieldKey}:${id}`];
    if (label && !parts.includes(label)) parts.push(label);
  }
  for (const item of fields) {
    if (parts.length >= 2) break;
    if (item.type !== 'lookup') continue;
    const text = record?.lookups?.[item.fieldKey];
    if (text == null || text === '' || !Number.isNaN(Number(text))) continue;
    if (!parts.includes(String(text))) parts.push(String(text));
  }
  if (parts.length) return parts.slice(0, 2).join(' · ');
  return `#${record?.id?.slice(0, 8) ?? '?'}`;
}
