import { test } from 'node:test';
import assert from 'node:assert/strict';
import { buildRelations, cardRows, describeRelation, layoutRelations, neighborIds } from './relationGraph.js';

const field = (id, type, extra = {}) => ({ id, fieldKey: id, label: id, type, isActive: true, ...extra });
const customers = { id: 'c', name: '客戶', fields: [field('c-name', 'text')] };
const orders = {
  id: 'o', name: '訂單', fields: [
    field('o-cust', 'link', { label: '客戶', linkedTableId: 'c' }),
    field('o-phone', 'lookup', { lookupSourceFieldId: 'o-cust' }),
    field('o-total', 'formula', { rollupLinkFieldId: 'i-order', rollupSourceFieldId: 'i-qty' }),
  ],
};
const items = { id: 'i', name: '訂單明細', fields: [field('i-order', 'link', { linkedTableId: 'o' }), field('i-qty', 'number')] };
const lonely = { id: 'l', name: '備忘', fields: [field('l-text', 'text')] };

test('buildRelations turns active links into edges with lookups and rollups', () => {
  const relations = buildRelations([customers, orders, items, lonely]);
  assert.equal(relations.edges.length, 2);
  const orderEdge = relations.edges.find(edge => edge.id === 'o-cust');
  assert.deepEqual([orderEdge.sourceId, orderEdge.targetId], ['o', 'c']);
  assert.deepEqual(orderEdge.lookups.map(item => item.id), ['o-phone']);
  const itemEdge = relations.edges.find(edge => edge.id === 'i-order');
  assert.deepEqual(itemEdge.rollups.map(item => item.id), ['o-total']);
  assert.deepEqual(relations.nodes.find(node => node.id === 'o').incoming.map(edge => edge.id), ['i-order']);
});

test('inactive links are ignored and missing targets are flagged', () => {
  const relations = buildRelations([
    { id: 'a', name: 'A', fields: [field('a1', 'link', { linkedTableId: 'gone' }), field('a2', 'link', { linkedTableId: 'b', isActive: false })] },
    { id: 'b', name: 'B', fields: [] },
  ]);
  assert.equal(relations.edges.length, 1);
  assert.equal(relations.edges[0].missingTarget, true);
});

test('layout places parents left of children and isolates unlinked tables', () => {
  const relations = buildRelations([items, lonely, orders, customers]);
  const layout = layoutRelations(relations);
  assert.ok(layout.cards.c.x < layout.cards.o.x);
  assert.ok(layout.cards.o.x < layout.cards.i.x);
  assert.deepEqual(layout.isolated, ['l']);
  assert.equal(layout.cards.l, undefined);
  assert.equal(layout.paths.length, 2);
  assert.ok(layout.paths.every(path => path.d.startsWith('M ')));
  assert.ok(layout.width > 0 && layout.height > 0);
});

test('rows list own links plus rollups that summarise incoming links', () => {
  const relations = buildRelations([customers, orders, items]);
  const rows = cardRows(relations.nodes.find(node => node.id === 'o'), relations);
  assert.deepEqual(rows.map(row => row.kind), ['link', 'rollup']);
});

test('cycles and self links do not recurse forever', () => {
  const relations = buildRelations([
    { id: 'a', name: 'A', fields: [field('ab', 'link', { linkedTableId: 'b' })] },
    { id: 'b', name: 'B', fields: [field('ba', 'link', { linkedTableId: 'a' })] },
    { id: 's', name: 'S', fields: [field('ss', 'link', { linkedTableId: 's' })] },
  ]);
  const layout = layoutRelations(relations);
  assert.equal(Object.keys(layout.cards).length, 3);
  assert.equal(layout.paths.length, 3);
  assert.deepEqual(layout.isolated, []);
});

test('separate groups stack vertically without overlapping', () => {
  const relations = buildRelations([
    customers, orders,
    { id: 'x', name: 'X', fields: [] },
    { id: 'y', name: 'Y', fields: [field('yx', 'link', { linkedTableId: 'x' })] },
  ]);
  const { cards } = layoutRelations(relations);
  const first = [cards.c, cards.o], second = [cards.x, cards.y];
  const firstBottom = Math.max(...first.map(card => card.y + card.h));
  const secondTop = Math.min(...second.map(card => card.y));
  assert.ok(firstBottom < secondTop || Math.max(...second.map(card => card.y + card.h)) < Math.min(...first.map(card => card.y)));
});

test('visible filter limits cards and drops edges to hidden tables', () => {
  const relations = buildRelations([customers, orders, items]);
  const visible = neighborIds(relations, 'c');
  assert.deepEqual([...visible].sort(), ['c', 'o']);
  const layout = layoutRelations(relations, visible);
  assert.deepEqual(Object.keys(layout.cards).sort(), ['c', 'o']);
  assert.equal(layout.paths.length, 1);
});

test('describeRelation explains one-to-many in plain words', () => {
  const relations = buildRelations([customers, orders]);
  const text = describeRelation(relations.edges[0], id => ({ c: '客戶', o: '訂單' })[id]);
  assert.match(text, /每筆「訂單」在「客戶」選一筆「客戶」/);
});

test('sub-tables hang under their parent card and read as sub-tables', () => {
  const parent = { id: 'p', name: '訂單', fields: [] };
  const child = { id: 'd', name: '訂單明細', fields: [field('dp', 'link', { linkedTableId: 'p', isDetail: true })] };
  const relations = buildRelations([parent, child]);
  const node = relations.nodes.find(item => item.id === 'p');
  assert.deepEqual(cardRows(node, relations).map(row => row.kind), ['child']);
  assert.deepEqual(relations.nodes.find(item => item.id === 'd').parentIds, ['p']);
  const text = describeRelation(relations.edges[0], id => ({ p: '訂單', d: '訂單明細' })[id]);
  assert.match(text, /「訂單明細」是「訂單」的子表格/);
});

test('sub-tables sit directly under their parent card in the same column', () => {
  const detailItems = { ...items, fields: [field('i-order', 'link', { linkedTableId: 'o', isDetail: true }), field('i-qty', 'number')] };
  const layout = layoutRelations(buildRelations([customers, orders, detailItems]));
  const parent = layout.cards.o, child = layout.cards.i;
  assert.equal(child.x, parent.x);
  assert.ok(child.y > parent.y + parent.h - 1);
  const path = layout.paths.find(item => item.edge.id === 'i-order');
  assert.match(path.d, /^M \d+ \d+ L /);
});
