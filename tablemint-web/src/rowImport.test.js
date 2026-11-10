import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { autoMatch, errorLines, importableFields } from './rowImport.js';

const table = { fields: [
  { id: 'a', label: '品名', type: 'text', isActive: true },
  { id: 'b', label: '數量', type: 'number', isActive: true },
  { id: 'c', label: '小計', type: 'formula', isActive: true },
  { id: 'd', label: '舊欄', type: 'text', isActive: false },
] };

describe('row import helpers', () => {
  it('only offers writable active fields', () => {
    assert.deepEqual(importableFields(table).map(f => f.id), ['a', 'b']);
  });

  it('matches columns by name once each', () => {
    assert.deepEqual(autoMatch([' 品名 ', '數量', '數量', '備註'], importableFields(table)), ['a', 'b', null, null]);
  });

  it('writes errors with the Excel row number', () => {
    assert.deepEqual(errorLines([
      { index: 1, errors: [{ fieldLabel: '數量', code: 'invalid_type', message: '很多' }] },
      { index: 3, errors: [{ fieldLabel: '品名', code: 'required', message: 'x is required.' }] },
    ]), ['第 3 列「數量」：不是數字（很多）', '第 5 列「品名」：必填，現在是空的']);
  });
});
