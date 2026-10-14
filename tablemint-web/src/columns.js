export function activeFieldKeys(fields) {
  return (fields || []).filter(field => field.isActive).map(field => field.fieldKey);
}

/** 沒有存過、或存的鍵都已不在這張表上時，顯示全部啟用欄位。 */
export function visibleFieldKeys(fields, stored) {
  const active = activeFieldKeys(fields);
  if (!Array.isArray(stored)) return active;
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
