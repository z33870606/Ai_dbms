// 儀表板的純邏輯：元件預設值、送出前檢查、顯示格式與長條圖資料。數字本身一律來自後端 /api/dashboards/data。
import { operators } from './viewQuery.js';

export const MAX_WIDGETS = 24;
export const metricNames = { count: '筆數', sum: '加總', avg: '平均' };
export const sizeNames = { small: '小', medium: '中', large: '大' };
export const typeNames = { kpi: '數字卡', bar: '長條圖' };
const numericTypes = ['number', 'formula'];
const groupTypes = ['text', 'singleSelect', 'link', 'date'];

export const valueFields = table => (table?.fields || []).filter(f => f.isActive && numericTypes.includes(f.type));
export const groupFields = table => (table?.fields || []).filter(f => f.isActive && groupTypes.includes(f.type));
export const filterFields = table => (table?.fields || []).filter(f => f.isActive && f.type !== 'lookup');

export function newId() {
  return globalThis.crypto?.randomUUID?.() ?? 'xxxxxxxx-xxxx-4xxx-8xxx-xxxxxxxxxxxx'.replace(/x/g, () => Math.floor(Math.random() * 16).toString(16));
}

export function newWidget(type, table) {
  return {
    id: newId(), type, title: '', tableId: table?.id || '', filters: [], metric: 'count', valueFieldId: null,
    groupFieldId: type === 'bar' ? (groupFields(table).find(f => f.type === 'singleSelect') || groupFields(table)[0])?.id || null : null,
    size: type === 'bar' ? 'medium' : 'small',
  };
}

// 使用者沒有自己取標題時，依設定產生短標題，例如「維修工單筆數」「各負責技師的維修費用加總」。
// 卡片副標已寫出資料表名稱，這裡不再重複；欄位名稱尾端的單位括號（如「(NT$)」）省略。
const bareLabel = label => String(label || '').replace(/\s*[（(][^（）()]*[)）]\s*$/, '') || String(label || '');
export function suggestTitle(widget, table) {
  if (!table) return '';
  const field = id => table.fields.find(f => f.id === id);
  const metric = widget.metric === 'count'
    ? `${table.name}筆數`
    : `${bareLabel(field(widget.valueFieldId)?.label) || '數值'}${metricNames[widget.metric]}`;
  const group = widget.type === 'bar' && field(widget.groupFieldId) ? `各${bareLabel(field(widget.groupFieldId).label)}的` : '';
  return `${group}${metric}`.slice(0, 100);
}

// 編輯中的元件轉成 API 格式；有問題時丟出可直接顯示的中文訊息。後端仍會再完整驗證一次。
export function widgetPayload(widget, table) {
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
  let valueFieldId = null, groupFieldId = null;
  if (widget.metric !== 'count') {
    if (!valueFields(table).some(f => f.id === widget.valueFieldId)) throw new Error('加總或平均請選擇數字欄位');
    valueFieldId = widget.valueFieldId;
  }
  if (widget.type === 'bar') {
    if (!groupFields(table).some(f => f.id === widget.groupFieldId)) throw new Error('長條圖請選擇分組欄位');
    groupFieldId = widget.groupFieldId;
  }
  return { id: widget.id, type: widget.type, title, tableId: table.id, filters, metric: widget.metric, valueFieldId, groupFieldId, size: widget.size };
}

// 已保存元件指向的表或欄位被刪掉時，畫面上先說清楚，不送出會失敗的設定。
export function widgetProblem(widget, tables) {
  const table = tables.find(t => t.id === widget.tableId);
  if (!table) return '資料表已刪除或無法讀取';
  const active = id => table.fields.some(f => f.id === id && f.isActive);
  if (widget.valueFieldId && !active(widget.valueFieldId)) return '計算用的欄位已刪除';
  if (widget.groupFieldId && !active(widget.groupFieldId)) return '分組欄位已刪除';
  if ((widget.filters || []).some(f => !active(f.fieldId))) return '篩選條件的欄位已刪除';
  return '';
}

export function describeWidget(widget, table) {
  if (!table) return '';
  const parts = [table.name];
  const count = widget.filters?.length || 0;
  parts.push(count ? `符合 ${count} 項條件的全部資料` : '全部資料');
  if (widget.metric === 'avg') parts.push('空白不計入平均');
  return parts.join(' · ');
}

export function formatValue(value, metric) {
  if (value == null) return '—';
  const digits = metric === 'avg' ? 2 : 4;
  return Number(value).toLocaleString('zh-TW', { maximumFractionDigits: digits });
}

export function groupLabel(key, field) {
  if (key == null || key === '') return '（空白）';
  if (field?.type === 'singleSelect') return field.options?.find(o => o.value === key)?.label || key;
  if (field?.type === 'link') return `資料 ${key.slice(0, 8)}`;
  return key;
}

// 長條依數值由大到小；超過 limit 組時，筆數與加總把其餘合併成「其他」，平均不能直接相加所以只註明未顯示組數。
export function chartRows(groups, field, metric, limit = 10) {
  const rows = (groups || []).map(g => ({ key: g.key, label: groupLabel(g.key, field), value: g.value, count: g.count }))
    .sort((a, b) => (b.value ?? -Infinity) - (a.value ?? -Infinity) || a.label.localeCompare(b.label, 'zh-TW'));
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

export const draftSnapshot = draft => JSON.stringify(draft ? { name: draft.name, widgets: draft.widgets } : null);
