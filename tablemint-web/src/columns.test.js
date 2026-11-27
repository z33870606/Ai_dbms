import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { collapsibleLinkIds, hideCollapsedLookups, toggleCollapsedLink, visibleFieldKeys } from './columns.js';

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

  it('always adds later formula fields but leaves lookups out until the user picks them', () => {
    const many = Array.from({ length: 15 }, (_, index) => ({ fieldKey: `field_${index}`, isActive: true, type: 'text' }));
    many.splice(3, 0, { fieldKey: 'hidden', isActive: false, type: 'text' });
    many.push({ fieldKey: 'phone', isActive: true, type: 'lookup' });
    many.push({ fieldKey: 'old_total', isActive: false, type: 'formula' });
    many.push({ fieldKey: 'note', isActive: true, type: 'text' });
    many.push({ fieldKey: 'total', isActive: true, type: 'formula' });
    assert.deepEqual(
      visibleFieldKeys(many, null),
      [...Array.from({ length: 12 }, (_, index) => `field_${index}`), 'total'],
    );
  });

  it('keeps the user choice even when it hides computed fields', () => {
    const withTotal = [...fields, { fieldKey: 'total', isActive: true, type: 'formula' }];
    assert.deepEqual(visibleFieldKeys(withTotal, ['order_no']), ['order_no']);
  });

  it('keeps a saved subset and drops keys that are no longer active', () => {
    assert.deepEqual(visibleFieldKeys(fields, ['customer_id', 'note', 'missing']), ['customer_id']);
  });

});

describe('collapsing a link hides its lookup columns', () => {
  const fields = [
    { id: 'no', fieldKey: 'no', type: 'text' },
    { id: 'cust', fieldKey: 'cust', type: 'link' },
    { id: 'name', fieldKey: 'name', type: 'lookup', lookupSourceFieldId: 'cust' },
    { id: 'phone', fieldKey: 'phone', type: 'lookup', lookupSourceFieldId: 'cust' },
    { id: 'prod', fieldKey: 'prod', type: 'link' },
    { id: 'total', fieldKey: 'total', type: 'formula' },
  ];
  it('offers the toggle only on links that have shown lookups', () => {
    assert.deepEqual(collapsibleLinkIds(fields), ['cust']);
    assert.deepEqual(collapsibleLinkIds(fields.filter(f => f.type !== 'lookup')), []);
    // 帶入欄的連結欄沒有顯示時，不提供收放。
    assert.deepEqual(collapsibleLinkIds(fields.filter(f => f.id !== 'cust')), []);
  });
  it('hides only lookups of collapsed links and keeps order', () => {
    assert.deepEqual(hideCollapsedLookups(fields, []).map(f => f.id), fields.map(f => f.id));
    assert.deepEqual(hideCollapsedLookups(fields, ['cust']).map(f => f.id), ['no', 'cust', 'prod', 'total']);
  });
  it('toggles a link in and out of the collapsed list', () => {
    assert.deepEqual(toggleCollapsedLink([], 'cust'), ['cust']);
    assert.deepEqual(toggleCollapsedLink(['cust'], 'cust'), []);
  });

});

describe('name column and field order', async () => {
  const { moveIdBefore, pinNameField } = await import('./columns.js');
  const name = { id: 'name' }, qty = { id: 'qty' }, note = { id: 'note' };
  it('always shows the name column first, even when it was hidden', () => {
    assert.deepEqual(pinNameField([qty, name, note], name).map(f => f.id), ['name', 'qty', 'note']);
    assert.deepEqual(pinNameField([qty, note], name).map(f => f.id), ['name', 'qty', 'note']);
    assert.deepEqual(pinNameField([qty], null).map(f => f.id), ['qty']);
  });
  it('moves a field before another one', () => {
    assert.deepEqual(moveIdBefore(['a', 'b', 'c'], 'c', 'a'), ['c', 'a', 'b']);
    assert.deepEqual(moveIdBefore(['a', 'b', 'c'], 'a', 'c'), ['b', 'a', 'c']);
    assert.deepEqual(moveIdBefore(['a', 'b'], 'a', 'missing'), ['b', 'a']);
    assert.deepEqual(moveIdBefore(['a', 'b'], 'x', 'a'), ['a', 'b']);
  });
});
