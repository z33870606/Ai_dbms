import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { previewFormulas } from './formula.js';

const fields = [
  { fieldKey: 'quantity', type: 'number' },
  { fieldKey: 'unit_price', type: 'lookup' },
  { fieldKey: 'subtotal', type: 'formula', expression: '{quantity} * {unit_price}' },
];

describe('previewFormulas', () => {
  it('multiplies quantity by the looked-up unit price', () => {
    const preview = previewFormulas(
      fields,
      { quantity: '2' },
      { unit_price: '199' },
    );
    assert.equal(preview.subtotal, 398);
  });

  it('leaves the result empty when an input is missing', () => {
    const preview = previewFormulas(fields, { quantity: '2' }, {});
    assert.equal(preview.subtotal, null);
  });
});
