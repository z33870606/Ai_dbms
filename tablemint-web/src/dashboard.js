// 頁面（原儀表板）的純邏輯：區塊預設值、送出前檢查、顯示格式與長條圖資料。
// 數字一律來自後端 /api/dashboards/{id}/data，清單來自 /api/dashboards/{id}/widgets/{widgetId}/records。
import { operators } from './viewQuery.js';
import { fixedNumber } from './fieldTypes.js';
import { createPayload } from './flowDiagram.js';

export const MAX_WIDGETS = 24;
export const metricNames = { count: '筆數', sum: '合計', avg: '平均' };
export const sizeNames = { quarter: '四分之一', small: '三分之一', medium: '一半', wide: '三分之二', large: '整列' };
export const nextSize = { quarter: 'small', small: 'medium', medium: 'wide', wide: 'large', large: 'quarter' };
export const typeNames = { kpi: '數字卡', bar: '長條圖', list: '清單', detail: '明細' };
export const chartTypes = ['kpi', 'bar'];
/** 日期篩選值「今天」：存成 today，後端每次查詢時換成台灣時間的今天。 */
export const TODAY = 'today';
/** 日期篩選值「本月 1 日」：存成 monthStart，後端每次查詢時換成台灣時間本月 1 日。 */
export const MONTH_START = 'monthStart';
export const MAX_UNIT = 20;
export const LIST_PAGE_SIZE = 20;
export const MAX_LIST_COLUMNS = 8;
const numericTypes = ['number', 'formula'];
const groupTypes = ['text', 'singleSelect', 'link', 'date'];

export const valueFields = table => (table?.fields || []).filter(f => f.isActive && numericTypes.includes(f.type));
export const groupFields = table => (table?.fields || []).filter(f => f.isActive && groupTypes.includes(f.type));
export const filterFields = table => (table?.fields || []).filter(f => f.isActive && f.type !== 'lookup');

export function newId() {
  return globalThis.crypto?.randomUUID?.() ?? 'xxxxxxxx-xxxx-4xxx-8xxx-xxxxxxxxxxxx'.replace(/x/g, () => Math.floor(Math.random() * 16).toString(16));
}

/** 清單沒選欄位時顯示前幾個啟用欄位（含帶入與計算）。 */
export function listColumns(widget, table) {
  const active = (table?.fields || []).filter(f => f.isActive);
  const chosen = (widget?.visibleFieldIds || []).map(id => active.find(f => f.id === id)).filter(Boolean);
  return chosen.length ? chosen : active.slice(0, 6);
}

// ---- 連結帶來的欄位：清單直接顯示連結對方表的欄位（例如「商品 › 現有庫存」），不必先在資料表加帶入欄 ----
export const MAX_LINKED_COLUMNS = 8;
/** 可以從連結對方表帶來顯示的欄位類型（與後端相同；帶入欄是讀取時才算的，不再往下串）。 */
export const linkedFieldTypes = ['text', 'number', 'date', 'singleSelect', 'formula'];
const tableById = (tables, id) => (tables || []).find(t => t.id === id) || null;

/** 這張表每個連結欄可以帶來的欄位：[{ link, target, fields }]，對方表讀不到的略過。 */
export function linkedChoices(table, tables) {
  return (table?.fields || []).filter(f => f.isActive && f.type === 'link' && f.linkedTableId).map(link => {
    const target = tableById(tables, link.linkedTableId);
    return { link, target, fields: (target?.fields || []).filter(f => f.isActive && linkedFieldTypes.includes(f.type)) };
  }).filter(choice => choice.target && choice.fields.length);
}

/** 區塊設定的連結帶來欄位，轉成可顯示的定義；連結欄或對方欄位已刪除的略過。 */
export function linkedColumnDefs(widget, table, tables) {
  return (widget?.linkedColumns || []).map(column => {
    const link = (table?.fields || []).find(f => f.id === column.linkFieldId && f.isActive && f.type === 'link');
    const target = tableById(tables, link?.linkedTableId);
    const field = (target?.fields || []).find(f => f.id === column.fieldId && f.isActive && linkedFieldTypes.includes(f.type));
    return link && field ? { key: `${link.id}/${field.id}`, link, field, targetTableId: target.id, label: `${link.label} › ${field.label}` } : null;
  }).filter(Boolean);
}

/** 清單的欄位順序：連結帶來的欄位緊接在它的連結欄後面；連結欄沒顯示時放最後。 */
export function listEntries(widget, table, tables) {
  const fields = listColumns(widget, table);
  const linked = linkedColumnDefs(widget, table, tables);
  const entries = [];
  for (const field of fields) {
    entries.push({ key: field.id, field });
    for (const def of linked.filter(d => d.link.id === field.id)) entries.push({ key: def.key, field: def.field, linked: def });
  }
  for (const def of linked.filter(d => !fields.some(f => f.id === d.link.id))) entries.push({ key: def.key, field: def.field, linked: def });
  return entries;
}

/** 連結帶來的值寫成文字：單選顯示選項名稱，計算欄照小數位數。 */
export function linkedText(field, value) {
  if (value == null || value === '') return '';
  if (field.type === 'singleSelect') return field.options?.find(o => o.value === value)?.label ?? String(value);
  return fixedNumber(field, value);
}

/** 明細可以跟著的：選的那筆（同一張表），或選的那筆連到的資料（對方清單那張表的連結欄）。 */
export const detailLinks = followedTable => (followedTable?.fields || []).filter(f => f.isActive && f.type === 'link' && f.linkedTableId);

/** 這個清單要跟著的另一個清單：可選的連結欄（本表指向對方表）。 */
export const followLinks = (table, targetTableId) =>
  (table?.fields || []).filter(f => f.isActive && f.type === 'link' && f.linkedTableId === targetTableId);

export function newWidget(type, table) {
  return {
    id: newId(), type, title: '', tableId: table?.id || '', filters: [], metric: 'count', valueFieldId: null,
    groupFieldId: type === 'bar' ? (groupFields(table).find(f => f.type === 'singleSelect') || groupFields(table)[0])?.id || null : null,
    size: type === 'kpi' ? 'small' : type === 'bar' ? 'medium' : 'medium',
    sorts: [], visibleFieldIds: ['list', 'detail'].includes(type) ? listColumns(null, table).map(f => f.id) : [],
    followWidgetId: null, followFieldId: null, alert: false, linkedColumns: [],
    // 新的明細預設是唯讀摘要（只顯示選定欄位，要改再點「修改」）。
    detailMode: type === 'detail' ? 'summary' : null, labels: [], highlights: [], actions: [], source: null,
  };
}

// ---- 欄名、標色、按鈕（使用端只放工作需要的東西）----
export const MAX_HIGHLIGHTS = 5;
export const MAX_ACTIONS = 3;
export const MAX_LABEL = 40;
export const MAX_ACTION_LABEL = 20;
const numericColumnTypes = ['number', 'formula'];

/** 區塊上一欄的 Key（同後端）：本表欄位是欄位 Id，連結帶來的欄位是「連結欄 Id/對方欄位 Id」。 */
export const columnKey = entry => entry.linked ? entry.linked.key : entry.field.id;
/** 欄的預設名稱：本表欄位名稱，連結帶來的寫「商品 › 現有庫存」。 */
export const defaultColumnLabel = entry => entry.linked ? entry.linked.label : entry.field.label;
/** 欄名：有改短就用改的，否則用預設名稱。 */
export function columnLabel(widget, entry) {
  const key = columnKey(entry);
  return (widget?.labels || []).find(label => label.key === key)?.label || defaultColumnLabel(entry);
}
/** 可以拿來標色的欄（數字或計算欄）。 */
export const numericEntries = entries => entries.filter(entry => numericColumnTypes.includes(entry.field.type));

// 標紅由後端計算（ListHighlighting，對符合條件的全部資料），前端只依回傳的結果上色。

/** 標色規則寫成一句，例如「數量 大於 庫存」。 */
export function highlightText(rule, entries, widget) {
  const name = key => { const entry = entries.find(e => columnKey(e) === key); return entry ? columnLabel(widget, entry) : '已刪除的欄'; };
  return `${name(rule.key)} ${rule.operator === 'gt' ? '大於' : '小於'} ${rule.compareKey ? name(rule.compareKey) : rule.threshold}`;
}

// 使用者沒有自己取標題時，依設定產生短標題，例如「維修工單筆數」「各負責技師的維修費用加總」。
// 卡片副標已寫出資料表名稱，這裡不再重複；欄位名稱尾端的單位括號（如「(NT$)」）省略。
const bareLabel = label => String(label || '').replace(/\s*[（(][^（）()]*[)）]\s*$/, '') || String(label || '');
export function suggestTitle(widget, table) {
  if (!table) return '';
  if (widget.type === 'list') return table.name.slice(0, 100);
  if (widget.type === 'detail') return `${table.name}明細`.slice(0, 100);
  const field = id => table.fields.find(f => f.id === id);
  const metric = widget.metric === 'count'
    ? `${table.name}筆數`
    : `${bareLabel(field(widget.valueFieldId)?.label) || '數值'}${metricNames[widget.metric]}`;
  const group = widget.type === 'bar' && field(widget.groupFieldId) ? `各${bareLabel(field(widget.groupFieldId).label)}的` : '';
  return `${group}${metric}`.slice(0, 100);
}

// 編輯中的元件轉成 API 格式；有問題時丟出可直接顯示的中文訊息。後端仍會再完整驗證一次。
/** 收件匣來源的數字卡沒有資料表；後端的 TableId 是 Guid，送空的 Guid。 */
export const EMPTY_ID = '00000000-0000-0000-0000-000000000000';
export const INBOX_SOURCE = 'inbox';
// 只算或只列某個簽核狀態（例如「待我核准」＝待審）；這張表要開啟簽核才有意義，沒選＝不限。
export const approvalStateNames = { pending: '待審', approved: '已核准', rejected: '已退回', draft: '還沒送審' };
const approvalPayload = (widget, table) => table?.approvalEnabled && approvalStateNames[widget.approvalStates?.[0]] ? [widget.approvalStates[0]] : null;

export function widgetPayload(widget, table, tables = []) {
  if (widget.type === 'kpi' && widget.source === INBOX_SOURCE) {
    const title = (widget.title || '').trim() || '收件匣待確認';
    if (title.length > 100) throw new Error('標題最多 100 字');
    return { id: widget.id, type: 'kpi', source: INBOX_SOURCE, title, tableId: EMPTY_ID, filters: [], metric: 'count', valueFieldId: null, groupFieldId: null,
      size: widget.size, alert: widget.alert ? true : null, unit: unitPayload(widget.unit) };
  }
  if (!table) throw new Error('請選擇資料表');
  const title = (widget.title || '').trim() || suggestTitle(widget, table);
  if (title.length > 100) throw new Error('標題最多 100 字');
  const fields = filterFields(table);
  const filters = (widget.filters || []).map(f => {
    const field = fields.find(x => x.id === f.fieldId);
    if (!field || !operators(field).includes(f.operator)) throw new Error('篩選條件的欄位已不存在，請重新選擇');
    if (['empty', 'notEmpty'].includes(f.operator)) return { fieldId: f.fieldId, operator: f.operator };
    if (numericTypes.includes(field.type)) {
      if (f.value === '' || f.value == null || !Number.isFinite(Number(f.value))) throw new Error(`「${field.label}」的篩選值請填數字`);
      return { fieldId: f.fieldId, operator: f.operator, value: Number(f.value) };
    }
    if (f.value == null || f.value === '') throw new Error(`「${field.label}」的篩選值不能空白`);
    return { fieldId: f.fieldId, operator: f.operator, value: String(f.value) };
  });
  if (filters.length > 20) throw new Error('篩選條件最多 20 項');
  const follow = { followWidgetId: widget.followWidgetId || null, followFieldId: null };
  const active = (table.fields || []).filter(f => f.isActive);
  if (widget.type === 'detail') {
    if (!follow.followWidgetId) throw new Error('明細要跟著一個清單');
    // 跟著選的那筆連到的資料（例如品項的商品）：連結欄在對方清單那張表上，由後端再驗證指向這張表。
    follow.followFieldId = widget.followFieldId || null;
    const summary = widget.detailMode === 'summary';
    const visibleFieldIds = summary ? (widget.visibleFieldIds || []).filter(id => active.some(f => f.id === id)) : null;
    if (summary && !visibleFieldIds.length) throw new Error('唯讀摘要至少顯示一個欄位');
    const entries = summary ? visibleFieldIds.map(id => ({ key: id, field: active.find(f => f.id === id) })) : [];
    return { id: widget.id, type: 'detail', title, tableId: table.id, filters: [], metric: 'count', valueFieldId: null, groupFieldId: null, size: widget.size, sorts: null,
      visibleFieldIds, ...follow, detailMode: summary ? 'summary' : 'form',
      labels: summary ? labelsPayload(widget.labels, entries) : null, actions: summary ? actionsPayload(widget.actions, table) : null };
  }
  if (widget.type === 'list') {
    if (follow.followWidgetId) {
      if (!followLinks(table, widget.followTableId).some(f => f.id === widget.followFieldId)) throw new Error('請選擇用哪個連結欄跟著');
      follow.followFieldId = widget.followFieldId;
    }
    const sorts = (widget.sorts || []).filter(s => fields.some(f => f.id === s.fieldId)).map(s => ({ fieldId: s.fieldId, direction: s.direction === 'desc' ? 'desc' : 'asc' }));
    if (new Set(sorts.map(s => s.fieldId)).size !== sorts.length) throw new Error('同一欄只能排序一次');
    const visibleFieldIds = (widget.visibleFieldIds || []).filter(id => active.some(f => f.id === id));
    if (!visibleFieldIds.length) throw new Error('清單至少顯示一個欄位');
    const linkedColumns = (widget.linkedColumns || []).map(c => ({ linkFieldId: c.linkFieldId, fieldId: c.fieldId }));
    if (linkedColumns.length > MAX_LINKED_COLUMNS) throw new Error(`連結帶來的欄位最多 ${MAX_LINKED_COLUMNS} 個`);
    const entries = listEntries({ ...widget, visibleFieldIds, linkedColumns }, table, tables);
    return { id: widget.id, type: 'list', title, tableId: table.id, filters, metric: 'count', valueFieldId: null, groupFieldId: null, size: widget.size, sorts, visibleFieldIds, ...follow,
      linkedColumns: linkedColumns.length ? linkedColumns : null,
      labels: labelsPayload(widget.labels, entries), highlights: highlightsPayload(widget.highlights, entries), actions: actionsPayload(widget.actions, table),
      newestFirst: widget.newestFirst ? true : null, emptyText: String(widget.emptyText || '').trim().slice(0, MAX_LABEL) || null,
      rowLimit: Number(widget.rowLimit) >= 1 && Number(widget.rowLimit) <= 20 ? Math.round(Number(widget.rowLimit)) : null,
      approvalStates: approvalPayload(widget, table) };
  }
  let valueFieldId = null, groupFieldId = null;
  if (widget.metric !== 'count') {
    if (!valueFields(table).some(f => f.id === widget.valueFieldId)) throw new Error('加總或平均請選擇數字欄位');
    valueFieldId = widget.valueFieldId;
  }
  if (widget.type === 'bar') {
    if (!groupFields(table).some(f => f.id === widget.groupFieldId)) throw new Error('長條圖請選擇分組欄位');
    groupFieldId = widget.groupFieldId;
  }
  // 長條圖依日期分組時可以依月份（趨勢）。
  const groupBy = widget.type === 'bar' && widget.groupBy === 'month' && groupFields(table).find(f => f.id === groupFieldId)?.type === 'date' ? 'month' : null;
  return { id: widget.id, type: widget.type, title, tableId: table.id, filters, metric: widget.metric, valueFieldId, groupFieldId, size: widget.size,
    alert: widget.type === 'kpi' && widget.alert ? true : null, unit: widget.type === 'kpi' ? unitPayload(widget.unit) : null, groupBy,
    approvalStates: approvalPayload(widget, table) };
}
function unitPayload(unit) {
  const text = String(unit || '').trim();
  if (text.length > MAX_UNIT) throw new Error(`單位最多 ${MAX_UNIT} 字`);
  return text || null;
}

// 欄名：只留還在區塊上的欄，空白＝用原名。
function labelsPayload(labels, entries) {
  const keys = new Set(entries.map(columnKey));
  const kept = (labels || []).map(l => ({ key: l.key, label: String(l.label || '').trim() })).filter(l => l.label && keys.has(l.key));
  if (kept.some(l => l.label.length > MAX_LABEL)) throw new Error(`欄名最多 ${MAX_LABEL} 字`);
  return kept.length ? kept : null;
}
// 標色：比較的欄要在區塊上而且是數字；和數字比時要填數字。
function highlightsPayload(highlights, entries) {
  const numeric = new Set(numericEntries(entries).map(columnKey));
  const dates = new Set(entries.filter(entry => entry.field.type === 'date').map(columnKey));
  const rules = (highlights || []).filter(r => r.key);
  if (rules.length > MAX_HIGHLIGHTS) throw new Error(`標色最多 ${MAX_HIGHLIGHTS} 條`);
  const kept = rules.map(rule => {
    // 日期欄和今天比（例如出貨日期早於今天＝延遲）。
    if (dates.has(rule.key)) return { key: rule.key, operator: rule.operator === 'gt' ? 'gt' : 'lt', threshold: null, compareKey: null, today: true };
    if (!numeric.has(rule.key)) throw new Error('標色要選數字欄');
    const operator = rule.operator === 'lt' ? 'lt' : 'gt';
    if (rule.compareKey) {
      if (!numeric.has(rule.compareKey) || rule.compareKey === rule.key) throw new Error('標色要和另一個數字欄比');
      return { key: rule.key, operator, threshold: null, compareKey: rule.compareKey };
    }
    if (rule.threshold === '' || rule.threshold == null || !Number.isFinite(Number(rule.threshold))) throw new Error('標色的比較值請填數字');
    return { key: rule.key, operator, threshold: Number(rule.threshold), compareKey: null };
  });
  return kept.length ? kept : null;
}
/** 按鈕可以改的欄：這張表啟用中的單選欄。 */
export const actionFields = table => (table?.fields || []).filter(f => f.isActive && f.type === 'singleSelect');
function actionsPayload(actions, table) {
  const list = actions || [];
  if (list.length > MAX_ACTIONS) throw new Error(`按鈕最多 ${MAX_ACTIONS} 個`);
  const kept = list.map(action => {
    const label = String(action.label || '').trim();
    if (!label || label.length > MAX_ACTION_LABEL) throw new Error(`按鈕文字要 1 到 ${MAX_ACTION_LABEL} 字`);
    // 新增一筆〔另一張表〕並帶入欄位：對應同規則的跨表新增，後端再檢查型別相容。
    if (action.kind === 'create') {
      const create = action.create || {};
      if (!create.tableId) throw new Error(`「${label}」請選要新增到哪張表`);
      if (!create.values?.length) throw new Error(`「${label}」請至少帶入一個欄位`);
      if (create.values.length > 20) throw new Error(`「${label}」最多帶入 20 個欄位`);
      if (create.values.some(m => !m.fieldId)) throw new Error(`「${label}」請選每一列要帶入的欄位`);
      if (new Set(create.values.map(m => m.fieldId)).size !== create.values.length) throw new Error(`「${label}」同一個欄位只能帶入一次`);
      if (create.values.some(m => m.source === 'field' && !m.sourceFieldId)) throw new Error(`「${label}」請選從這筆的哪個欄位帶入`);
      return { id: action.id || newId(), label, kind: 'create', fieldId: EMPTY_ID, value: '', create: createPayload(create) };
    }
    const field = actionFields(table).find(f => f.id === action.fieldId);
    if (!field) throw new Error(`「${label}」請選要改的欄位`);
    if (!field.options?.some(o => o.isActive && o.value === action.value)) throw new Error(`「${label}」請選要改成什麼`);
    return { id: action.id || newId(), label, fieldId: field.id, value: action.value };
  });
  return kept.length ? kept : null;
}

// 已保存元件指向的表或欄位被刪掉時，畫面上先說清楚，不送出會失敗的設定。

export function widgetProblem(widget, tables) {
  if (widget.source === INBOX_SOURCE) return '';
  const table = tables.find(t => t.id === widget.tableId);
  if (!table) return '資料表已刪除或無法讀取';
  const active = id => table.fields.some(f => f.id === id && f.isActive);
  if (widget.valueFieldId && !active(widget.valueFieldId)) return '計算用的欄位已刪除';
  if (widget.groupFieldId && !active(widget.groupFieldId)) return '分組欄位已刪除';
  if ((widget.filters || []).some(f => !active(f.fieldId))) return '篩選條件的欄位已刪除';
  if ((widget.sorts || []).some(s => !active(s.fieldId))) return '排序的欄位已刪除';
  // 明細跟著的連結欄在對方清單那張表上，所以在所有表裡找。
  const anyActive = id => tables.some(t => t.fields.some(f => f.id === id && f.isActive));
  if (widget.followFieldId && !anyActive(widget.followFieldId)) return '跟著用的連結欄已刪除';
  // 連結帶來的欄位被刪掉時不算問題：清單直接不顯示那欄，下次儲存時後端也會略過。
  return '';
}

// 篩選條件寫成看得懂的一句，例如「出貨日期＝今天、狀態＝待出貨」。names：連結欄的值（資料 Id）→ 名稱。
const opSymbols = { eq: '＝', ne: '≠', gt: '＞', gte: '≥', lt: '＜', lte: '≤' };
export function filterText(filters, table, names = {}) {
  return (filters || []).map(filter => {
    const field = table?.fields.find(item => item.id === filter.fieldId);
    if (!field) return '';
    if (filter.operator === 'empty') return `${field.label}空白`;
    if (filter.operator === 'notEmpty') return `${field.label}有填`;
    let value = filter.value;
    if (field.type === 'date' && value === TODAY) value = '今天';
    if (field.type === 'date' && value === MONTH_START) value = '本月 1 日';
    else if (field.type === 'singleSelect') value = field.options?.find(option => option.value === value)?.label ?? value;
    else if (field.type === 'link') value = names[value] || '指定的資料';
    else if (['number', 'formula'].includes(field.type)) value = fixedNumber(field, value);
    if (filter.operator === 'contains') return `${field.label}包含「${value}」`;
    return `${field.label}${opSymbols[filter.operator] || filter.operator}${value}`;
  }).filter(Boolean).join('、');
}

export function describeWidget(widget, table, followTitle = '', names = {}, followLinkLabel = '') {
  if (widget.source === INBOX_SOURCE) return '收件匣 · 待確認的訊息';
  if (!table) return '';
  const parts = [table.name];
  if (widget.type === 'detail') {
    if (!followTitle) return table.name;
    return followLinkLabel ? `${table.name} · 「${followTitle}」選的那筆的${followLinkLabel}` : `${table.name} · 「${followTitle}」選的那筆`;
  }
  if (followTitle) parts.push(`跟著「${followTitle}」`);
  parts.push(filterText(widget.filters, table, names) || '全部資料');
  if (widget.metric === 'avg') parts.push('空白不計入平均');
  return parts.join(' · ');
}

export function formatValue(value, metric) {
  if (value == null) return '—';
  const digits = metric === 'avg' ? 2 : 4;
  return Number(value).toLocaleString('zh-TW', { maximumFractionDigits: digits });
}

// names：連結欄分組時，資料 Id → 名稱（由畫面另外讀取）；還沒讀到時先顯示「…」。
export function groupLabel(key, field, names = null) {
  if (key == null || key === '') return '（空白）';
  if (field?.type === 'singleSelect') return field.options?.find(o => o.value === key)?.label || key;
  if (field?.type === 'link') return names?.[key] || '…';
  return key;
}

// 長條依數值由大到小；超過 limit 組時，筆數與加總把其餘合併成「其他」，平均不能直接相加所以只註明未顯示組數。
export function chartRows(groups, field, metric, limit = 10, names = null, byMonth = false) {
  const mapped = (groups || []).map(g => ({ key: g.key, label: byMonth && g.key ? `${g.key.slice(0, 4)} 年 ${Number(g.key.slice(5, 7))} 月` : groupLabel(g.key, field, names), value: g.value, count: g.count }));
  // 依月份（趨勢）照時間排、全部列出；其他分組依數值大到小。
  const rows = byMonth ? mapped : mapped.sort((a, b) => (b.value ?? -Infinity) - (a.value ?? -Infinity) || a.label.localeCompare(b.label, 'zh-TW'));
  if (byMonth) limit = rows.length;
  const shown = rows.slice(0, limit), rest = rows.slice(limit);
  let hidden = 0;
  if (rest.length && metric !== 'avg') {
    shown.push({ key: '__other__', label: `其他（${rest.length} 組）`, value: rest.reduce((s, r) => s + (r.value ?? 0), 0), count: rest.reduce((s, r) => s + r.count, 0), other: true });
  } else hidden = rest.length;
  const max = Math.max(0, ...shown.map(r => Math.abs(r.value ?? 0)));
  const signed = shown.some(r => (r.value ?? 0) < 0);
  return {
    hidden, signed,
    rows: shown.map(r => {
      const width = max ? Math.abs(r.value ?? 0) / max * (signed ? 50 : 100) : 0;
      return { ...r, width, left: signed ? ((r.value ?? 0) < 0 ? 50 - width : 50) : 0 };
    }),
  };
}

export function moveItem(list, index, delta) {
  const target = index + delta;
  if (target < 0 || target >= list.length) return list;
  const next = [...list];
  [next[index], next[target]] = [next[target], next[index]];
  return next;
}
