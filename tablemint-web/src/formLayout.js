// 表單設定：欄位順序／寬度、群組（標題到下一個標題之間）、顯示條件與新增時的預設值。
// 條件判斷必須與後端 TableMint.Domain/Tables/FormRules.cs 相同：
// 依順序處理；群組條件不成立整組隱藏；來源被隱藏則依賴它的項目也隱藏；來源已停用或不存在時條件不生效。

export const CONDITION_OPERATORS = [
  { value: 'equals', label: '等於' },
  { value: 'notEquals', label: '不等於' },
  { value: 'filled', label: '有填' },
  { value: 'empty', label: '沒填' },
];
const NEEDS_VALUE = new Set(['equals', 'notEquals']);
const CONDITION_SOURCE_TYPES = new Set(['text', 'number', 'date', 'singleSelect', 'link']);
const DEFAULT_TYPES = new Set(['text', 'number', 'date', 'singleSelect']);

export const needsValue = operator => NEEDS_VALUE.has(operator);
export const canBeConditionSource = field => CONDITION_SOURCE_TYPES.has(field?.type);
export const supportsDefault = field => DEFAULT_TYPES.has(field?.type);

function cleanCondition(condition) {
  if (!condition?.fieldId || !condition.operator) return null;
  return needsValue(condition.operator)
    ? { fieldId: condition.fieldId, operator: condition.operator, value: String(condition.value ?? '') }
    : { fieldId: condition.fieldId, operator: condition.operator };
}

export function layoutItems(table, saved = table.formLayout) {
  const fields = table.fields.filter(f => f.isActive);
  const byId = new Map(fields.map(f => [f.id, f]));
  const seen = new Set();
  const items = [];
  for (const item of saved || []) {
    if (item.fieldId && byId.has(item.fieldId) && !seen.has(item.fieldId)) {
      seen.add(item.fieldId);
      items.push({
        fieldId: item.fieldId, width: item.width === 2 ? 2 : 1, field: byId.get(item.fieldId),
        visibleWhen: cleanCondition(item.visibleWhen),
        defaultValue: item.defaultValue ?? null,
        defaultToday: !!item.defaultToday,
      });
    } else if (!item.fieldId && item.title) {
      items.push({ title: item.title, width: 2, visibleWhen: cleanCondition(item.visibleWhen), collapsed: !!item.collapsed });
    }
  }
  for (const field of fields) {
    if (!seen.has(field.id)) items.push({ fieldId: field.id, width: ['link', 'lookup', 'formula'].includes(field.type) ? 2 : 1, field, visibleWhen: null, defaultValue: null, defaultToday: false });
  }
  return items;
}

/** 只輸出有設定的屬性，舊排版的保存格式不變。 */
export function layoutPayload(items) {
  return items.map(item => {
    const condition = cleanCondition(item.visibleWhen);
    if (!item.fieldId) {
      const heading = { title: (item.title || '').trim(), width: 2 };
      if (condition) heading.visibleWhen = condition;
      if (item.collapsed) heading.collapsed = true;
      return heading;
    }
    const result = { fieldId: item.fieldId, width: item.width };
    if (condition) result.visibleWhen = condition;
    if (item.defaultToday) result.defaultToday = true;
    else if (item.defaultValue !== null && item.defaultValue !== undefined && item.defaultValue !== '') result.defaultValue = item.defaultValue;
    return result;
  });
}

export function moveLayout(items, from, to) {
  const result = [...items];
  if (from < 0 || to < 0 || from >= items.length || to >= items.length) return result;
  const [item] = result.splice(from, 1);
  result.splice(to, 0, item);
  return result;
}

/** 空白回傳 null；字串去頭尾空白，其餘轉成文字。values 可以是表單輸入（字串）或已保存資料。 */
function valueText(value) {
  if (value === null || value === undefined) return null;
  const text = typeof value === 'string' ? value.trim() : String(value);
  return text === '' ? null : text;
}

function sameValue(field, text, expected) {
  if (expected === null || expected === undefined) return false;
  if (field.type === 'number') {
    const left = Number(text);
    const right = Number(String(expected).trim());
    return Number.isFinite(left) && Number.isFinite(right) && left === right;
  }
  return text === String(expected).trim();
}

function holds(condition, active, hidden, values) {
  if (!condition) return true;
  const source = active.get(condition.fieldId);
  if (!source) return true;
  if (hidden.has(source.id)) return false;
  const text = valueText(values[source.fieldKey]);
  switch (condition.operator) {
    case 'filled': return text !== null;
    case 'empty': return text === null;
    case 'equals': return text !== null && sameValue(source, text, condition.value);
    case 'notEquals': return text === null || !sameValue(source, text, condition.value);
    default: return true;
  }
}

/** 依目前輸入算出被條件隱藏的欄位 id。items 為 layoutItems 結果或已保存的排版。 */
export function hiddenFieldIds(table, items, values) {
  const hidden = new Set();
  const active = new Map(table.fields.filter(f => f.isActive).map(f => [f.id, f]));
  let groupVisible = true;
  for (const item of items || []) {
    if (!item.fieldId) {
      groupVisible = holds(item.visibleWhen, active, hidden, values);
      continue;
    }
    if (!active.has(item.fieldId)) continue;
    if (!groupVisible || !holds(item.visibleWhen, active, hidden, values)) hidden.add(item.fieldId);
  }
  return hidden;
}

/** 排版切成群組：第一個標題之前的欄位屬於沒有標題的群組（index -1）。 */
export function groupIndexes(items) {
  let current = -1;
  return items.map((item, index) => {
    if (!item.fieldId) current = index;
    return current;
  });
}

/** 台灣時間的今天（與後端 FormRules.Today 相同）。 */
export function taipeiToday(now = new Date()) {
  return new Date(now.getTime() + 8 * 3600 * 1000).toISOString().slice(0, 10);
}

/** 新增資料時的預設值，回傳 { fieldKey: 表單輸入字串 }；不合法的預設值略過（與後端相同）。 */
export function defaultValues(table, items, today = taipeiToday()) {
  const result = {};
  for (const item of items || []) {
    if (!item.fieldId) continue;
    const field = table.fields.find(f => f.id === item.fieldId && f.isActive);
    if (!field || !supportsDefault(field)) continue;
    if (item.defaultToday) {
      if (field.type === 'date') result[field.fieldKey] = today;
      continue;
    }
    if (item.defaultValue === null || item.defaultValue === undefined || item.defaultValue === '') continue;
    if (defaultProblem(field, item.defaultValue)) continue;
    result[field.fieldKey] = String(item.defaultValue);
  }
  return result;
}

/** 預設值不符合欄位規則時回傳原因（給設計器顯示）。 */
export function defaultProblem(field, value) {
  if (value === null || value === undefined || value === '') return '';
  if (field.type === 'number') {
    if (typeof value !== 'number' || !Number.isFinite(value)) return '必須是數字';
    if (field.numberMode === 'integer' && !Number.isInteger(value)) return '必須是整數';
    if (field.min != null && value < field.min) return `不能小於 ${field.min}`;
    if (field.max != null && value > field.max) return `不能大於 ${field.max}`;
    return '';
  }
  if (typeof value !== 'string' || !value.trim()) return '不能空白';
  if (field.type === 'singleSelect' && !field.options?.some(o => o.value === value && o.isActive)) return '選項已不存在或停用';
  if (field.type === 'date' && !/^\d{4}-\d{2}-\d{2}$/.test(value)) return '日期格式不正確';
  if (field.type === 'text') {
    if (field.minLength != null && value.length < field.minLength) return `至少 ${field.minLength} 個字`;
    if (field.maxLength != null && value.length > field.maxLength) return `最多 ${field.maxLength} 個字`;
    if (field.textFormat === 'email' && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value)) return '不是有效的 Email';
  }
  return '';
}

/** 條件的白話說明，例如「類型 等於 維修」。 */
export function conditionText(table, condition) {
  if (!condition) return '';
  const source = table.fields.find(f => f.id === condition.fieldId);
  if (!source) return '條件欄位已不存在';
  const operator = CONDITION_OPERATORS.find(o => o.value === condition.operator)?.label || condition.operator;
  if (!needsValue(condition.operator)) return `${source.label} ${operator}`;
  const label = source.type === 'singleSelect'
    ? source.options?.find(o => o.value === condition.value)?.label ?? condition.value
    : condition.value;
  return `${source.label} ${operator}「${label}」`;
}

/** 保存前檢查（後端仍會完整驗證）。回傳 [{ index, message }]。 */
export function layoutProblems(table, items) {
  const problems = [];
  const earlier = new Set();
  items.forEach((item, index) => {
    if (!item.fieldId && !(item.title || '').trim()) problems.push({ index, message: '群組名稱不能空白' });
    const condition = item.visibleWhen;
    if (condition) {
      const source = table.fields.find(f => f.id === condition.fieldId && f.isActive);
      if (!condition.fieldId || !source) problems.push({ index, message: '請選擇條件欄位' });
      else if (!earlier.has(source.id)) problems.push({ index, message: `條件欄位「${source.label}」必須排在這個項目前面` });
      else if (needsValue(condition.operator)) {
        const value = String(condition.value ?? '').trim();
        if (!value) problems.push({ index, message: '請填寫條件的值' });
        else if (source.type === 'number' && !Number.isFinite(Number(value))) problems.push({ index, message: '條件的值必須是數字' });
        else if (source.type === 'singleSelect' && !source.options?.some(o => o.value === value)) problems.push({ index, message: '條件的選項已不存在' });
      }
    }
    if (item.fieldId) {
      const reason = item.defaultToday ? '' : defaultProblem(item.field, item.defaultValue);
      if (reason) problems.push({ index, message: `預設值${reason}` });
      earlier.add(item.fieldId);
    }
  });
  return problems;
}
