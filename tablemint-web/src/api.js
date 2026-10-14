export const WORKSPACE_STORAGE_KEY = 'tablemint_workspace_id';

let authClient = null;
let workspaceId = null;

export function useAuthClient(client) { authClient = client; }
export function useWorkspace(id) { workspaceId = id; }

// 後端 Problem Details 的 code 對應成使用者看得懂的訊息；未列出的沿用後端 detail。
const codeMessages = {
  record_referenced: '這筆資料被其他表選用中，請先改掉那些選擇。',
  table_referenced: '其他表還在選擇這張表的資料，請先刪掉那些欄位。',
  table_version_conflict: '這張 Table 剛被其他人修改，請重新整理後再試。',
  record_version_conflict: '這筆資料剛被其他人修改，請重新整理後再試。',
  schema_change_would_invalidate_records: '現有資料不符合新的欄位規則，因此沒有套用。',
  last_admin: '工作區至少要保留一位管理員。',
  personal_workspace_owner: '不能把擁有者從個人工作區移除。',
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
  spreadsheet_too_tall: '資料太多，最多 500 列。',
  spreadsheet_file_required: '請選擇一個 .xlsx 檔。',
  import_fields_required: '至少要留下一個欄位。',
  import_link_not_supported: '匯入時不能建立連結其他 Table (Link)。',
  import_lookup_not_supported: '匯入時不能建立會自動帶入的欄位。',
  lookup_source_in_use: '還有欄位是選了這一格之後才出現的。請改為連那些一起刪。',
  lookup_requires_link: '要先有連結其他 Table (Link)，才能新增自動載入欄位 (Lookup)。',
  invalid_lookup_source: '請指定：選了這張表上的哪一格之後，資料才出現。',
  invalid_lookup_field: '只能帶入文字、數字、日期或單選。',
  lookup_not_writable: '自動帶入的內容不能設成必填，也不能先填一個預設值。',
  demo_already_present: '這個工作區已經有訂單範例。',
  import_options_required: '單選欄位至少要有一個選項。',
  import_row_width: '有一列的內容比欄位多。',
  invalid_preset_label: '常用欄位需要顯示名稱，最多 200 字。',
  invalid_preset_type: '常用欄位不能是「選擇其他表」。',
  preset_not_found: '找不到這個常用欄位。',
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
  if (payload?.code && codeMessages[payload.code]) return codeMessages[payload.code];
  if (status === 403) return '你的帳號沒有執行這項操作的權限';
  return fieldErrors || payload?.detail || `操作失敗（${status}）`;
}

export function buildQuery(params) {
  const query = new URLSearchParams();
  Object.entries(params).forEach(([key, value]) => {
    if (value !== undefined && value !== null && value !== '') query.set(key, String(value));
  });
  return query.toString();
}
