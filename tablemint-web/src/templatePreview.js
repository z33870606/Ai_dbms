// 範本預覽的白話描述。後端回傳欄位類型與細節（名稱已含衝突編號），這裡只負責排成一句話。
const plain = { text: '文字', number: '數字', date: '日期' };

export function describeField(field) {
  const { kind, detail } = field;
  if (plain[kind]) return plain[kind];
  if (kind === 'select') return detail ? `單選：${detail}` : '單選';
  if (kind === 'link') return `連結 → ${detail}`;
  if (kind === 'lookup') return `自動帶入 ${detail}`;
  if (kind === 'formula') return `計算：${detail}`;
  if (kind === 'sum') return `加總 ${detail}`;
  if (kind === 'avg') return `平均 ${detail}`;
  if (kind === 'count') return `計數 ${detail} 筆數`;
  return kind;
}

// 卡片上的一行摘要，例如「4 張表 · 3 個連結 · 1 個預設檢視」。
export function templateSummary(template) {
  const parts = [`${template.tables.length} 張表`, `${template.relations.length} 個連結`];
  if (template.views.length) parts.push(`${template.views.length} 個預設檢視`);
  if (template.pages?.length) parts.push(`${template.pages.length} 個頁面`);
  return parts.join(' · ');
}

export function sampleCount(template) {
  return template.tables.reduce((sum, table) => sum + table.sampleRows, 0);
}
