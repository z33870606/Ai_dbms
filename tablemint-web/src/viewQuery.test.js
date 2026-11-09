import test from 'node:test';
import assert from 'node:assert/strict';
import { operators, matchesFormat, readyDefinition } from './viewQuery.js';
test('conditional formatting compares real numbers and excludes null', () => {
  const field = { id: 'a' }, formats = [{ fieldId: 'a', operator: 'lt', threshold: 10 }];
  assert.ok(matchesFormat(field, 9, formats));
  assert.ok(!matchesFormat(field, null, formats));
  assert.ok(!matchesFormat(field, 10, formats));
});
test('single select has no ordering operators', () => {
  assert.ok(!operators({ type: 'singleSelect' }).includes('gt'));
});

test('即時套用略過還沒填好的條件，不擋其他條件', () => {
  const fields = [
    { id: 'n', type: 'number' }, { id: 't', type: 'text' }, { id: 'l', type: 'link' }, { id: 's', type: 'singleSelect' },
  ];
  const result = readyDefinition([
    { fieldId: 'n', operator: 'gt', value: '10' },
    { fieldId: 'n', operator: 'lt', value: 'abc' },
    { fieldId: 't', operator: 'contains', value: '' },
    { fieldId: 'l', operator: 'eq', value: 'rec-1' },
    { fieldId: 's', operator: 'empty', value: '' },
    { fieldId: 'gone', operator: 'eq', value: 'x' },
    { fieldId: 't', operator: 'gt', value: 'x' },
  ], [{ fieldId: 'n', direction: 'desc' }, { fieldId: 'gone', direction: 'asc' }], ['t', 'gone', 'n'], fields);
  assert.deepEqual(result.filters, [
    { fieldId: 'n', operator: 'gt', value: 10 },
    { fieldId: 'l', operator: 'eq', value: 'rec-1' },
    { fieldId: 's', operator: 'empty' },
  ]);
  assert.deepEqual(result.sorts, [{ fieldId: 'n', direction: 'desc' }]);
  assert.deepEqual(result.visibleFieldIds, ['t', 'n']);
});
