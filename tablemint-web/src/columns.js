export const defaultVisibleColumnCount = 12;

/** 帶入與公式（含統計明細的加總／筆數）是系統算出的結果，預設列表一律顯示。 */
const computedTypes = new Set(['lookup', 'formula']);

export function activeFieldKeys(fields) {
  return (fields || []).filter(field => field.isActive).map(field => field.fieldKey);
}

/**
 * 沒有存過時顯示前 12 個啟用欄位，再加上之後的所有計算欄位，依原欄位順序；
 * 存的鍵都已不在這張表上時改顯示全部。
 */
export function visibleFieldKeys(fields, stored) {
  const activeFields = (fields || []).filter(field => field.isActive);
  const active = activeFields.map(field => field.fieldKey);
  if (!Array.isArray(stored)) {
    return activeFields
      .filter((field, index) => index < defaultVisibleColumnCount || computedTypes.has(field.type))
      .map(field => field.fieldKey);
  }
  const kept = stored.filter(key => active.includes(key));
  if (!kept.length) return active;
  return active.filter(key => kept.includes(key));
}

export function toggleVisibleField(fields, visible, fieldKey) {
  const active = activeFieldKeys(fields);
  const current = new Set(visible.length ? visible : active);
  if (current.has(fieldKey)) {
    if (current.size <= 1) return { keys: active.filter(key => current.has(key)), rejected: true };
    current.delete(fieldKey);
  } else {
    current.add(fieldKey);
  }
  return { keys: active.filter(key => current.has(key)), rejected: false };
}
