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
