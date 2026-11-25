export const WORKSPACE_STORAGE_KEY = 'tablemint_workspace_id';

let authClient = null;
let workspaceId = null;

export function useAuthClient(client) { authClient = client; }
export function useWorkspace(id) { workspaceId = id; }

// 後端 Problem Details 的 code 對應成使用者看得懂的訊息；未列出的沿用後端 detail。
const codeMessages = {
  approval_locked: '資料待審或已核准，不能修改或刪除。',
  approval_parent_locked: '上層資料待審或已核准，子表格不能修改、移動或刪除。',
  approval_schema_locked: '工作區有待審或已核准資料，目前不能修改會影響資料的欄位結構。',
  invalid_approval_transition: '狀態已改變，或目前角色不能執行此簽核動作。請重新開啟資料。',
  approval_comment_required: '退回時請填寫意見。',
  record_referenced: '這筆資料被其他表選用中，請先改掉那些選擇。',
  table_referenced: '其他表還在選擇這張表的資料，請先刪掉那些欄位。',
  table_version_conflict: '這張 Table 剛被其他人修改，請重新整理後再試。',
  record_version_conflict: '這筆資料剛被其他人修改，請重新整理後再試。',
  schema_change_would_invalidate_records: '現有資料不符合新的欄位規則，因此沒有套用。',
  last_admin: '工作區至少要保留一位管理員。',
  personal_workspace_owner: '不能把擁有者從個人工作區移除。',
  personal_workspace_delete: '個人工作區不能刪除。',
  workspace_name_mismatch: '名稱不符，沒有刪除。',
  workspace_not_deleted: '要先刪除，才能永久刪除。',
  workspace_not_found: '找不到這個工作區。',
  invitation_not_found: '邀請不存在、已過期或已被使用。',
  admin_required: '只有管理員可以管理成員。',
  record_too_large: '這筆資料太大（上限 256 KB）。',
  field_not_found: '找不到這個欄位，請重新整理後再試。',
  field_order_must_be_complete: '欄位順序必須包含每一個欄位各一次，請重新整理後再試。',
  fields_required: '請至少新增一個欄位。',
  spreadsheet_empty: '這個檔案沒有欄位名稱。第一列請寫上每一欄的名稱。',
  spreadsheet_unreadable: '只能匯入 .xlsx 檔。',
  spreadsheet_too_large: '檔案不能超過 5 MB。',
  spreadsheet_too_wide: '欄位太多，最多 40 欄。',
  spreadsheet_too_tall: '資料太多，最多 2000 列。',
  spreadsheet_file_required: '請選擇一個 .xlsx 檔。',
  import_fields_required: '至少要留下一個欄位。',
  import_link_not_supported: '匯入時不能建立「連結其他資料表」欄位。',
  import_lookup_not_supported: '匯入時不能建立會自動帶入的欄位。',
  lookup_source_in_use: '還有欄位是選了這一格之後才出現的。請改為連那些一起刪。',
  lookup_requires_link: '要先有「連結其他資料表」欄位，才能新增「自動帶入」欄位。',
  invalid_lookup_source: '請指定：選了這張表上的哪一格之後，資料才出現。',
  invalid_lookup_field: '只能帶入文字、數字、日期或單選。',
  lookup_not_writable: '自動帶入的內容不能設成必填，也不能先填一個預設值。',
  formula_readonly: '公式欄位由系統計算，不能直接填寫。',
  formula_divide_by_zero: '公式除以零，沒有寫入。',
  formula_not_writable: '公式欄位不能設成必填，也不能先填一個預設值。',
  invalid_formula: '公式寫法有誤，或用到了不能計算的欄位。',
  formula_overflow: '公式算出的數字太大，沒有寫入。',
  formula_recompute_failed: '新公式套用到既有資料時有一筆算不出來（例如除以零），已全部維持原狀。',
  formula_not_editable: '加總、筆數欄不能改，請刪除後重建。',
  invalid_display_field: '這個欄位不能用來代表一筆資料。',
  too_many_fields: '一次最多新增 50 個欄位。',
  formula_cycle: '公式不能循環引用彼此。',
  invalid_rollup: '加總要指定子表格，以及要相加的數字欄。',
  formula_source_in_use: '還有公式用到這個欄位。請先刪掉那些公式。',
  rollup_source_in_use: '還有子表加總用到這個欄位。請先刪掉那些加總。',
  import_formula_not_supported: '匯入時不能建立公式欄位。',
  demo_already_present: '這個工作區已經有訂單範例。',
  import_options_required: '單選欄位至少要有一個選項。',
  import_row_width: '有一列的內容比欄位多。',
  invalid_preset_label: '常用欄位需要顯示名稱，最多 200 字。',
  invalid_preset_type: '常用欄位不能是「選擇其他表」。',
  preset_not_found: '找不到這個常用欄位。',
  batch_validation_failed: '有資料不符合欄位規則，整批都沒有寫入。',
  batch_version_conflict: '有資料剛被其他人修改，整批都沒有寫入。請重新載入後再試。',
  invalid_batch_size: '一次最多處理 200 列。',
  field_in_use: '其他設定用到這欄，不能改類型。',
  field_conversion_lossy: '有資料轉不過去，請重新檢查後再改。',
  field_type_not_convertible: '只有文字、數字、日期、單選可以互相改類型。',
  field_type_unchanged: '已經是這個類型。',
  too_many_options: '不同的值太多（單選最多 200 個選項）。',
  invalid_decimals: '小數位數要在 0 到 10 之間。',
  decimals_require_formula: '只有計算欄可以設定小數位數。',
  invalid_import_mapping: '欄位對應有誤，請重新選擇。',
  invalid_import_rows: '檔案裡沒有可匯入的資料（最多 2000 列）。',
  export_too_large: '每次匯出合計最多十萬筆。',
  export_selection: '一次最多匯出 20 張資料表。',
  table_too_large: '連到的資料表太大，無法比對名稱。',
};

export class ApiError extends Error {
  constructor(message, status, body) {
    super(message);
    this.status = status;
    this.body = body;
  }
}

export async function api(path, { method = 'GET', body } = {}) {
  return send(path, {
    method,
    headers: body === undefined ? {} : { 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
}

export async function apiUpload(path, file) {
  const body = new FormData();
  body.append('file', file, file.name);
  return send(path, { method: 'POST', body });
}

async function send(path, { method, headers = {}, body }) {
  const request = authClient ? authClient.fetch.bind(authClient) : fetch;
  const requestHeaders = { ...headers };
  if (workspaceId) requestHeaders['X-Workspace-Id'] = workspaceId;
  const response = await request(path, {
    method,
    headers: requestHeaders,
    body,
  });
  if (response.status === 204) return null;
  const payload = await response.json().catch(() => null);
  if (!response.ok) throw new ApiError(errorMessage(response.status, payload), response.status, payload);
  return payload;
}

function errorMessage(status, payload) {
  const fieldErrors = payload?.errors?.map?.(error => error.message).join('、');
  if (payload?.code === 'schema_change_would_invalidate_records') {
    return `${codeMessages[payload.code]}（${payload.affectedRecordCount} 筆）`;
  }
  if (payload?.code === 'record_referenced' && payload.referencingTableName) {
    return referencedMessage(payload);
  }
  if (payload?.code && codeMessages[payload.code]) return codeMessages[payload.code];
  if (status === 403) return '你的帳號沒有執行這項操作的權限';
  return fieldErrors || payload?.detail || `操作失敗（${status}）`;
}

/** 刪除被擋：一句話講是哪張表有幾筆連到它（「查看」按鈕由畫面提供）。 */
export function referencedMessage({ referencingTableName, referencingCount }) {
  const count = Number(referencingCount) > 0 ? `有 ${referencingCount} 筆` : '有資料';
  return `「${referencingTableName}」${count}連到它，無法刪除。`;
}

export function buildQuery(params) {
  const query = new URLSearchParams();
  Object.entries(params).forEach(([key, value]) => {
    if (value !== undefined && value !== null && value !== '') query.set(key, String(value));
  });
  return query.toString();
}

export async function downloadWorkbook(tableIds, name = 'TableMint') {
  const request = authClient ? authClient.fetch.bind(authClient) : fetch;
  const headers = { 'Content-Type': 'application/json' };
  if (workspaceId) headers['X-Workspace-Id'] = workspaceId;
  const response = await request('/api/exports/xlsx', { method: 'POST', headers, body: JSON.stringify({ tableIds }) });
  if (!response.ok) {
    const payload = await response.json().catch(() => null);
    throw new ApiError(errorMessage(response.status, payload), response.status, payload);
  }
  const url = URL.createObjectURL(await response.blob());
  const link = document.createElement('a');
  link.href = url;
  link.download = `${String(name).replace(/[\/:*?"<>|]/g, '_')}.xlsx`;
  link.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
