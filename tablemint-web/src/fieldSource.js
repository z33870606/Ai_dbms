import { substituted, toDisplay } from './formulaText.js';

// 點到自動計算的格子時，格線上方顯示「這個數字怎麼來的」（像 Excel 點格子看公式）。
// 只做文字描述；數值一律是伺服器存好的結果，前端不重算。

const plain = label => String(label || '').replace(/\s*\([^)]*\)\s*$/, '');

/**
 * 回傳欄位來源描述；一般輸入欄位回傳 null。
 * - formula：{ kind, text: '[報名費] × [報名人數]', refs: 用到的本表欄位 Id }
 * - sum／count：{ kind, child: { id, name }, sourceLabel, refs: [] }
 * - lookup：{ kind, linkLabel, targetLabel, refs: [連結欄 Id] }
 */
export function fieldSource(field, table, tables) {
  if (!field) return null;
  const fields = table?.fields || [];
  if (field.type === 'formula' && field.rollupLinkFieldId) {
    const child = (tables || []).find(item => item.fields?.some(f => f.id === field.rollupLinkFieldId));
    const count = field.rollupSourceFieldId === field.rollupLinkFieldId;
    const kind = count ? 'count' : field.rollup?.function === 'avg' ? 'avg' : 'sum';
    if (!child) return { kind, child: null, sourceLabel: '', refs: [] };
    const source = child.fields.find(f => f.id === field.rollupSourceFieldId);
    const result = { kind, child: { id: child.id, name: child.name }, sourceLabel: count ? '' : plain(source?.label || '已刪除的欄位'), refs: [] };
    if (field.rollup) result.scope = rollupScope(field.rollup, child, tables);
    return result;
  }
  if (field.type === 'formula') {
    const expression = field.expression || '';
    return {
      kind: 'formula',
      text: toDisplay(expression, fields),
      refs: fields.filter(f => f.id !== field.id && expression.includes(`{${f.fieldKey}}`)).map(f => f.id),
    };
  }
  if (field.type === 'lookup') {
    const link = fields.find(f => f.id === field.lookupSourceFieldId);
    const target = (tables || []).find(item => item.id === link?.linkedTableId)?.fields?.find(f => f.id === field.lookupTargetFieldId);
    return { kind: 'lookup', linkLabel: link?.label || '已刪除的欄位', targetLabel: plain(target?.label || field.label), targetMissing: !target, refs: link ? [link.id] : [] };
  }
  return null;
}

const opWords = { eq: '＝', ne: '≠', gt: '＞', gte: '≥', lt: '＜', lte: '≤' };

/**
 * 統計明細表的條件與期間寫成一句話，例如「出貨狀態＝已出貨、出貨日期在近 90 天內」。
 * 條件欄是帶入欄時，單選值用帶入來源欄位的選項名稱。
 */
export function rollupScope(rollup, child, tables) {
  const fields = child?.fields || [];
  const target = field => {
    if (field?.type !== 'lookup') return field;
    const link = fields.find(f => f.id === field.lookupSourceFieldId);
    return (tables || []).find(t => t.id === link?.linkedTableId)?.fields?.find(f => f.id === field.lookupTargetFieldId) || field;
  };
  const parts = (rollup?.filters || []).map(filter => {
    const field = fields.find(f => f.id === filter.fieldId);
    const label = plain(field?.label || '已刪除的欄位');
    if (filter.operator === 'empty') return `${label}空白`;
    if (filter.operator === 'notEmpty') return `${label}有填`;
    const shown = target(field);
    let value = filter.value;
    if (value === 'today') value = '今天';
    else if (shown?.type === 'singleSelect') value = shown.options?.find(o => o.value === value)?.label ?? value;
    if (filter.operator === 'contains') return `${label}包含「${value}」`;
    return `${label}${opWords[filter.operator] || filter.operator}${value}`;
  });
  if (rollup?.periodDays) {
    const period = fields.find(f => f.id === rollup.periodFieldId);
    parts.push(`${plain(period?.label || '已刪除的欄位')}在近 ${rollup.periodDays} 天內`);
  }
  return parts.join('、');
}

/**
 * 明細表單裡計算欄下方的一行說明：算式與這一筆的代入過程，或統計的對象與條件。
 * inputs 以 fieldKey 為鍵（含帶入欄）；回傳 { text, steps }，一般欄位與帶入欄回傳 null。
 */
export function explainField(field, table, tables, inputs) {
  const source = fieldSource(field, table, tables);
  if (!source || source.kind === 'lookup') return null;
  if (source.kind === 'formula') {
    const value = inputs?.[field.fieldKey];
    const result = value == null || value === '' ? '空白' : numberText(value);
    const steps = substituted(source.text, table?.fields || [], inputs);
    return { text: source.text, steps: steps && steps !== result ? `${steps} = ${result}` : '' };
  }
  if (!source.child) return { text: '統計的資料表已不存在', steps: '' };
  const what = source.kind === 'count' ? `${source.child.name}的筆數`
    : `${source.child.name}的${source.sourceLabel}${source.kind === 'avg' ? '平均' : '合計'}`;
  return { text: source.scope ? `${what}，只算${source.scope}` : what, steps: '' };
}

const numberText = value => Number(value).toLocaleString('en-US', { maximumFractionDigits: 6 }).replace(/,/g, '');

/** 這一筆的代入過程，例如「200 × 3 = 600」；不是算式或太長時只回傳結果。 */
export function sourceSteps(source, field, table, record) {
  if (!record) return '';
  const value = record.data?.[field.fieldKey];
  const result = value == null || value === '' ? '空白' : numberText(value);
  if (source?.kind !== 'formula') return result;
  const steps = substituted(source.text, table?.fields || [], { ...(record.data || {}), ...(record.lookups || {}) });
  return steps && steps !== result ? `${steps} = ${result}` : result;
}

/** 底部合計的說明：「全部 4 筆」或「符合條件的 4 筆」。 */
export function totalScope(count, filtered) {
  return `${filtered ? '符合條件的' : '全部'} ${count} 筆`;
}
