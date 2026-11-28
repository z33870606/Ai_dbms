import test from 'node:test';
import assert from 'node:assert/strict';
import { actionTitle, buildChoices, canRemember, markEvidence, missing, openDecisions, sampleLabel } from './inbox.js';

const paper = {
  id: 'a2', kind: 'add_line', term: '白紙', quantity: 10, evidence: '明天送白紙 10 箱',
  item: { chosen: null, options: [{ id: 'A4' }, { id: 'B4' }] }, newOrder: { ref: 'n1', date: '2026-11-29' },
};
const amend = {
  id: 'a3', kind: 'set_qty', term: '原子筆', quantity: 5, delta: false, evidence: '原子筆改 5 盒',
  item: { chosen: 'PEN', options: [{ id: 'PEN' }] }, order: { chosen: null, options: [{ id: 'O1' }, { id: 'O2' }] },
};

test('titles say what each action does in work words', () => {
  assert.equal(actionTitle(paper), '新訂單：「白紙」 10');
  assert.equal(actionTitle(amend), '改數量：「原子筆」 改成 5');
  assert.equal(actionTitle({ ...amend, delta: true, quantity: -2 }), '改數量：「原子筆」 少 2');
  assert.equal(actionTitle({ kind: 'add_line', term: '資料夾', quantity: 5, note: '補送：上次 SH-1 少送', order: {} }), '補送 「資料夾」 5');
  assert.equal(actionTitle({ kind: 'cancel_order', term: '便利貼' }), '取消訂單（「便利貼」）');
});

test('counts what a person still has to decide, skipping skipped actions', () => {
  assert.deepEqual(missing(paper), ['品項']);
  assert.deepEqual(missing(paper, { item: 'A4' }), []);
  assert.deepEqual(missing(amend), ['訂單']);
  assert.deepEqual(missing(amend, { skip: true }), []);
  assert.deepEqual(missing({ ...paper, newOrder: { ref: 'n1', date: null } }, { item: 'A4' }), ['送貨日期']);
  const proposal = { party: { chosen: 'P' }, actions: [paper, amend, { id: 'a4', kind: 'ignore' }] };
  assert.equal(openDecisions(proposal, {}), 2);
  assert.equal(openDecisions(proposal, { a2: { item: 'B4' }, a3: { order: 'O1' } }), 0);
  assert.equal(openDecisions({ party: { chosen: null }, actions: [] }), 1);
  // 同一張新訂單沒寫日期：只算一次。
  const undated = { ref: 'n1', date: null };
  assert.equal(openDecisions({ party: { chosen: 'P' }, actions: [{ ...paper, newOrder: undated, item: { chosen: 'A4', options: [] } }, { ...paper, id: 'a5', newOrder: undated, item: { chosen: 'A4', options: [] } }] }), 1);
});

test('builds choices with only what was picked', () => {
  assert.deepEqual(buildChoices({ a2: { item: 'A4', remember: true }, a3: { order: '', skip: false }, a4: { skip: true } }),
    { actions: { a2: { item: 'A4', remember: true }, a4: { skip: true } } });
});

test('offers to remember only an ambiguous or changed item that no rule decided', () => {
  assert.equal(canRemember(paper, {}), false);
  assert.equal(canRemember(paper, { item: 'A4' }), true);
  assert.equal(canRemember(amend, {}), false);
  assert.equal(canRemember({ ...paper, item: { ...paper.item, chosen: 'A4', ruleId: 'r1' } }, {}), false);
});

test('marks the sentence each action is based on', () => {
  const text = '早\n明天送白紙 10 箱\n原子筆改 5 盒';
  const segments = markEvidence(text, [paper, amend]);
  assert.deepEqual(segments.filter(segment => segment.marks.length).map(segment => [segment.text, segment.marks]),
    [['明天送白紙 10 箱', [1]], ['原子筆改 5 盒', [2]]]);
  assert.equal(segments.map(segment => segment.text).join(''), text);
});

test('sample labels show who and the first real line', () => {
  assert.equal(sampleLabel({ source: 'LINE 群組：晨光設計工作室', text: '老闆早～\n明天再幫我們送白紙 10 箱' }), '晨光設計工作室・明天再幫我們送白紙');
});
