// 使用者看到的公式用 [欄位名稱]，儲存時換成 {識別碼}，識別碼不會出現在畫面上。
// 只做文字轉換；語法與計算一律交給伺服器（/formulas/preview），避免前後端各算各的。

export const formulaInputTypes = ['number', 'formula', 'lookup'];

export function usableFields(fields, excludeId) {
  return (fields || []).filter(field =>
    field.isActive && formulaInputTypes.includes(field.type) && field.id !== excludeId);
}

/** [名稱] → {key}。找不到或同名多個時放進 unknown，讓畫面提示。 */
export function toStored(text, fields) {
  const unknown = [];
  const stored = String(text || '').replace(/\[([^\]]+)\]/g, (whole, label) => {
    const matches = (fields || []).filter(field => field.label === label.trim());
    if (matches.length !== 1) {
      unknown.push(label.trim());
      return whole;
    }
    return `{${matches[0].fieldKey}}`;
  });
  return { stored, unknown };
}

/** {key} → [名稱]；已刪除的欄位顯示為 [已刪除的欄位]。 */
export function toDisplay(expression, fields) {
  return String(expression || '').replace(/\{([A-Za-z][A-Za-z0-9_]*)\}/g, (_, key) => {
    const field = (fields || []).find(item => item.fieldKey === key);
    return `[${field ? field.label : '已刪除的欄位'}]`;
  });
}

/** 在游標位置插入文字，回傳新文字與新游標位置。 */
export function insertAt(text, start, end, snippet) {
  const before = text.slice(0, start);
  const after = text.slice(end);
  const pad = before && !/[\s(,]$/.test(before) ? ' ' : '';
  const value = `${before}${pad}${snippet}${after}`;
  return { value, caret: before.length + pad.length + snippet.length };
}

const serverMessages = [
  [/missing a closing parenthesis/i, '括號沒有成對'],
  [/IF needs three parts/i, 'IF 要寫成 IF(條件, 成立時, 不成立時)'],
  [/ROUND needs two parts/i, 'ROUND 要寫成 ROUND(數值, 小數位數)'],
  [/is not supported/i, '只支援 IF 與 ROUND 兩個函式'],
  [/a < b < c/i, '連續比較請改用 IF 分開寫'],
  [/cannot be used in a formula|unknown field/i, '只能使用數字、公式或帶入的數字欄位'],
  [/nested too deeply/i, '公式層數太多'],
  [/unexpected text|must contain numbers/i, '公式有看不懂的文字，請檢查運算符號'],
  [/required/i, '請輸入公式'],
];

export function friendlyFormulaError(message) {
  const found = serverMessages.find(([pattern]) => pattern.test(message || ''));
  return found ? found[1] : '公式無法計算，請檢查寫法';
}
