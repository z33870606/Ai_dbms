import test from 'node:test';
import assert from 'node:assert/strict';
import { conditionText, defaultValues, groupIndexes, hiddenFieldIds, layoutItems, layoutPayload, layoutProblems, moveLayout, taipeiToday } from './formLayout.js';
const table = { fields: [
  { id: 'a', fieldKey: 'alpha', isActive: true, type: 'text' },
  { id: 'b', fieldKey: 'beta', isActive: true, type: 'link' },
  { id: 'c', isActive: false },
] };
test('layout keeps saved order, appends new fields, ignores removed and inactive fields', () => {
  const before = structuredClone(table);
  const items = layoutItems(table, [{ fieldId: 'b', width: 1 }, { title: '標題', width: 2 }, { fieldId: 'c' }, { fieldId: 'deleted' }, { fieldId: 'b' }]);
  assert.deepEqual(layoutPayload(items), [{ fieldId: 'b', width: 1 }, { title: '標題', width: 2 }, { fieldId: 'a', width: 1 }]);
  assert.deepEqual(table, before);
});
test('moving layout and changing width do not mutate field definitions', () => {
  const items = layoutItems(table);
  const moved = moveLayout(items, 0, 1);
  moved[0].width = 1;
  assert.deepEqual(layoutPayload(moved), [{ fieldId: 'b', width: 1 }, { fieldId: 'a', width: 1 }]);
  assert.deepEqual(table.fields.map(f => f.id), ['a', 'b', 'c']);
});

// 與後端 FormRulesTests 對應的案例。
const repair = { fields: [
  { id: 'kind', fieldKey: 'kind', label: '類型', type: 'singleSelect', isActive: true, options: [{ value: 'a', label: 'A', isActive: true }, { value: 'b', label: 'B', isActive: true }, { value: 'x', label: 'X', isActive: false }] },
  { id: 'part', fieldKey: 'part', label: '零件', type: 'text', isActive: true, required: true },
  { id: 'cost', fieldKey: 'cost', label: '費用', type: 'number', numberMode: 'integer', isActive: true },
  { id: 'note', fieldKey: 'note', label: '備註', type: 'text', isActive: true },
  { id: 'old', fieldKey: 'old', label: '舊', type: 'text', isActive: false },
  { id: 'day', fieldKey: 'day', label: '日期', type: 'date', isActive: true },
] };
const saved = [
  { fieldId: 'kind', width: 1, defaultValue: 'a' },
  { title: '群組', width: 2, visibleWhen: { fieldId: 'kind', operator: 'equals', value: 'b' }, collapsed: true },
  { fieldId: 'part', width: 1 },
  { fieldId: 'cost', width: 1, visibleWhen: { fieldId: 'part', operator: 'filled' }, defaultValue: 3 },
  { title: '其他', width: 2 },
  { fieldId: 'note', width: 2, visibleWhen: { fieldId: 'old', operator: 'equals', value: 'x' } },
  { fieldId: 'day', width: 1, defaultToday: true },
];
test('hidden fields follow groups, chains and ignore inactive sources like the backend', () => {
  const ids = values => [...hiddenFieldIds(repair, saved, values)].sort().join(',');
  assert.equal(ids({}), 'cost,part');
  assert.equal(ids({ kind: 'a', part: 'p' }), 'cost,part');
  assert.equal(ids({ kind: 'b' }), 'cost');
  assert.equal(ids({ kind: 'b', part: '  ' }), 'cost');
  assert.equal(ids({ kind: 'b', part: 'p' }), '');
  const numbers = [{ fieldId: 'cost' }, { fieldId: 'part', visibleWhen: { fieldId: 'cost', operator: 'equals', value: '10' } }, { fieldId: 'note', visibleWhen: { fieldId: 'cost', operator: 'notEquals', value: '10' } }];
  assert.deepEqual([...hiddenFieldIds(repair, numbers, { cost: '10.0' })], ['note']);
  assert.deepEqual([...hiddenFieldIds(repair, numbers, { cost: '' })], ['part']);
});
test('payload round-trips conditions, defaults and collapsed groups and omits unset settings', () => {
  const items = layoutItems(repair, saved);
  assert.deepEqual(layoutPayload(items), saved);
  assert.deepEqual(groupIndexes(items), [-1, 1, 1, 1, 4, 4, 4]);
});
test('defaults use Taiwan today and skip values that no longer fit the field', () => {
  assert.equal(taipeiToday(new Date('2026-11-06T16:00:00Z')), '2026-11-07');
  assert.equal(taipeiToday(new Date('2026-11-06T15:59:00Z')), '2026-11-06');
  assert.deepEqual(defaultValues(repair, saved, '2026-11-07'), { kind: 'a', cost: '3', day: '2026-11-07' });
  assert.deepEqual(defaultValues(repair, [{ fieldId: 'kind', defaultValue: 'x' }, { fieldId: 'cost', defaultValue: 1.5 }]), {});
});
test('designer problems explain order, missing values and invalid defaults in Chinese', () => {
  const items = layoutItems(repair, [
    { fieldId: 'part', visibleWhen: { fieldId: 'kind', operator: 'equals', value: 'b' } },
    { fieldId: 'kind' },
    { fieldId: 'cost', visibleWhen: { fieldId: 'kind', operator: 'equals', value: '' }, defaultValue: 'abc' },
    { title: ' ', width: 2 },
  ]);
  assert.deepEqual(layoutProblems(repair, items).map(p => `${p.index}:${p.message}`), [
    '0:條件欄位「類型」必須排在這個項目前面', '2:請填寫條件的值', '2:預設值必須是數字', '3:群組名稱不能空白',
  ]);
  assert.equal(conditionText(repair, saved[1].visibleWhen), '類型 等於「B」');
  assert.equal(conditionText(repair, saved[3].visibleWhen), '零件 有填');
});
