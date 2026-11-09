export function operators(field) {
  const common = ['eq', 'ne', 'empty', 'notEmpty'];
  if (['number', 'formula', 'date'].includes(field?.type)) return [...common, 'gt', 'gte', 'lt', 'lte'];
  if (field?.type === 'text') return [...common, 'contains'];
  return common;
}
export const operatorNames = { eq: '等於', ne: '不等於', empty: '為空', notEmpty: '不為空', gt: '大於', gte: '大於等於', lt: '小於', lte: '小於等於', contains: '包含' };
export function matchesFormat(field, value, formats) {
  if (typeof value !== 'number' || !Number.isFinite(value)) return false;
  return formats.some(f => f.fieldId === field.id && (f.operator === 'lt' ? value < f.threshold : f.operator === 'gt' && value > f.threshold));
}
/**
 * 畫面即時套用用：還沒填好的條件（沒有值、數字不合法、欄位已刪）先略過，不擋其他條件。
 * 已存檢視的欄位順序照 ids；找不到的欄位與排序也略過。
 */
export function readyDefinition(filters, sorts, ids, fields) {
  const byId = id => fields.find(field => field.id === id);
  const ready = (filters || []).flatMap(f => {
    const field = byId(f.fieldId);
    if (!field || !operators(field).includes(f.operator)) return [];
    if (['empty', 'notEmpty'].includes(f.operator)) return [{ fieldId: f.fieldId, operator: f.operator }];
    if (f.value === '' || f.value == null) return [];
    if (['number', 'formula'].includes(field.type)) {
      const value = Number(f.value);
      return Number.isFinite(value) ? [{ fieldId: f.fieldId, operator: f.operator, value }] : [];
    }
    return [{ fieldId: f.fieldId, operator: f.operator, value: f.value }];
  });
  return {
    filters: ready,
    sorts: (sorts || []).filter(s => byId(s.fieldId)).map(s => ({ ...s })),
    visibleFieldIds: (ids || []).filter(id => byId(id)),
  };
}
