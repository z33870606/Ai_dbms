// 與範本預覽、關聯圖同一套白話名稱，不夾英文型別。
export const fieldTypeNames = {
  text: '文字',
  number: '數字',
  date: '日期',
  singleSelect: '單選',
  link: '連結其他資料表',
  lookup: '自動帶入',
  formula: '公式',
};

/** 欄位清單用的類型名稱：統計明細表的公式欄依設定顯示「加總明細」或「明細筆數」。 */
export function fieldTypeLabel(field) {
  if (field.type === 'formula' && field.rollupLinkFieldId) {
    return field.rollupSourceFieldId === field.rollupLinkFieldId ? '明細筆數' : '加總明細';
  }
  return fieldTypeNames[field.type] || field.type;
}
