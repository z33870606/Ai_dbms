import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { canDeleteRecord, keepSelected, toggleAllSelected, toggleSelected } from './recordSelection.js';

describe('record selection', () => {
  it('toggles one record', () => {
    assert.deepEqual(toggleSelected([], 'a'), ['a']);
    assert.deepEqual(toggleSelected(['a', 'b'], 'a'), ['b']);
  });
  it('selects the whole page, or clears it when it is already selected', () => {
    assert.deepEqual(toggleAllSelected(['a'], ['a', 'b']), ['a', 'b']);
    assert.deepEqual(toggleAllSelected(['a', 'b'], ['a', 'b']), []);
    assert.deepEqual(toggleAllSelected([], []), []);
  });
  it('keeps only records still on the page after reloading', () => {
    assert.deepEqual(keepSelected(['a', 'gone'], ['a', 'b']), ['a']);
  });
  it('does not allow deleting records in approval', () => {
    assert.equal(canDeleteRecord({ approval: { state: 'pending' } }), false);
    assert.equal(canDeleteRecord({ approval: { state: 'approved' } }), false);
    assert.equal(canDeleteRecord({ approval: { state: 'rejected' } }), true);
    assert.equal(canDeleteRecord({}), true);
  });
});
