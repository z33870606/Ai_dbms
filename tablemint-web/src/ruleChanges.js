import { formatValue } from './flowDiagram.js';

// 儲存後，找出不是照使用者輸入存下的一般欄位（就是規則填的或改的），讓提示先講結果：「規則填入：負責技師＝王師傅」。
// sent：這次送出的欄位；before：儲存前的資料（新增時為空）；saved：伺服器回傳的資料。
export function ruleFilledChanges(fields, sent, before, saved) {
  const changes = [];
  for (const field of fields || []) {
    if (!field.isActive || ['formula', 'lookup'].includes(field.type)) continue;
    const key = field.fieldKey;
    // 使用者這次填的欄位：值被改掉才算規則改的；沒填的欄位：跟存檔前不同就是規則填的。
    const typed = Object.prototype.hasOwnProperty.call(sent || {}, key);
    const old = typed ? sent[key] ?? null : before?.[key] ?? null, now = saved?.[key] ?? null;
    if (JSON.stringify(old) === JSON.stringify(now)) continue;
    changes.push({ field, value: now });
  }
  return changes;
}

export function ruleFilledText(changes) {
  if (!changes.length) return '';
  const parts = changes.map(({ field, value }) => value === null ? `清空「${field.label}」`
    : field.type === 'link' ? `「${field.label}」` : `${field.label}＝${formatValue(field, value)}`);
  return `規則填入：${parts.join('、')}`;
}
