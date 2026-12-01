import { test } from 'node:test';
import assert from 'node:assert/strict';
import { approvalFlow, compatible, createPayload, describeRule, enabledCount, formatValue, friendlyError, logStats, mappingSources, ruleNotes, sortRules, sourceFieldsFor, suggestMappings } from './flowDiagram.js';

const field = (id, type, extra = {}) => ({ id, label: id, type, isActive: true, ...extra });
const status = field('狀態', 'singleSelect', { options: [{ value: 'o1', label: '待處理' }, { value: 'o2', label: '已完成' }] });
const fields = [status, field('金額', 'number'), field('備註', 'text'), field('總計', 'formula'), field('舊欄', 'text', { isActive: false }), field('客戶', 'link')];
const rule = (id, trigger, extra = {}) => ({ id, name: `規則${id}`, enabled: true, version: 1, definition: { trigger, triggerFieldId: null, conditions: [], actions: [], ...extra } });

test('sortRules follows the engine order (Id, case-insensitive)', () => {
  assert.deepEqual(sortRules([{ id: 'B2' }, { id: 'a1' }, { id: 'b1' }]).map(r => r.id), ['a1', 'b1', 'B2']);
});

test('formatValue shows labels, short link ids and blanks', () => {
  assert.equal(formatValue(status, 'o2'), '已完成');
  assert.equal(formatValue(status, 'gone'), 'gone');
  assert.equal(formatValue(field('客戶', 'link'), '12345678-aaaa'), '資料 12345678');
  assert.equal(formatValue(field('x', 'text'), ''), '空白');
  assert.equal(formatValue(field('x', 'number'), 0), '0');
});

test('describeRule writes trigger, conditions and actions in plain words', () => {
  const described = describeRule(rule('a', 'update', {
    triggerFieldId: '狀態',
    conditions: [{ fieldId: '狀態', operator: 'eq', value: 'o2' }, { fieldId: '備註', operator: 'empty' }, { fieldId: '金額', operator: 'gt', value: 100 },
      { fieldId: '狀態', operator: 'ne', value: 'o2' }, { fieldId: '備註', operator: 'notEmpty' }],
    actions: [{ fieldId: '備註', value: '完成' }, { fieldId: '金額', value: null }],
  }), fields);
  assert.equal(described.trigger, '「狀態」被修改時');
  assert.deepEqual(described.conditions, ['「狀態」等於「已完成」', '「備註」沒填', '「金額」大於「100」', '「狀態」不等於「已完成」', '「備註」有填']);
  assert.deepEqual(described.actions, ['把「備註」設為「完成」', '清空「金額」']);
  assert.deepEqual(described.issues, []);
  assert.equal(describeRule(rule('b', 'create'), fields).trigger, '新增資料時');
});

test('describeRule flags removed, disabled and computed fields once', () => {
  const described = describeRule(rule('a', 'update', {
    triggerFieldId: '舊欄', conditions: [{ fieldId: '舊欄', operator: 'empty' }], actions: [{ fieldId: 'gone', value: 'x' }, { fieldId: '總計', value: 1 }],
  }), fields);
  assert.equal(described.trigger, '「舊欄」被修改時');
  assert.deepEqual(described.actions, ['把「已刪除的欄位」設為「x」', '把「總計」設為「1」']);
  assert.deepEqual(described.issues, ['欄位「舊欄」已停用', '引用的欄位已刪除', '欄位「總計」是計算欄位，規則不能使用']);
});

test('ruleNotes explains overwrite order, no chaining and condition snapshots', () => {
  const first = rule('a', 'create', { actions: [{ fieldId: '備註', value: '甲' }, { fieldId: '狀態', value: 'o1' }] });
  const second = rule('b', 'create', { conditions: [{ fieldId: '狀態', operator: 'eq', value: 'o1' }], actions: [{ fieldId: '備註', value: '乙' }] });
  const onUpdate = rule('c', 'update', { triggerFieldId: '狀態', actions: [{ fieldId: '金額', value: 1 }] });
  const notes = ruleNotes([onUpdate, second, first], fields);
  assert.deepEqual(notes.get('a'), [
    '第 2 條「規則b」也會設定「備註」，兩條同時符合時以第 2 條為準。',
    '本條改「狀態」不會再觸發「規則c」（規則不連鎖觸發）。',
  ]);
  assert.deepEqual(notes.get('b'), [
    '會覆蓋第 1 條「規則a」對「備註」的設定（兩條同時符合時）。',
    '條件「狀態」只看使用者輸入的值，看不到「規則a」改的結果。',
  ]);
  assert.deepEqual(notes.get('c'), []);
});

test('ruleNotes ignores disabled rules and different triggers', () => {
  const first = rule('a', 'create', { actions: [{ fieldId: '備註', value: '甲' }] });
  const off = { ...rule('b', 'create', { actions: [{ fieldId: '備註', value: '乙' }] }), enabled: false };
  const other = rule('c', 'update', { triggerFieldId: '金額', actions: [{ fieldId: '備註', value: '丙' }] });
  const notes = ruleNotes([first, off, other], fields);
  assert.deepEqual([...notes.values()].flat(), []);
});

test('logStats counts outcomes for one rule and keeps the latest error', () => {
  const logs = [
    { ruleId: 'a', outcome: 'error', error: '新錯誤', at: '2026-11-06T10:00:00Z' },
    { ruleId: 'a', outcome: 'success', at: '2026-11-06T09:00:00Z' },
    { ruleId: 'b', outcome: 'success', at: '2026-11-06T11:00:00Z' },
    { ruleId: 'a', outcome: 'error', error: '舊錯誤', at: '2026-11-06T08:00:00Z' },
    { ruleId: 'a', outcome: 'skipped', at: '2026-11-06T07:00:00Z' },
  ];
  assert.deepEqual(logStats(logs, 'a'), { success: 1, skipped: 1, error: 2, lastError: '新錯誤', lastAt: '2026-11-06T10:00:00Z' });
  assert.deepEqual(logStats([], 'a'), { success: 0, skipped: 0, error: 0, lastError: '', lastAt: null });
});

test('enabledCount counts enabled rules per trigger', () => {
  const rules = [rule('a', 'create'), { ...rule('b', 'create'), enabled: false }, rule('c', 'update')];
  assert.equal(enabledCount(rules, 'create'), 1);
  assert.equal(enabledCount(rules, 'update'), 1);
});

test('friendlyError translates the stale-field engine message and keeps others', () => {
  assert.equal(friendlyError('Automation fields must be ordinary active writable fields of this table.'), '規則用到的欄位已停用、刪除，或是不能寫入的計算欄位。');
  assert.equal(friendlyError('金額 必須是數字'), '金額 必須是數字');
});

// 流程設計器第一批：簽核觸發、今天、跨表新增。
const orders = { id: 'T1', name: '工單', fields: [status, field('標題', 'text'), field('結案日', 'date'), field('筆數', 'formula'), field('帶入', 'lookup')] };
const ships = { id: 'T2', name: '出貨紀錄', fields: [
  field('工單', 'link', { linkedTableId: 'T1' }), field('標題', 'text', { required: true }), field('類型', 'text'), field('出貨日', 'date', { required: true }),
  field('數量', 'number'), field('客戶', 'link', { linkedTableId: 'T9' }), field('小計', 'formula'), field('停用', 'text', { isActive: false })] };

test('describeRule names approval triggers, today actions and cross-table creations', () => {
  const described = describeRule(rule('a', 'approve', {
    actions: [{ fieldId: '結案日', value: null, source: 'today' }],
    creates: [{ tableId: 'T2', values: [{ fieldId: '工單', source: 'record' }, { fieldId: '標題', source: 'field', sourceFieldId: '標題' }, { fieldId: '出貨日', source: 'today' }, { fieldId: '類型', source: 'value', value: '一般' }] }],
  }), orders.fields, [orders, ships]);
  assert.equal(described.trigger, '核准時');
  assert.deepEqual(described.actions, ['把「結案日」設為今天']);
  assert.deepEqual(described.creates, [{ tableId: 'T2', tableName: '出貨紀錄', exists: true, linksBack: true, values: ['工單＝連到本筆', '標題＝本筆「標題」', '出貨日＝今天', '類型＝「一般」'] }]);
  assert.deepEqual(described.issues, []);
  assert.equal(describeRule(rule('b', 'submit'), orders.fields).trigger, '送審時');
  assert.equal(describeRule(rule('c', 'reject'), orders.fields).trigger, '退回時');
});

test('describeRule flags deleted target tables, stale target fields and stale sources', () => {
  const gone = describeRule(rule('a', 'approve', { creates: [{ tableId: 'X', values: [{ fieldId: 'q', source: 'today' }] }] }), orders.fields, [orders, ships]);
  assert.equal(gone.creates[0].tableName, '已刪除的資料表');
  assert.deepEqual(gone.issues, ['新增的目標資料表已刪除']);
  const stale = describeRule(rule('b', 'create', { creates: [{ tableId: 'T2', values: [{ fieldId: '停用', source: 'value', value: 'x' }, { fieldId: '標題', source: 'field', sourceFieldId: '帶入' }] }] }), orders.fields, [orders, ships]);
  assert.deepEqual(stale.issues, ['「出貨紀錄」的欄位「停用」已停用或不能寫入', '欄位「帶入」已停用或不能當來源']);
});

test('approvalFlow lists enabled rules under each approval action in engine order', () => {
  const flow = approvalFlow([rule('b', 'approve'), rule('a', 'approve'), { ...rule('c', 'submit'), enabled: false }, rule('d', 'reject'), rule('e', 'create')]);
  assert.deepEqual(flow.approve.map(r => [r.name, r.order]), [['規則a', 1], ['規則b', 2]]);
  assert.deepEqual(flow.submit, []);
  assert.deepEqual(flow.reject.map(r => r.order), [4]);
});

test('compatible and mappingSources mirror the server rules', () => {
  const by = (table, id) => table.fields.find(f => f.id === id);
  assert.ok(compatible(field('a', 'text'), field('b', 'text')));
  assert.ok(compatible(status, field('b', 'text')));
  assert.ok(compatible(field('a', 'formula'), field('b', 'number')));
  assert.ok(!compatible(field('a', 'formula'), field('b', 'text')));
  assert.ok(!compatible(field('a', 'text'), field('b', 'date')));
  assert.ok(compatible(field('a', 'link', { linkedTableId: 'X' }), field('b', 'link', { linkedTableId: 'X' })));
  assert.ok(!compatible(field('a', 'link', { linkedTableId: 'X' }), field('b', 'link', { linkedTableId: 'Y' })));
  assert.deepEqual(mappingSources(orders, by(ships, '工單')).map(s => s.value), ['value', 'record']);
  assert.deepEqual(mappingSources(orders, by(ships, '出貨日')).map(s => s.value), ['value', 'field', 'today']);
  assert.deepEqual(mappingSources(orders, by(ships, '數量')).map(s => s.value), ['value', 'field']);
  // 同一條規則前面新增了某張表，連到那張表的連結欄可以「連到前面新增的那筆」（明細連到剛新增的單頭）。
  const header = field('單頭', 'link', { linkedTableId: 'H' });
  assert.deepEqual(mappingSources(orders, header, ['H']).map(s => s.value), ['value', 'created']);
  assert.deepEqual(mappingSources(orders, header, ['Z']).map(s => s.value), ['value']);
  assert.deepEqual(sourceFieldsFor(orders, by(ships, '類型')).map(f => f.id), ['狀態', '標題']);
});

test('suggestMappings links back, matches same-named fields and fills required ones', () => {
  assert.deepEqual(suggestMappings(orders, ships), [
    { fieldId: '工單', source: 'record' },
    { fieldId: '標題', source: 'field', sourceFieldId: '標題' },
    { fieldId: '出貨日', source: 'today' },
  ]);
});

test('createPayload sends only the value or source field that the source needs', () => {
  assert.deepEqual(createPayload({ tableId: 'T2', values: [
    { fieldId: 'a', source: 'value', value: 1, sourceFieldId: 'x' }, { fieldId: 'b', source: 'field', sourceFieldId: 'y', value: 'z' }, { fieldId: 'c', source: 'today', value: 'w' }] }),
  { tableId: 'T2', values: [{ fieldId: 'a', source: 'value', value: 1 }, { fieldId: 'b', source: 'field', sourceFieldId: 'y' }, { fieldId: 'c', source: 'today' }] });
});

test('ruleNotes explains that created records do not chain and may become locked', () => {
  const creating = rule('a', 'approve', { creates: [{ tableId: 'T2', values: [{ fieldId: '工單', source: 'record' }] }] });
  const plain = rule('b', 'create', { creates: [{ tableId: 'T2', values: [{ fieldId: '標題', source: 'value', value: 'x' }] }] });
  const notes = ruleNotes([creating, plain], orders.fields, [orders, ships]);
  assert.deepEqual(notes.get('a'), ['在「出貨紀錄」新增的資料不會再觸發「出貨紀錄」的規則。', '新增的資料連到本筆；本筆待審或已核准期間，它也會跟著鎖定、不能修改。']);
  assert.deepEqual(notes.get('b'), ['在「出貨紀錄」新增的資料不會再觸發「出貨紀錄」的規則。']);
});

test('friendlyError translates cross-table creation failures', () => {
  assert.equal(friendlyError('Target field "類型" has no option "維修".'), '目標欄位「類型」沒有「維修」這個選項。');
  assert.equal(friendlyError('[出貨紀錄] 品項 is required.'), '「出貨紀錄」的「品項」必填，但新增時沒有值。');
  assert.equal(friendlyError('A linked parent is pending or approved; its details cannot change.'), '新資料要連到的資料正在待審或已核准，不能新增。');
  assert.equal(friendlyError('Target table was not found in this workspace.'), '要新增資料的目標資料表已刪除。');
});
