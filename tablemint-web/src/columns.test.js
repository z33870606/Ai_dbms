import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { toggleVisibleField, visibleFieldKeys } from './columns.js';

const fields = [
  { fieldKey: 'order_no', isActive: true },
  { fieldKey: 'customer_id', isActive: true },
  { fieldKey: 'note', isActive: false },
];

describe('visibleFieldKeys', () => {
  it('shows every active field until the user chooses when there are twelve or fewer', () => {
    assert.deepEqual(visibleFieldKeys(fields, null), ['order_no', 'customer_id']);
    const twelve = Array.from({ length: 12 }, (_, index) => ({ fieldKey: `field_${index}`, isActive: true }));
    assert.deepEqual(visibleFieldKeys(twelve, null), twelve.map(field => field.fieldKey));
  });

  it('shows the first twelve active fields when nothing is stored', () => {
    const many = Array.from({ length: 40 }, (_, index) => ({ fieldKey: `field_${index}`, isActive: true, type: 'text' }));
    assert.deepEqual(visibleFieldKeys(many, null), many.slice(0, 12).map(field => field.fieldKey));
  });

  it('always adds later lookup and formula fields in field order, skipping inactive ones', () => {
    const many = Array.from({ length: 15 }, (_, index) => ({ fieldKey: `field_${index}`, isActive: true, type: 'text' }));
    many.splice(3, 0, { fieldKey: 'hidden', isActive: false, type: 'text' });
    many.push({ fieldKey: 'phone', isActive: true, type: 'lookup' });
    many.push({ fieldKey: 'old_total', isActive: false, type: 'formula' });
    many.push({ fieldKey: 'note', isActive: true, type: 'text' });
    many.push({ fieldKey: 'total', isActive: true, type: 'formula' });
    assert.deepEqual(
      visibleFieldKeys(many, null),
      [...Array.from({ length: 12 }, (_, index) => `field_${index}`), 'phone', 'total'],
    );
  });

  it('keeps the user choice even when it hides computed fields', () => {
    const withTotal = [...fields, { fieldKey: 'total', isActive: true, type: 'formula' }];
    assert.deepEqual(visibleFieldKeys(withTotal, ['order_no']), ['order_no']);
  });

  it('keeps a saved subset and drops keys that are no longer active', () => {
    assert.deepEqual(visibleFieldKeys(fields, ['customer_id', 'note', 'missing']), ['customer_id']);
  });

  it('refuses to hide the last visible field', () => {
    const once = toggleVisibleField(fields, ['order_no', 'customer_id'], 'order_no');
    assert.equal(once.rejected, false);
    assert.deepEqual(once.keys, ['customer_id']);
    const last = toggleVisibleField(fields, once.keys, 'customer_id');
    assert.equal(last.rejected, true);
    assert.deepEqual(last.keys, ['customer_id']);
  });
});
