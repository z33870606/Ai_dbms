import test from 'node:test';
import assert from 'node:assert/strict';
import { operators, queryDefinition, matchesFormat } from './viewQuery.js';
test('conditional formatting compares real numbers and excludes null', () => {
  const field = { id: 'a' }, formats = [{ fieldId: 'a', operator: 'lt', threshold: 10 }];
  assert.ok(matchesFormat(field, 9, formats));
  assert.ok(!matchesFormat(field, null, formats));
  assert.ok(!matchesFormat(field, 10, formats));
});
test('view filters preserve numeric types and reject empty numbers', () => {
  const fields = [{ id: 'n', type: 'number' }];
  assert.equal(queryDefinition([{ fieldId: 'n', operator: 'gt', value: '10' }], [], ['n'], fields).filters[0].value, 10);
  assert.throws(() => queryDefinition([{ fieldId: 'n', operator: 'eq', value: '' }], [], ['n'], fields));
  assert.deepEqual(queryDefinition([{ fieldId: 'n', operator: 'empty', value: 'stale' }], [], ['n'], fields).filters, [{ fieldId: 'n', operator: 'empty' }]);
  assert.ok(!operators({ type: 'singleSelect' }).includes('gt'));
});
