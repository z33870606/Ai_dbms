// 第 8 階段：修改紀錄與回收區的顯示規則（純邏輯，方便測試）。

export const sourceNames = {
  manual: '手動修改',
  batch: '批次貼上',
  import: '匯入',
  template: '套用範本',
  automation: '自動化規則',
  formula: '自動重算',
  schema: '欄位設定變更',
  restore: '從回收區還原',
  inbox: '收件匣',
};

/** 修改紀錄的出處連結：收件匣的訊息（inbox:{Id}）→ 收件匣裡那一則。 */
export function sourceLink(entry) {
  const ref = entry?.sourceRef || '';
  return ref.startsWith('inbox:') ? { href: `#inbox-${ref.slice(6)}`, label: '看原始訊息' } : null;
}

// 系統自動產生的修改（公式重算、欄位設定變更）預設收起，只突顯人做的修改。
export const SYSTEM_SOURCES = ['formula', 'schema'];
export function isSystemEntry(item) {
  return item.type === 'change' && item.entry.kind === 'updated' && SYSTEM_SOURCES.includes(item.entry.source);
}

export const kindNames = { created: '新增', updated: '修改', deleted: '刪除', restored: '還原' };

export const approvalNames = { pending: '送審', approved: '核准', rejected: '退回' };

/** 操作者顯示：有名稱用名稱，否則用帳號代碼；本機免登入時沒有操作者。 */
export function actorName(entry) {
  return entry.actorName || entry.actorId || '本機使用者';
}

/** 簽核事件的操作者；本機免登入時後端記為 local-demo-admin，與資料修改一致顯示為本機使用者。 */
export function approvalActor(event) {
  return !event.actor || event.actor === 'local-demo-admin' ? '本機使用者' : event.actor;
}

/** 連到的資料查不到時的顯示：通常是已移到回收區。 */
export function missingLinkLabel(id) {
  return `（已刪除的資料 #${String(id).slice(0, 8)}）`;
}

/** 單一值轉成白話文字。連結值用 labels（`${fieldKey}:${id}`）查名稱，查不到顯示 Id 前 8 碼。 */
export function formatValue(field, value, labels = {}) {
  if (value === null || value === undefined || value === '') return '（空白）';
  if (field?.type === 'singleSelect') return field.options?.find(option => option.value === value)?.label ?? String(value);
  if (field?.type === 'link') return labels[`${field.fieldKey}:${value}`] || `#${String(value).slice(0, 8)}`;
  if (typeof value === 'object') return JSON.stringify(value);
  return String(value);
}

/** 一筆紀錄的逐欄變動，依目前欄位順序排列；已刪除的欄位排最後並標示。 */
export function describeChanges(entry, table, labels = {}) {
  const fields = table?.fields || [];
  const order = new Map(fields.map((field, index) => [field.fieldKey, index]));
  return [...(entry.changes || [])]
    .sort((a, b) => (order.get(a.field) ?? 1e6) - (order.get(b.field) ?? 1e6))
    .map(change => {
      const field = fields.find(item => item.fieldKey === change.field);
      return {
        field: change.field,
        label: field ? field.label : '（已刪除的欄位）',
        computed: field?.type === 'formula',
        before: formatValue(field, change.before, labels),
        after: formatValue(field, change.after, labels),
        added: change.before == null,
      };
    });
}

/** 資料修改與簽核事件合併成一條時間線，新到舊。簽核事件來自資料本身的簽核歷史。 */
export function timeline(changes = [], approvalHistory = []) {
  const data = changes.map(entry => ({ type: 'change', at: entry.at, entry }));
  const approvals = approvalHistory
    .filter(event => approvalNames[event.state])
    .map(event => ({ type: 'approval', at: event.at, entry: event }));
  return [...data, ...approvals].sort((a, b) => new Date(b.at) - new Date(a.at));
}

/** 需要查名稱的連結值：{ field, ids }，每個連結欄最多 100 個。 */
export function linkIds(table, items) {
  const result = [];
  for (const field of (table?.fields || []).filter(item => item.type === 'link' && item.linkedTableId)) {
    const ids = new Set();
    for (const item of items) {
      for (const value of item.values(field.fieldKey)) if (typeof value === 'string' && value) ids.add(value);
    }
    if (ids.size) result.push({ field, ids: [...ids].slice(0, 100) });
  }
  return result;
}

/** 還原失敗轉成白話原因與下一步。errors 為 422 的欄位錯誤。 */
export function restoreFailure(caught, table, tableName = () => '') {
  const code = caught?.body?.code;
  if (caught?.status === 403) return '你的帳號沒有還原資料的權限。';
  if (code === 'record_not_deleted') return '這筆已經被還原了。';
  if (code === 'record_version_conflict') return '資料剛有變動，請再試一次。';
  if (code === 'record_not_found') return '找不到這筆資料。';
  if (code === 'approval_parent_locked') return '上層資料送審或已核准中，暫時無法還原。';
  if (code === 'approval_link_depth') return '連結層數太多，無法確認簽核鎖定，請聯絡管理者。';
  const errors = caught?.body?.errors;
  if (caught?.status === 422 && Array.isArray(errors) && errors.length) {
    const reasons = errors.map(error => {
      const field = table?.fields?.find(item => item.fieldKey === error.fieldKey);
      const label = field?.label || error.label || '欄位';
      if (error.code === 'link_target_not_found') {
        return `連到的「${label}」已刪除，請先到「${tableName(field?.linkedTableId) || '連到的資料表'}」回收區還原`;
      }
      if (error.code === 'required') return `「${label}」現在是必填，這筆沒有填`;
      if (error.code === 'invalid_option' || error.code === 'inactive_option') return `「${label}」的選項已停用`;
      return `「${label}」：${error.message}`;
    });
    return `無法還原：${[...new Set(reasons)].join('；')}`;
  }
  return caught?.message || '還原失敗';
}
