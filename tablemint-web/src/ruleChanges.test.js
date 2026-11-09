import { test } from 'node:test';
import assert from 'node:assert/strict';
import { ruleFilledChanges, ruleFilledText } from './ruleChanges.js';

const fields = [
  { id: '1', fieldKey: 'no', label: '工單編號', type: 'text', isActive: true },
  { id: '2', fieldKey: 'tech', label: '負責技師', type: 'singleSelect', isActive: true, options: [{ value: 'w', label: '王師傅' }] },
  { id: '3', fieldKey: 'fee', label: '費用', type: 'formula', isActive: true },
  { id: '4', fieldKey: 'note', label: '備註', type: 'text', isActive: true },
  { id: '5', fieldKey: 'customer', label: '客戶', type: 'link', isActive: true },
];

test('only fields the user did not send and that changed count as rule-filled', () => {
  const changes = ruleFilledChanges(fields, { no: 'WO-1' }, null, { no: 'WO-1', tech: 'w', fee: 100 });
  assert.deepEqual(changes.map(c => c.field.label), ['負責技師']);
  assert.equal(ruleFilledText(changes), '規則填入：負責技師＝王師傅');
});

test('a rule overriding what the user typed is reported too', () => {
  const changes = ruleFilledChanges(fields, { no: 'WO-1', note: '原值' }, null, { no: 'WO-1', note: '已標記' });
  assert.equal(ruleFilledText(changes), '規則填入：備註＝已標記');
});

test('updates compare with the saved row before; cleared and link values read naturally', () => {
  const before = { no: 'WO-1', note: '舊', customer: null };
  const changes = ruleFilledChanges(fields, { no: 'WO-2' }, before, { no: 'WO-2', note: null, customer: 'c1' });
  assert.equal(ruleFilledText(changes), '規則填入：清空「備註」、「客戶」');
  assert.equal(ruleFilledText(ruleFilledChanges(fields, { no: 'WO-1' }, before, before)), '');
});
