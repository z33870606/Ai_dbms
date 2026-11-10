// 匯入資料到既有資料表：檔案欄位對到資料表欄位、錯誤寫成白話。轉換與驗證都在後端。

/** 可以接收匯入值的欄位（計算、帶入由系統算）。 */
export function importableFields(table) {
  return (table?.fields || []).filter(field => field.isActive && !['formula', 'lookup'].includes(field.type));
}

const norm = value => String(value ?? '').trim().toLocaleLowerCase();

/** 依名稱自動對應（不分大小寫、去前後空白）；同一欄位只對一次，對不到的不匯入（null）。 */
export function autoMatch(headers, fields) {
  const used = new Set();
  return headers.map(header => {
    const field = fields.find(item => !used.has(item.id) && norm(item.label) === norm(header));
    if (!field) return null;
    used.add(field.id);
    return field.id;
  });
}

const reasons = {
  invalid_type: '不是數字',
  invalid_decimal: '不是數字',
  invalid_integer: '要是整數',
  invalid_date: '看不懂的日期',
  invalid_option: '不在選項裡',
  inactive_option: '選項已停用',
  link_not_found: '找不到這筆',
  link_ambiguous: '同名的有好幾筆',
  required: '必填，現在是空的',
  field_required: '必填，現在是空的',
  text_too_long: '字數太多',
  text_too_short: '字數太少',
  invalid_email: '不是 Email',
  number_below_minimum: '比下限小',
  number_above_maximum: '比上限大',
  formula_divide_by_zero: '計算會除以零',
  formula_overflow: '計算結果太大',
};

/** 422 的逐列錯誤 → 「第 5 列「數量」：不是數字（很多）」；列號對應 Excel（第 1 列是標題）。 */
export function errorLines(rows, fileRows) {
  const lines = [];
  for (const row of rows || []) {
    for (const error of row.errors || []) {
      const reason = reasons[error.code] || '不符合欄位規則';
      const raw = ['invalid_type', 'invalid_date', 'invalid_option', 'link_not_found', 'link_ambiguous'].includes(error.code) ? error.message : '';
      lines.push(`第 ${row.index + 2} 列「${error.fieldLabel}」：${reason}${raw ? `（${raw}）` : ''}`);
    }
  }
  return lines;
}
