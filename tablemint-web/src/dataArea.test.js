import test from 'node:test';
import assert from 'node:assert/strict';
import { cellText, dataDirectory, firstMainTable, neighbour, newestSort, summaryFields, toggleSummary } from './dataArea.js';

const link = (id, target, isDetail = false) => ({ id, fieldKey: id, type: 'link', linkedTableId: target, isDetail, isActive: true });
const text = (id, extra = {}) => ({ id, fieldKey: id, label: id, type: 'text', isActive: true, ...extra });
const suppliers = { id: 'sup', name: '供應商', fields: [text('s-name')] };
const products = { id: 'prod', name: '商品', fields: [text('p-name'), link('p-sup', 'sup')] };
const customers = { id: 'cus', name: '客戶', fields: [text('c-name')] };
const shipments = { id: 'ship', name: '出貨單', fields: [text('sh-no'), link('sh-cus', 'cus')] };
const lines = { id: 'line', name: '出貨明細', fields: [link('l-ship', 'ship', true), link('l-prod', 'prod')] };
const purchases = { id: 'po', name: '進貨單', fields: [text('po-no'), link('po-sup', 'sup')] };
const poLines = { id: 'pol', name: '進貨明細', fields: [link('pl-po', 'po', true), link('pl-prod', 'prod')] };

test('the directory nests detail tables under their main table and groups shared tables as basic data', () => {
  const groups = dataDirectory([suppliers, products, customers, shipments, lines, purchases, poLines]);
  const show = group => group.rows.map(row => `${'-'.repeat(row.depth)}${row.table.name}`);
  // 商品被出貨明細、進貨明細參照；供應商被商品、進貨單參照 → 基本資料。客戶只被出貨單參照 → 留在上面。
  assert.deepEqual(groups.map(group => group.label), ['', '基本資料']);
  assert.deepEqual(show(groups[0]), ['客戶', '出貨單', '-出貨明細', '進貨單', '-進貨明細']);
  assert.deepEqual(show(groups[1]), ['供應商', '商品']);
  // 參照自己、停用的連結不算；沒有表時沒有任何分組。
  assert.deepEqual(dataDirectory([]), []);
  // 一進資料區先開第一張有明細表的主表（出貨單），不是基本資料或沒有明細的客戶。
  assert.equal(firstMainTable([suppliers, products, customers, shipments, lines, purchases, poLines]).name, '出貨單');
  assert.equal(firstMainTable([]), null);
});

test('the list shows the chosen summary fields or picks the first link, required, date, status and number fields', () => {
  const table = { displayFieldId: 'no', fields: [
    { id: 'no', fieldKey: 'no', type: 'text', isActive: true, position: 0 },
    { id: 'memo', fieldKey: 'memo', type: 'text', isActive: true, position: 1 },
    { id: 'cus', fieldKey: 'cus', type: 'link', required: true, isActive: true, position: 2 },
    { id: 'date', fieldKey: 'date', type: 'date', isActive: true, position: 3 },
    { id: 'status', fieldKey: 'status', type: 'singleSelect', isActive: true, position: 4 },
    { id: 'qty', fieldKey: 'qty', type: 'number', required: true, isActive: true, position: 5 },
    { id: 'old', fieldKey: 'old', type: 'date', isActive: false, position: 6 },
  ] };
  assert.deepEqual(summaryFields(table).map(f => f.id), ['cus', 'date', 'status', 'qty']);
  assert.deepEqual(summaryFields({ ...table, summaryFieldIds: ['memo', 'no', 'old', 'qty'] }).map(f => f.id), ['memo', 'qty']);
  // 勾選：加在後面、再按一次拿掉；最多 8 個。
  assert.deepEqual(toggleSummary(table, 'memo'), ['cus', 'date', 'status', 'qty', 'memo']);
  assert.deepEqual(toggleSummary(table, 'status'), ['cus', 'date', 'qty']);
  const many = { ...table, fields: [...table.fields, ...'abcdefgh'.split('').map((id, i) => ({ id, fieldKey: id, type: 'text', isActive: true, position: 10 + i }))] };
  assert.equal(toggleSummary({ ...many, summaryFieldIds: 'abcdefgh'.split('') }, 'cus'), null);
  // 自動挑最多 7 個；清單頁預設依必填的日期欄新的在前，沒有日期欄就不排。
  const wide = { fields: ['n', 'a', 'b', 'c', 'd', 'e', 'f', 'g', 'h'].map((id, i) => ({ id, fieldKey: id, type: i ? 'number' : 'text', isActive: true, position: i })) };
  assert.equal(summaryFields(wide).length, 7);
  assert.deepEqual(newestSort(table), [{ fieldId: 'date', direction: 'desc' }]);
  assert.deepEqual(newestSort(wide), []);
});

test('list cells show option names, link names and fixed decimals', () => {
  const record = { data: { s: 'p', l: 'r1', f: 2.5, n: 0 }, lookups: { lk: '台北' } };
  assert.equal(cellText({ type: 'singleSelect', fieldKey: 's', options: [{ value: 'p', label: '待出貨' }] }, record), '待出貨');
  assert.equal(cellText({ type: 'link', fieldKey: 'l' }, record, { 'l:r1': '晨光' }), '晨光');
  assert.equal(cellText({ type: 'formula', fieldKey: 'f', decimals: 2 }, record), '2.50');
  assert.equal(cellText({ type: 'number', fieldKey: 'n' }, record), '0');
  assert.equal(cellText({ type: 'lookup', fieldKey: 'lk' }, record), '台北');
  assert.equal(neighbour(['a', 'b', 'c'], 'b', 1), 'c');
  assert.equal(neighbour(['a', 'b', 'c'], 'a', -1), '');
});
