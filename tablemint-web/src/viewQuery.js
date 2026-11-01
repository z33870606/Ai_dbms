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
export function queryDefinition(filters, sorts, ids, fields) {
  return {
    filters: filters.map(f => {
      const field = fields.find(x => x.id === f.fieldId);
      if (!field || !operators(field).includes(f.operator)) throw new Error('請選擇有效欄位與比較方式');
      if (['empty', 'notEmpty'].includes(f.operator)) return { fieldId: f.fieldId, operator: f.operator };
      let value = f.value;
      if (['number', 'formula'].includes(field.type)) {
        if (value === '' || value == null || !Number.isFinite(Number(value))) throw new Error('請填入有效數字');
        value = Number(value);
      }
      return { fieldId: f.fieldId, operator: f.operator, value };
    }),
    sorts: sorts.map(s => ({ ...s })), visibleFieldIds: [...ids],
  };
}
