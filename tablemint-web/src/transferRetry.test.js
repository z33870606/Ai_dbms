import test from 'node:test';
import assert from 'node:assert/strict';
import { createTransferRetry } from './transferRetry.js';

test('ambiguous response retries the original snapshot and operation id', () => {
  const retry = createTransferRetry();
  const input = { name: 'Original', rows: [['001']] };
  const sent = retry.prepare(input);
  input.rows[0][0] = 'edited';
  assert.equal(retry.failure(new Error('Network lost')), true);
  assert.deepEqual(retry.prepare(input), sent);
  assert.equal(retry.body.rows[0][0], '001');
  assert.equal(retry.failure({ status: 403 }), true);
  assert.equal(retry.body.operationId, sent.operationId);
  retry.success();
  assert.equal(retry.body, null);
});

test('known validation rejection allows correction; receipt conflicts keep the attempt', () => {
  const retry = createTransferRetry();
  const first = retry.prepare({ name: 'Before' });
  assert.equal(retry.failure({ status: 422 }), false);
  const corrected = retry.prepare({ name: 'After' });
  assert.notEqual(corrected.operationId, first.operationId);
  assert.equal(retry.failure({ status: 409, body: { code: 'transfer_result_removed' } }), true);
  assert.equal(retry.body.operationId, corrected.operationId);
});
