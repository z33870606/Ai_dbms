// 欄位設定「規則」：表單草稿 ↔ PATCH 欄位的內容。限制一律整組送（replaceLimits），空白＝不限。

const num = value => value === '' || value == null ? null : Number(value);

export function rulesDraft(field) {
  return {
    required: !!field.required,
    minLength: field.minLength ?? '',
    maxLength: field.maxLength ?? '',
    format: field.textFormat || 'plain',
    min: field.min ?? '',
    max: field.max ?? '',
    options: (field.options || []).map(option => ({ ...option })),
  };
}

/** 新選項的值：英數名稱或 option_N，不和既有的重複（值建立後不變，畫面顯示名稱）。 */
export function newOptionValue(label, options) {
  const base = String(label).toLowerCase().trim().replace(/\s+/g, '_').replace(/[^a-z0-9_]/g, '') || 'option';
  const taken = new Set(options.map(option => option.value));
  if (base !== 'option' && !taken.has(base)) return base;
  for (let index = options.length + 1; ; index++) if (!taken.has(`option_${index}`)) return `option_${index}`;
}

/** 檢查草稿；回傳第一個問題（中文），沒有問題回空字串。 */
export function rulesProblem(field, draft) {
  const minLength = num(draft.minLength), maxLength = num(draft.maxLength), min = num(draft.min), max = num(draft.max);
  if (field.type === 'text') {
    if ([minLength, maxLength].some(value => value != null && (!Number.isInteger(value) || value < 0))) return '字數要是 0 以上的整數';
    if (minLength != null && maxLength != null && minLength > maxLength) return '最少字數不能大於最多字數';
  }
  if (field.type === 'number') {
    if ([min, max].some(value => value != null && !Number.isFinite(value))) return '上下限要是數字';
    if (min != null && max != null && min > max) return '下限不能大於上限';
  }
  if (field.type === 'singleSelect') {
    const labels = draft.options.map(option => option.label.trim());
    if (labels.some(label => !label)) return '選項名稱不能空白';
    if (new Set(labels).size !== labels.length) return '選項名稱重複';
    if (!draft.options.some(option => option.isActive)) return '至少要留一個可選的選項';
  }
  return '';
}

export function rulesPayload(field, draft) {
  const payload = { required: draft.required };
  if (field.type === 'text') Object.assign(payload, { minLength: num(draft.minLength), maxLength: num(draft.maxLength), format: draft.format, replaceLimits: true });
  if (field.type === 'number') Object.assign(payload, { min: num(draft.min), max: num(draft.max), replaceLimits: true });
  if (field.type === 'singleSelect') payload.options = draft.options.map(option => ({ value: option.value, label: option.label.trim(), isActive: option.isActive }));
  return payload;
}
