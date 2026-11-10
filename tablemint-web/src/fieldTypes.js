// 與範本預覽、關聯圖同一套白話名稱，不夾英文型別。
export const fieldTypeNames = {
  text: '文字',
  number: '數字',
  date: '日期',
  singleSelect: '單選',
  link: '連結其他資料表',
  lookup: '自動帶入',
  formula: '計算',
};

/** 欄位清單用的類型名稱：統計其他表的計算欄依設定顯示「加總」或「筆數」。 */
export function fieldTypeLabel(field) {
  if (field.type === 'formula' && field.rollupLinkFieldId) {
    return field.rollupSourceFieldId === field.rollupLinkFieldId ? '筆數' : '加總';
  }
  return fieldTypeNames[field.type] || field.type;
}

/** 建錯可以改的類型（彼此互轉，既有資料由後端逐筆換過去）。 */
export const convertibleTypes = ['text', 'number', 'date', 'singleSelect'];

/** 計算欄設了小數位數就固定顯示那麼多位（2 位：3.1 → 3.10）。 */
export function fixedNumber(field, value) {
  if (value == null || value === '') return '';
  if (field?.type !== 'formula' || field.decimals == null || !Number.isFinite(Number(value))) return String(value);
  return Number(value).toFixed(field.decimals);
}

const usageKinds = { formula: '計算欄', view: '檢視', dashboard: '儀表板', automation: '規則', form: '表單版面' };

/** 改類型被擋時：「計算欄「小計」、檢視「本月」用到這欄」。 */
export function usageText(usages = []) {
  const parts = usages.map(item => item.kind === 'form' ? usageKinds.form : `${usageKinds[item.kind] || ''}「${item.name}」`);
  return `${[...new Set(parts)].join('、')}用到這欄，不能改類型。`;
}

/** 試算結果寫成一句：會轉幾筆、清空幾筆、建立哪些選項。 */
export function conversionSummary(result, type) {
  if (!result) return '';
  const name = fieldTypeNames[type];
  const parts = [];
  if (type === 'singleSelect') parts.push(`會建立 ${result.options.length} 個選項：${result.options.slice(0, 8).join('、')}${result.options.length > 8 ? '…' : ''}`);
  else if (result.total === 0) parts.push(`目前沒有資料，直接改成${name}`);
  else parts.push(`${result.total - result.failed} 筆可轉成${name}`);
  if (result.failed > 0) parts.push(`${result.failed} 筆轉不過去會清空（${result.samples.join('、')}）`);
  if (result.requiredDropped) parts.push('這欄改為選填');
  return parts.join('；');
}
