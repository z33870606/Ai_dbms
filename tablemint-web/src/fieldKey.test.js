import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { allocateFieldKey, isFieldKey } from './fieldKey.js';

describe('allocateFieldKey', () => {
  it('prefixes a letter so a digit-leading id is still a valid key', () => {
    const key = allocateFieldKey([], () => '8f1c2d3e-4a5b-6789-abcd-ef0123456789');
    assert.equal(key, 'f8f1c2d3e4a5b6789abcdef0123456789');
    assert.equal(isFieldKey(key), true);
  });

  it('skips keys already used on the same table', () => {
    const ids = [
      '8f1c2d3e-4a5b-6789-abcd-ef0123456789',
      'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee',
    ];
    let index = 0;
    const taken = ['f8f1c2d3e4a5b6789abcdef0123456789'];
    const key = allocateFieldKey(taken, () => ids[index++]);
    assert.equal(key, 'faaaaaaaabbbbccccddddeeeeeeeeeeee');
    assert.equal(taken.includes(key), false);
  });

  it('rejects a raw guid that starts with a digit', () => {
    assert.equal(isFieldKey('8f1c2d3e4a5b6789abcdef0123456789'), false);
  });
});
