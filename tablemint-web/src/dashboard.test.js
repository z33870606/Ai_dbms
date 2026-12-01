import test from 'node:test';
import assert from 'node:assert/strict';
import { chartRows, formatValue, groupLabel, moveItem, newWidget, suggestTitle, widgetPayload, widgetProblem } from './dashboard.js';

const table = {
  id: 't1', name: '維修工單',
  fields: [
    { id: 'f-title', label: '單號', type: 'text', isActive: true },
    { id: 'f-status', label: '狀態', type: 'singleSelect', isActive: true, options: [{ value: 'open', label: '處理中' }, { value: 'done', label: '已完成' }] },
    { id: 'f-fee', label: '維修費用', type: 'number', isActive: true },
    { id: 'f-model', label: '型號', type: 'lookup', isActive: true },
    { id: 'f-old', label: '舊欄', type: 'number', isActive: false },
  ],
};

test('new widgets pick sensible defaults', () => {
  const kpi = newWidget('kpi', table), bar = newWidget('bar', table);
  assert.equal(kpi.metric, 'count'); assert.equal(kpi.size, 'small'); assert.equal(kpi.groupFieldId, null);
  assert.equal(bar.groupFieldId, 'f-status'); assert.equal(bar.size, 'medium');
  assert.notEqual(kpi.id, bar.id);
});

test('titles are suggested from the settings when left blank', () => {
  const widget = { ...newWidget('bar', table), metric: 'sum', valueFieldId: 'f-fee' };
  assert.equal(suggestTitle(widget, table), '各狀態的維修費用合計');
  assert.equal(widgetPayload(widget, table).title, '各狀態的維修費用合計');
  assert.equal(suggestTitle(newWidget('kpi', table), table), '維修工單筆數');
  assert.equal(suggestTitle({ ...newWidget('bar', table) }, table), '各狀態的維修工單筆數');
  const priced = { ...table, fields: table.fields.map(f => f.id === 'f-fee' ? { ...f, label: '維修費用 (NT$)' } : f) };
  assert.equal(suggestTitle({ ...widget, type: 'kpi', groupFieldId: null }, priced), '維修費用合計');
  assert.equal(widgetPayload({ ...widget, title: '  費用  ' }, table).title, '費用');
});

test('payload converts filter values and rejects incomplete settings in Chinese', () => {
  const base = newWidget('kpi', table);
  const payload = widgetPayload({ ...base, filters: [{ fieldId: 'f-fee', operator: 'gt', value: '100' }, { fieldId: 'f-status', operator: 'eq', value: 'open' }, { fieldId: 'f-title', operator: 'notEmpty', value: 'x' }] }, table);
  assert.deepEqual(payload.filters, [{ fieldId: 'f-fee', operator: 'gt', value: 100 }, { fieldId: 'f-status', operator: 'eq', value: 'open' }, { fieldId: 'f-title', operator: 'notEmpty' }]);
  assert.equal(payload.valueFieldId, null);
  assert.throws(() => widgetPayload({ ...base, metric: 'sum' }, table), /數字欄位/);
  assert.throws(() => widgetPayload({ ...base, metric: 'avg', valueFieldId: 'f-old' }, table), /數字欄位/);
  assert.throws(() => widgetPayload({ ...base, filters: [{ fieldId: 'f-fee', operator: 'gt', value: 'abc' }] }, table), /請填數字/);
  assert.throws(() => widgetPayload({ ...base, filters: [{ fieldId: 'f-model', operator: 'eq', value: 'x' }] }, table), /已不存在/);
  assert.throws(() => widgetPayload({ ...newWidget('bar', table), groupFieldId: 'f-fee' }, table), /分組欄位/);
  assert.throws(() => widgetPayload(base, null), /資料表/);
  assert.equal(widgetPayload({ ...base, metric: 'sum', valueFieldId: 'f-fee', groupFieldId: 'f-status' }, table).groupFieldId, null);
});

test('saved widgets that point at removed tables or fields are flagged', () => {
  const widget = { ...newWidget('kpi', table), metric: 'sum', valueFieldId: 'f-fee' };
  assert.equal(widgetProblem(widget, [table]), '');
  assert.match(widgetProblem(widget, []), /資料表已刪除/);
  assert.match(widgetProblem({ ...widget, valueFieldId: 'f-old' }, [table]), /計算用的欄位/);
  assert.match(widgetProblem({ ...widget, filters: [{ fieldId: 'gone' }] }, [table]), /篩選條件/);
});

test('values format without pretending blanks are zero', () => {
  assert.equal(formatValue(null, 'avg'), '—');
  assert.equal(formatValue(1234567, 'sum'), '1,234,567');
  assert.equal(formatValue(2.34567, 'avg'), '2.35');
  assert.equal(groupLabel('open', table.fields[1]), '處理中');
  assert.equal(groupLabel(null, table.fields[1]), '（空白）');
  assert.equal(groupLabel('0f8b9c3e-1111-2222-3333-444444444444', { type: 'link' }), '…');
  assert.equal(groupLabel('0f8b9c3e-1111-2222-3333-444444444444', { type: 'link' }, { '0f8b9c3e-1111-2222-3333-444444444444': '林記餐飲' }), '林記餐飲');
  assert.equal(chartRows([{ key: 'a', value: 2, count: 2 }], { type: 'link' }, 'count', 10, { a: '王小明' }).rows[0].label, '王小明');
});

test('chart rows sort by value and merge the rest into an exact other bucket', () => {
  const groups = Array.from({ length: 13 }, (_, i) => ({ key: `k${i}`, count: i + 1, value: (i + 1) * 10 }));
  const { rows, hidden, signed } = chartRows(groups, { type: 'text' }, 'sum', 10);
  assert.equal(rows.length, 11);
  assert.equal(rows[0].label, 'k12'); assert.equal(rows[0].width, 100);
  assert.deepEqual([rows[10].label, rows[10].value, rows[10].count], ['其他（3 組）', 60, 6]);
  assert.equal(hidden, 0); assert.equal(signed, false);
  const avg = chartRows(groups, { type: 'text' }, 'avg', 10);
  assert.equal(avg.rows.length, 10); assert.equal(avg.hidden, 3);
  const negative = chartRows([{ key: 'a', count: 1, value: -5 }, { key: 'b', count: 1, value: 10 }], null, 'sum');
  assert.equal(negative.signed, true);
  assert.deepEqual(negative.rows.map(r => [r.left, r.width]), [[50, 50], [25, 25]]);
  assert.deepEqual(chartRows([], null, 'count').rows, []);
});

test('moving widgets swaps neighbours and ignores moves past the ends', () => {
  assert.deepEqual(moveItem(['a', 'b', 'c'], 0, 1), ['b', 'a', 'c']);
  assert.deepEqual(moveItem(['a', 'b', 'c'], 0, -1), ['a', 'b', 'c']);
  assert.deepEqual(moveItem(['a', 'b', 'c'], 2, 1), ['a', 'b', 'c']);
});

// 連結帶來的欄位：出貨品項 → 商品。
const products = {
  id: 'p', name: '商品',
  fields: [
    { id: 'p-name', label: '名稱', type: 'text', isActive: true },
    { id: 'p-stock', label: '現有庫存', type: 'number', isActive: true },
    { id: 'p-kind', label: '類別', type: 'singleSelect', isActive: true, options: [{ value: 'a', label: '文具' }] },
    { id: 'p-sup', label: '供應商名稱', type: 'lookup', isActive: true },
    { id: 'p-gone', label: '舊欄', type: 'number', isActive: false },
  ],
};
const lines = {
  id: 'l', name: '出貨品項',
  fields: [
    { id: 'l-qty', label: '數量', type: 'number', isActive: true },
    { id: 'l-product', label: '商品', type: 'link', linkedTableId: 'p', isActive: true },
  ],
};
const allTables = [products, lines];

test('a list offers plain fields of each linked table and puts them right after their link', async () => {
  const { linkedChoices, listEntries } = await import('./dashboard.js');
  const [choice] = linkedChoices(lines, allTables);
  assert.equal(choice.link.id, 'l-product');
  assert.deepEqual(choice.fields.map(f => f.id), ['p-name', 'p-stock', 'p-kind']); // 不含帶入欄與停用欄
  const widget = { visibleFieldIds: ['l-product', 'l-qty'], linkedColumns: [{ linkFieldId: 'l-product', fieldId: 'p-stock' }, { linkFieldId: 'l-product', fieldId: 'p-gone' }] };
  assert.deepEqual(listEntries(widget, lines, allTables).map(e => e.linked?.label || e.field.label), ['商品', '商品 › 現有庫存', '數量']);
  // 連結欄沒顯示時，帶來的欄位放最後。
  assert.deepEqual(listEntries({ ...widget, visibleFieldIds: ['l-qty'] }, lines, allTables).map(e => e.key), ['l-qty', 'l-product/p-stock']);
});

test('linked values are written like the source field and saved with the list', async () => {
  const { linkedText } = await import('./dashboard.js');
  assert.equal(linkedText(products.fields[2], 'a'), '文具');
  assert.equal(linkedText({ type: 'formula', decimals: 1 }, 2), '2.0');
  assert.equal(linkedText(products.fields[1], null), '');
  const list = { ...newWidget('list', lines), visibleFieldIds: ['l-qty'], linkedColumns: [{ linkFieldId: 'l-product', fieldId: 'p-stock' }] };
  assert.deepEqual(widgetPayload(list, lines).linkedColumns, [{ linkFieldId: 'l-product', fieldId: 'p-stock' }]);
  assert.equal(widgetPayload({ ...list, linkedColumns: [] }, lines).linkedColumns, null);
  assert.throws(() => widgetPayload({ ...list, linkedColumns: Array.from({ length: 9 }, (_, i) => ({ linkFieldId: 'l-product', fieldId: `x${i}` })) }, lines), /最多 8/);
});

test('a detail can follow the record that the selected row links to', () => {
  const detail = { ...newWidget('detail', products), followWidgetId: 'w-lines', followFieldId: 'l-product' };
  assert.equal(widgetPayload(detail, products).followFieldId, 'l-product');
  assert.equal(widgetPayload({ ...detail, followFieldId: null }, products).followFieldId, null);
  // 跟著用的連結欄在對方表上：找得到就不是問題；刪了才提醒。
  assert.equal(widgetProblem({ ...detail, tableId: 'p' }, allTables), '');
  assert.equal(widgetProblem({ ...detail, tableId: 'p', followFieldId: 'missing' }, allTables), '跟著用的連結欄已刪除');
  // 連結帶來的欄位被刪掉：清單照常顯示其他欄，不擋整個區塊。
  assert.equal(widgetProblem({ type: 'list', tableId: 'l', linkedColumns: [{ linkFieldId: 'l-product', fieldId: 'p-gone' }] }, allTables), '');
});

// ---- 頁面只放工作需要的東西：欄名改短、標色、唯讀摘要與按鈕 ----
test('a list shows short column names and describes its highlight rule', async () => {
  const { columnLabel, listEntries, highlightText } = await import('./dashboard.js');
  const widget = { visibleFieldIds: ['l-product', 'l-qty'], linkedColumns: [{ linkFieldId: 'l-product', fieldId: 'p-stock' }],
    labels: [{ key: 'l-product/p-stock', label: '庫存' }] };
  const entries = listEntries(widget, lines, allTables);
  assert.deepEqual(entries.map(e => columnLabel(widget, e)), ['商品', '庫存', '數量']);
  const rule = { key: 'l-qty', operator: 'gt', compareKey: 'l-product/p-stock' };
  assert.equal(highlightText(rule, entries, widget), '數量 大於 庫存');
});

test('list labels and highlights are cleaned before saving', () => {
  const list = { ...newWidget('list', lines), visibleFieldIds: ['l-product', 'l-qty'], linkedColumns: [{ linkFieldId: 'l-product', fieldId: 'p-stock' }],
    labels: [{ key: 'l-product/p-stock', label: ' 庫存 ' }, { key: 'l-qty', label: '' }, { key: 'gone', label: '不見' }],
    highlights: [{ key: 'l-qty', operator: 'gt', compareKey: 'l-product/p-stock', threshold: '' }] };
  const payload = widgetPayload(list, lines, allTables);
  assert.deepEqual(payload.labels, [{ key: 'l-product/p-stock', label: '庫存' }]);
  assert.deepEqual(payload.highlights, [{ key: 'l-qty', operator: 'gt', threshold: null, compareKey: 'l-product/p-stock' }]);
  assert.throws(() => widgetPayload({ ...list, highlights: [{ key: 'l-product', operator: 'gt', threshold: 1 }] }, lines, allTables), /數字欄/);
  assert.throws(() => widgetPayload({ ...list, highlights: [{ key: 'l-qty', operator: 'gt', threshold: 'x' }] }, lines, allTables), /請填數字/);
  assert.throws(() => widgetPayload({ ...list, labels: [{ key: 'l-qty', label: '長'.repeat(41) }] }, lines, allTables), /最多 40/);
});

test('a new detail is a read-only summary with chosen fields and optional buttons', () => {
  const orders = { id: 'o', name: '出貨單', fields: [
    { id: 'o-no', label: '單號', type: 'text', isActive: true },
    { id: 'o-status', label: '狀態', type: 'singleSelect', isActive: true, options: [{ value: 'pending', label: '待出貨', isActive: true }, { value: 'shipped', label: '已出貨', isActive: true }] },
  ] };
  const detail = { ...newWidget('detail', orders), followWidgetId: 'w-list' };
  assert.equal(detail.detailMode, 'summary');
  const action = { id: 'a1', label: ' 標為已出貨 ', fieldId: 'o-status', value: 'shipped' };
  const payload = widgetPayload({ ...detail, actions: [action] }, orders);
  assert.deepEqual([payload.detailMode, payload.visibleFieldIds], ['summary', ['o-no', 'o-status']]);
  assert.deepEqual(payload.actions, [{ id: 'a1', label: '標為已出貨', fieldId: 'o-status', value: 'shipped' }]);
  assert.throws(() => widgetPayload({ ...detail, visibleFieldIds: [] }, orders), /至少顯示一個欄位/);
  assert.throws(() => widgetPayload({ ...detail, actions: [{ ...action, fieldId: 'o-no' }] }, orders), /要改的欄位/);
  assert.throws(() => widgetPayload({ ...detail, actions: [{ ...action, label: '' }] }, orders), /按鈕文字/);
  // 表單模式不帶欄位與按鈕。
  const form = widgetPayload({ ...detail, detailMode: 'form', actions: [action] }, orders);
  assert.deepEqual([form.detailMode, form.visibleFieldIds, form.actions], ['form', null, null]);
});

// ---- 數字卡算收件匣、新增一筆的按鈕 ----
test('an inbox number card has no table and only counts', () => {
  const payload = widgetPayload({ ...newWidget('kpi', products), source: 'inbox', title: '', filters: [{ fieldId: 'x', operator: 'eq', value: 1 }], alert: true }, null);
  assert.deepEqual([payload.source, payload.title, payload.tableId, payload.filters, payload.metric, payload.alert],
    ['inbox', '收件匣待確認', '00000000-0000-0000-0000-000000000000', [], 'count', true]);
  assert.equal(widgetProblem(payload, []), '');
});

test('a create button sends the target table and mapped values', () => {
  const detail = { ...newWidget('detail', products), followWidgetId: 'w1', detailMode: 'summary', visibleFieldIds: [products.fields[0].id],
    actions: [{ id: 'a1', label: ' 請購 ', kind: 'create', create: { tableId: 'l', values: [
      { fieldId: 'l-product', source: 'record', value: '', sourceFieldId: '' }, { fieldId: 'l-qty', source: 'value', value: 3, sourceFieldId: '' }] } }] };
  const [action] = widgetPayload(detail, products, allTables).actions;
  assert.deepEqual(action, { id: 'a1', label: '請購', kind: 'create', fieldId: '00000000-0000-0000-0000-000000000000', value: '',
    create: { tableId: 'l', values: [{ fieldId: 'l-product', source: 'record' }, { fieldId: 'l-qty', source: 'value', value: 3 }] } });
  const broken = (values, tableId = 'l') => () => widgetPayload({ ...detail, actions: [{ ...detail.actions[0], create: { tableId, values } }] }, products, allTables);
  assert.throws(broken([], 'l'), /至少帶入一個欄位/);
  assert.throws(broken([{ fieldId: 'l-qty', source: 'value' }], ''), /新增到哪張表/);
  assert.throws(broken([{ fieldId: 'l-qty', source: 'field', sourceFieldId: '' }]), /哪個欄位帶入/);
  assert.throws(broken([{ fieldId: 'l-qty', source: 'value' }, { fieldId: 'l-qty', source: 'today' }]), /只能帶入一次/);
});

// ---- 修正批：清單先列幾筆、日期和今天比、長條圖依月份 ----
test('a list keeps its first-rows limit and a date column can be compared with today', () => {
  const dated = { id: 'd', name: '出貨單', fields: [
    { id: 'd-no', label: '單號', type: 'text', isActive: true },
    { id: 'd-date', label: '出貨日期', type: 'date', isActive: true },
  ] };
  const list = { ...newWidget('list', dated), visibleFieldIds: ['d-no', 'd-date'], rowLimit: '5',
    highlights: [{ key: 'd-date', operator: 'lt', compareKey: null, threshold: '' }] };
  const payload = widgetPayload(list, dated, [dated]);
  assert.equal(payload.rowLimit, 5);
  assert.deepEqual(payload.highlights, [{ key: 'd-date', operator: 'lt', threshold: null, compareKey: null, today: true }]);
  assert.equal(widgetPayload({ ...list, rowLimit: '50' }, dated, [dated]).rowLimit, null);
  const bar = { ...newWidget('bar', dated), groupFieldId: 'd-date', groupBy: 'month' };
  assert.equal(widgetPayload(bar, dated, [dated]).groupBy, 'month');
  assert.equal(widgetPayload({ ...bar, type: 'kpi' }, dated, [dated]).groupBy ?? null, null);
});

test('month groups keep their time order and are all shown', () => {
  const groups = ['2026-07', '2026-08', '2026-09', '2026-10', '2026-11', '2026-12'].map((key, i) => ({ key, count: 1, value: 100 - i }));
  const chart = chartRows(groups, { type: 'date' }, 'sum', 3, null, true);
  assert.deepEqual(chart.rows.map(r => r.label), ['2026 年 7 月', '2026 年 8 月', '2026 年 9 月', '2026 年 10 月', '2026 年 11 月', '2026 年 12 月']);
});
