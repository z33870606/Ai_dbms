import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { defaultValueForPayload, numberModeOf } from './fieldDraft.js';

describe('numberModeOf', () => {
  it('keeps integer and treats anything else as decimal', () => {
    assert.equal(numberModeOf('integer'), 'integer');
    assert.equal(numberModeOf('decimal'), 'decimal');
    assert.equal(numberModeOf(''), 'decimal');
  });
});

describe('defaultValueForPayload', () => {
  it('rejects a blank default', () => {
    assert.equal(defaultValueForPayload({ type: 'text', defaultValue: '  ' }), undefined);
  });

  it('keeps text, dates, and option values as trimmed strings', () => {
    assert.equal(defaultValueForPayload({ type: 'text', defaultValue: ' 未命名 ' }), '未命名');
    assert.equal(defaultValueForPayload({ type: 'date', defaultValue: '2026-10-13' }), '2026-10-13');
    assert.equal(defaultValueForPayload({ type: 'singleSelect', defaultValue: 'open' }), 'open');
  });

  it('sends decimals as numbers and rejects a fractional integer', () => {
    assert.equal(defaultValueForPayload({ type: 'number', numberMode: 'decimal', defaultValue: '1.5' }), 1.5);
    assert.equal(defaultValueForPayload({ type: 'number', numberMode: 'integer', defaultValue: '2' }), 2);
    assert.equal(defaultValueForPayload({ type: 'number', numberMode: 'integer', defaultValue: '2.5' }), undefined);
  });
});
