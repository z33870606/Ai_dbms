/** 數字子格式只接受既有的 integer / decimal，其餘視為小數。 */
export function numberModeOf(value) {
  return value === 'integer' ? 'integer' : 'decimal';
}

/**
 * 把表單上的預設補值轉成 API 的 defaultValue。
 * 空值回傳 undefined，呼叫端就不該送出必填欄位。
 */
export function defaultValueForPayload(draft) {
  const raw = draft?.defaultValue;
  if (raw == null || String(raw).trim() === '') return undefined;
  if (draft.type === 'number') {
    const number = Number(raw);
    if (!Number.isFinite(number) || Math.abs(number) > Number.MAX_SAFE_INTEGER) return undefined;
    if (numberModeOf(draft.numberMode) === 'integer' && !Number.isInteger(number)) return undefined;
    return number;
  }
  return String(raw).trim();
}
