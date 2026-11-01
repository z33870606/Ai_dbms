export const inlineFieldTypes = ['text', 'number', 'date', 'singleSelect'];

export function canInlineEdit(field) {
  return inlineFieldTypes.includes(field?.type);
}

/** 把儲存格輸入轉成 PATCH 的值。空的非必填欄位送 null。 */
export function parseInlineValue(field, raw) {
  const text = raw == null ? '' : String(raw).trim();
  if (!text) {
    if (field.required) return { error: `請填寫${field.label}` };
    return { value: null };
  }
  if (field.type === 'number') {
    const number = Number(text);
    if (!Number.isFinite(number)) return { error: `${field.label}必須是數字` };
    if (Math.abs(number) > Number.MAX_SAFE_INTEGER) {
      return { error: `${field.label}的數字太大，無法精確保存。` };
    }
    if (field.numberMode === 'integer' && !Number.isInteger(number)) {
      return { error: `${field.label}必須是整數` };
    }
    return { value: number };
  }
  if (field.type === 'date' && !/^\d{4}-\d{2}-\d{2}$/.test(text)) {
    return { error: `${field.label}必須是 YYYY-MM-DD` };
  }
  return { value: text };
}
