import test from 'node:test';
import assert from 'node:assert/strict';
import { layoutItems, layoutPayload, moveLayout } from './formLayout.js';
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
