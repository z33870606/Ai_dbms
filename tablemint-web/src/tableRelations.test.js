import assert from 'node:assert/strict';
import test from 'node:test';
import { childTablesOf, parentTableOf, relationText, tableTree } from './tableRelations.js';

const link = (id, target, isDetail = false, label = 'x') => ({ id, label, type: 'link', linkedTableId: target, isDetail, isActive: true });
const customers = { id: 'c', name: '客戶名單', fields: [] };
const orders = { id: 'o', name: '訂單主檔', fields: [link('o1', 'c', false, '客戶名單'), { id: 'o2', label: '客戶名單的電話', type: 'lookup', lookupSourceFieldId: 'o1', isActive: true }] };
const lines = { id: 'l', name: '訂單明細', fields: [link('l1', 'o', true, '所屬訂單主檔'), link('l2', 'p')] };
const products = { id: 'p', name: '商品目錄', fields: [] };

test('子表格排在上層正下方並縮排，其餘維持原順序', () => {
  const tree = tableTree([lines, products, customers, orders]);
  assert.deepEqual(tree.map(item => [item.table.name, item.depth]), [
    ['商品目錄', 0], ['客戶名單', 0], ['訂單主檔', 0], ['訂單明細', 1],
  ]);
});

test('上層不存在或成環時當作最上層，不會遺漏或無限迴圈', () => {
  const orphan = { id: 'x', name: '孤兒', fields: [link('x1', 'gone', true)] };
  const a = { id: 'a', name: 'A', fields: [link('a1', 'b', true)] };
  const b = { id: 'b', name: 'B', fields: [link('b1', 'a', true)] };
  const tree = tableTree([orphan, a, b]);
  assert.deepEqual(tree.map(item => [item.table.name, item.depth]), [['孤兒', 0], ['A', 0], ['B', 0]]);
});

test('多層子表格依層級縮排', () => {
  const sub = { id: 's', name: '明細備註', fields: [link('s1', 'l', true)] };
  const tree = tableTree([sub, lines, orders]);
  assert.deepEqual(tree.map(item => [item.table.name, item.depth]), [['訂單主檔', 0], ['訂單明細', 1], ['明細備註', 2]]);
});

test('找上層與子表格；一般連結不算子表格', () => {
  const all = [customers, orders, lines, products];
  assert.equal(parentTableOf(lines, all)?.name, '訂單主檔');
  assert.equal(parentTableOf(orders, all), null);
  assert.deepEqual(childTablesOf(orders, all).map(table => table.name), ['訂單明細']);
  assert.deepEqual(childTablesOf(customers, all), []);
});

test('欄位清單寫出關係對象', () => {
  const all = [customers, orders, lines, products];
  assert.equal(relationText(orders.fields[0], orders, all), '連到「客戶名單」');
  assert.equal(relationText(orders.fields[1], orders, all), '從「客戶名單」帶入');
  assert.equal(relationText(lines.fields[0], lines, all), '上層「訂單主檔」');
  assert.equal(relationText({ type: 'text' }, orders, all), null);
  assert.equal(relationText(link('z', 'gone'), orders, all), '連到「已刪除的資料表」');
});
