import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { toggleVisibleField, visibleFieldKeys } from './columns.js';

const fields = [
  { fieldKey: 'order_no', isActive: true },
  { fieldKey: 'customer_id', isActive: true },
  { fieldKey: 'note', isActive: false },
];

describe('visibleFieldKeys', () => {
  it('shows every active field until the user chooses when there are eight or fewer', () => {
    assert.deepEqual(visibleFieldKeys(fields, null), ['order_no', 'customer_id']);
  });

  it('shows the first eight active fields until the user chooses', () => {
    const many = Array.from({ length: 9 }, (_, index) => ({
      fieldKey: `field_${index + 1}`,
      isActive: true,
    }));
    assert.deepEqual(
      visibleFieldKeys(many, null),
      many.slice(0, 8).map(field => field.fieldKey),
    );
  });

  it('shows the first eight active fields when nothing is stored', () => {
    const many = Array.from({ length: 10 }, (_, index) => ({
      fieldKey: `field_${index}`,
      isActive: true,
    }));
    assert.deepEqual(
      visibleFieldKeys(many, null),
      many.slice(0, 8).map(field => field.fieldKey),
    );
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
