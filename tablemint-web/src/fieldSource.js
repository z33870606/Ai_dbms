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
    if (!child) return { kind: count ? 'count' : 'sum', child: null, sourceLabel: '', refs: [] };
    const source = child.fields.find(f => f.id === field.rollupSourceFieldId);
    return { kind: count ? 'count' : 'sum', child: { id: child.id, name: child.name }, sourceLabel: count ? '' : plain(source?.label || '已刪除的欄位'), refs: [] };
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
