import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { listWorkspaceTables, subtableColumns, subtableHeading, subtableTitle, subtablesOf } from './subtables.js';

const orders = { id: 'orders', name: '訂單', fields: [] };
const lineLink = {
  id: 'link-order',
  fieldKey: 'order',
  label: '訂單',
  type: 'link',
  isActive: true,
  linkedTableId: 'orders',
};
const lines = {
  id: 'lines',
  name: '訂單明細',
  fields: [
    lineLink,
    { id: 'product', fieldKey: 'product', label: '商品', type: 'link', isActive: true, linkedTableId: 'products' },
    { id: 'qty', fieldKey: 'qty', label: '數量', type: 'number', isActive: true },
    { id: 'old', fieldKey: 'old_order', label: '舊訂單', type: 'link', isActive: false, linkedTableId: 'orders' },
  ],
};

describe('subtablesOf', () => {
  it('uses an active link that points at the current table', () => {
    const found = subtablesOf(orders, [orders, lines, { id: 'products', name: '商品', fields: [] }]);
    assert.equal(found.length, 1);
    assert.equal(found[0].table.id, 'lines');
    assert.equal(found[0].linkField.fieldKey, 'order');
  });

  it('does not treat a table as its own child', () => {
    const self = {
      id: 'orders',
      name: '訂單',
      fields: [{ id: 'self', fieldKey: 'parent', type: 'link', isActive: true, linkedTableId: 'orders' }],
    };
    assert.deepEqual(subtablesOf(self, [self]), []);
  });

  it('ignores a link that points at a different table', () => {
    const customers = { id: 'customers', name: '客戶', fields: [] };
    assert.deepEqual(subtablesOf(customers, [customers, lines]), []);
  });

  it('keeps each parent link when one child table has two', () => {
    const second = { ...lineLink, id: 'link-order-2', fieldKey: 'source_order', label: '來源訂單' };
    const child = { ...lines, fields: [...lines.fields, second] };
    const found = subtablesOf(orders, [child]);
    assert.deepEqual(found.map(item => item.linkField.fieldKey), ['order', 'source_order']);
    assert.equal(subtableHeading(found[0], found), '訂單明細（訂單）');
    assert.equal(subtableHeading(found[0], [found[0]]), '訂單明細');
  });

  it('lists details first and titles plain links as things that link here', () => {
    const detail = { id: 'items', name: '聯絡人', fields: [{ id: 'l1', fieldKey: 'supplier', type: 'link', isActive: true, linkedTableId: 'suppliers', isDetail: true }] };
    const reference = { id: 'products', name: '商品目錄', fields: [{ id: 'l2', fieldKey: 'supplier', type: 'link', isActive: true, linkedTableId: 'suppliers' }] };
    const found = subtablesOf({ id: 'suppliers' }, [reference, detail]);
    assert.deepEqual(found.map(item => item.table.name), ['聯絡人', '商品目錄']);
    assert.equal(subtableTitle(found[0], found), '聯絡人');
    assert.equal(subtableTitle(found[1], found), '連到這筆的商品目錄');
  });

  it('hides the parent link and lookups that read it', () => {
    const parentLink = { id: 'order-link', fieldKey: 'order_id', type: 'link', isActive: true };
    const columns = subtableColumns({
      fields: [
        parentLink,
        { id: 'customer-name', fieldKey: 'customer_name', type: 'lookup', isActive: true, lookupSourceFieldId: 'order-link' },
        { id: 'product', fieldKey: 'product_id', type: 'link', isActive: true, linkedTableId: 'products' },
        { id: 'product-name', fieldKey: 'product_name', type: 'lookup', isActive: true, lookupSourceFieldId: 'product' },
        { id: 'qty', fieldKey: 'quantity', type: 'number', isActive: true },
        { id: 'old', fieldKey: 'note', type: 'text', isActive: false },
      ],
    }, parentLink);
    assert.deepEqual(columns.map(field => field.fieldKey), ['product_id', 'product_name', 'quantity']);
  });

  it('sorts child tables by name and prefers the cache over the list', () => {
    const alpha = { id: 'a', name: 'A 出貨', fields: [{ ...lineLink, id: 'a-link' }] };
    const beta = { id: 'b', name: 'B 舊名', fields: [{ ...lineLink, id: 'b-link' }] };
    const cached = { ...beta, name: 'B 包裝明細' };
    const tables = listWorkspaceTables([beta, alpha], { b: cached });
    assert.deepEqual(
      subtablesOf(orders, tables).map(item => item.table.name),
      ['A 出貨', 'B 包裝明細'],
    );
  });
});
