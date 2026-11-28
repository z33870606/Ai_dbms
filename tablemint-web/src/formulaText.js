// 使用者看到的公式用 [欄位名稱]，儲存時換成 {識別碼}，識別碼不會出現在畫面上。
// 只做文字轉換；語法與計算一律交給伺服器（/formulas/preview），避免前後端各算各的。

export const formulaInputTypes = ['number', 'formula', 'lookup'];

export function usableFields(fields, excludeId) {
  return (fields || []).filter(field =>
    field.isActive && formulaInputTypes.includes(field.type) && field.id !== excludeId);
}

/** 只換欄位名稱以外的字元，避免欄位名稱裡的「/」被當成除號。 */
function mapOutsideFields(text, map) {
  let depth = 0;
  let out = '';
  for (const char of String(text || '')) {
    if (char === '[' || char === '{') depth += 1;
    else if ((char === ']' || char === '}') && depth > 0) depth -= 1;
    out += depth === 0 && map[char] ? map[char] : char;
  }
  return out;
}

/** 畫面上的乘除用 × ÷；也接受全形加減。 */
export function toPlainOperators(text) {
  return mapOutsideFields(text, { '×': '*', '÷': '/', '＋': '+', '－': '-', '＊': '*', '／': '/' });
}
export function toPrettyOperators(text) {
  return mapOutsideFields(text, { '*': '×', '/': '÷' });
}

/** [名稱] → {key}。找不到或同名多個時放進 unknown，讓畫面提示。 */
export function toStored(text, fields) {
  const unknown = [];
  const stored = toPlainOperators(text).replace(/\[([^\]]+)\]/g, (whole, label) => {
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
  return toPrettyOperators(expression).replace(/\{([A-Za-z][A-Za-z0-9_]*)\}/g, (_, key) => {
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
  [/IFBLANK needs two parts/i, 'IFBLANK 要寫成 IFBLANK(值, 空白時改用)'],
  [/BLANK takes nothing/i, 'BLANK 要寫成 BLANK()'],
  [/is not supported/i, '只支援 IF、ROUND、IFBLANK、BLANK 四個函式'],
  [/a < b < c/i, '連續比較請改用 IF 分開寫'],
  [/cannot be used in a formula|unknown field/i, '只能用試算表表頭的欄位'],
  [/nested too deeply/i, '公式層數太多'],
  [/unexpected text|must contain numbers/i, '公式有看不懂的文字，請檢查運算符號'],
  [/required/i, '請輸入公式'],
];

export function friendlyFormulaError(message) {
  const found = serverMessages.find(([pattern]) => pattern.test(message || ''));
  return found ? found[1] : '公式無法計算，請檢查寫法';
}

const numberText = value => Number(value).toLocaleString('en-US', { maximumFractionDigits: 6 }).replace(/,/g, '');

/**
 * 試算表的「代入過程」：把 [欄位] 換成這筆的值，例如「2 × 199」。
 * inputs 以 fieldKey 為鍵；空白顯示「空白」。太長（例如巢狀 IF）時回傳空字串，只顯示結果。
 */
export function substituted(text, fields, inputs) {
  const value = String(text || '').trim().replace(/\[([^\]]+)\]/g, (whole, label) => {
    const field = (fields || []).find(item => item.label === label.trim());
    if (!field) return whole;
    const input = inputs?.[field.fieldKey];
    return input == null ? '空白' : numberText(input);
  });
  return value.length > 40 ? '' : value;
}

/** 試算結果的文字。 */
export function sampleResult(sample) {
  if (sample.failure === 'DivideByZero') return { text: '除以零，存不了', bad: true };
  if (sample.failure === 'Overflow') return { text: '數字太大', bad: true };
  if (sample.value == null) return { text: '空白', bad: false };
  return { text: numberText(sample.value), bad: false };
}
