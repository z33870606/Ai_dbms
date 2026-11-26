import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { newOptionValue, rulesDraft, rulesPayload, rulesProblem } from './fieldRules.js';

describe('field rules', () => {
  it('sends limits as a whole so blanks clear them', () => {
    const field = { type: 'text', required: false, minLength: 2, maxLength: 10, textFormat: 'plain' };
    const draft = { ...rulesDraft(field), maxLength: '', format: 'email', required: true };
    assert.deepEqual(rulesPayload(field, draft), { required: true, minLength: 2, maxLength: null, format: 'email', replaceLimits: true });
  });

  it('catches wrong limits and options before saving', () => {
    assert.equal(rulesProblem({ type: 'number' }, { min: '10', max: '1' }), '下限不能大於上限');
    assert.equal(rulesProblem({ type: 'text' }, { minLength: '1.5', maxLength: '' }), '字數要是 0 以上的整數');
    assert.equal(rulesProblem({ type: 'singleSelect' }, { options: [{ label: 'A', isActive: false }] }), '至少要留一個可選的選項');
    assert.equal(rulesProblem({ type: 'singleSelect' }, { options: [{ label: 'A', isActive: true }, { label: 'A ', isActive: true }] }), '選項名稱重複');
    assert.equal(rulesProblem({ type: 'number' }, { min: '', max: '5' }), '');
  });

  it('gives new options a value that never collides', () => {
    assert.equal(newOptionValue('Done', [{ value: 'open' }]), 'done');
    assert.equal(newOptionValue('完成', [{ value: 'option_2' }]), 'option_3');
    assert.equal(newOptionValue('open', [{ value: 'open' }]), 'option_2');
  });
});
