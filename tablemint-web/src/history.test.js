import test from 'node:test';
import assert from 'node:assert/strict';
import { isSystemEntry, actorName, approvalActor, describeChanges, formatValue, linkIds, restoreFailure, timeline } from './history.js';

const table = {
  fields: [
    { fieldKey: 'customer', label: '客戶', type: 'link', linkedTableId: 'c1' },
    { fieldKey: 'qty', label: '數量', type: 'number' },
    { fieldKey: 'status', label: '狀態', type: 'singleSelect', options: [{ value: 'open', label: '處理中' }] },
    { fieldKey: 'subtotal', label: '小計', type: 'formula' },
  ],
};

test('formats select labels, link names, blanks and unknown links', () => {
    assert.equal(formatValue(table.fields[2], 'open'), '處理中');
    assert.equal(formatValue(table.fields[0], 'abc', { 'customer:abc': '甲公司' }), '甲公司');
    assert.equal(formatValue(table.fields[0], '1234567890'), '#12345678');
    assert.equal(formatValue(table.fields[1], null), '（空白）');
    assert.equal(formatValue(undefined, 5), '5');
  });

test('orders changes by field position and marks removed and computed fields', () => {
    const rows = describeChanges({ changes: [
      { field: 'gone', before: 'x', after: null },
      { field: 'subtotal', before: 1, after: 2 },
      { field: 'qty', before: null, after: 3 },
    ] }, table);
    assert.deepEqual(rows.map(row => row.label), ['數量', '小計', '（已刪除的欄位）']);
    assert.deepEqual([rows[0].before, rows[0].after, rows[0].added], ['（空白）', '3', true]);
    assert.equal(rows[1].computed, true);
  });

test('merges approval events into the timeline newest first', () => {
    const merged = timeline(
      [{ at: '2026-11-06T01:00:00Z', kind: 'created' }, { at: '2026-11-06T03:00:00Z', kind: 'updated' }],
      [{ state: 'pending', at: '2026-11-06T02:00:00Z' }, { state: 'draft', at: '2026-11-06T04:00:00Z' }]);
    assert.deepEqual(merged.map(item => item.type), ['change', 'approval', 'change']);
  });

test('names actors and collects link ids per link field', () => {
    assert.equal(actorName({ actorName: '小王', actorId: 'u1' }), '小王');
    assert.equal(actorName({ actorId: 'u1' }), 'u1');
    assert.equal(actorName({}), '本機使用者');
  assert.equal(approvalActor({ actor: 'local-demo-admin' }), '本機使用者');
  assert.equal(approvalActor({ actor: 'sub-1' }), 'sub-1');
    const items = [{ values: key => key === 'customer' ? ['a', 'b', null] : [] }, { values: key => key === 'customer' ? ['a'] : [] }];
    assert.deepEqual(linkIds(table, items), [{ field: table.fields[0], ids: ['a', 'b'] }]);
  });

test('explains restore failures in plain language', () => {
    const missing = { status: 422, body: { code: 'record_validation_failed', errors: [{ fieldKey: 'customer', code: 'link_target_not_found', message: 'x' }] } };
    assert.equal(restoreFailure(missing, table, id => id === 'c1' ? '客戶名單' : ''), '無法還原：連到的「客戶」已刪除，請先到「客戶名單」回收區還原');
    assert.ok(restoreFailure({ status: 422, body: { errors: [{ fieldKey: 'qty', code: 'required' }] } }, table).includes('「數量」現在是必填'));
    assert.ok(restoreFailure({ status: 409, body: { code: 'record_not_deleted' } }).includes('已經被還原'));
    assert.ok(restoreFailure({ status: 409, body: { code: 'approval_parent_locked' } }).includes('送審或已核准'));
    assert.ok(restoreFailure({ status: 403 }).includes('權限'));
    assert.equal(restoreFailure({ message: '網路中斷' }), '網路中斷');
  });

test('system recalculations are separated from changes people made', () => {
  const change = (kind, source) => ({ type: 'change', entry: { kind, source } });
  assert.equal(isSystemEntry(change('updated', 'formula')), true);
  assert.equal(isSystemEntry(change('updated', 'schema')), true);
  assert.equal(isSystemEntry(change('updated', 'manual')), false);
  assert.equal(isSystemEntry(change('updated', 'automation')), false);
  assert.equal(isSystemEntry(change('created', 'template')), false);
  assert.equal(isSystemEntry({ type: 'approval', entry: {} }), false);
});
