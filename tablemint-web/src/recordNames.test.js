import assert from 'node:assert/strict';
import test from 'node:test';
import { recordLabel } from './recordNames.js';

const field = (id, type, position, extra = {}) => ({ id, fieldKey: id, label: id, type, position, isActive: true, ...extra });
const lines = { fields: [field('order', 'link', 0), field('product', 'link', 1), field('name', 'lookup', 2), field('price', 'lookup', 3), field('qty', 'number', 4)] };
const record = { id: '673f82d6-0000', data: { order: 'o1', product: 'p1', qty: 2 }, lookups: { name: '藍牙耳機', price: '2490' } };

test('a table with a text field uses it', () => {
  const customers = { fields: [field('name', 'text', 0)] };
  assert.equal(recordLabel(customers, { id: 'x', data: { name: '溫立誠' } }), '溫立誠');
});

test('without a text field the name comes from linked records, then text lookups', () => {
  const labels = { 'order:o1': 'ORD20260098', 'product:p1': '藍牙耳機' };
  assert.equal(recordLabel(lines, record, labels), 'ORD20260098 · 藍牙耳機');
  assert.equal(recordLabel(lines, record), '藍牙耳機');
});

test('only an id is left when nothing readable exists', () => {
  assert.equal(recordLabel({ fields: [field('qty', 'number', 0)] }, { id: '673f82d6-0000', data: { qty: 1 } }), '#673f82d6');
});
