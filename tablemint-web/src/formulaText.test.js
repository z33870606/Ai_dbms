import assert from 'node:assert/strict';
import test from 'node:test';
import { friendlyFormulaError, insertAt, toDisplay, toStored, usableFields } from './formulaText.js';

const fields = [
  { id: '1', fieldKey: 'fa1', label: '數量', type: 'number', isActive: true },
  { id: '2', fieldKey: 'fb2', label: '單價', type: 'number', isActive: true },
  { id: '3', fieldKey: 'fc3', label: '備註', type: 'text', isActive: true },
  { id: '4', fieldKey: 'fd4', label: '小計', type: 'formula', isActive: true },
];

test('toStored replaces labels with keys and reports unknown labels', () => {
  assert.deepEqual(toStored('IF([數量] > 10, [數量] * [單價] * 0.9, 0)', fields), {
    stored: 'IF({fa1} > 10, {fa1} * {fb2} * 0.9, 0)',
    unknown: [],
  });
  assert.deepEqual(toStored('[數量] * [折扣]', fields).unknown, ['折扣']);
});

test('toDisplay turns keys back into labels', () => {
  assert.equal(toDisplay('{fa1} * {fb2} + {gone}', fields), '[數量] * [單價] + [已刪除的欄位]');
});

test('usableFields keeps numeric inputs and excludes the field being edited', () => {
  assert.deepEqual(usableFields(fields, '4').map(field => field.label), ['數量', '單價']);
});

test('insertAt adds a space when needed and moves the caret after the snippet', () => {
  assert.deepEqual(insertAt('[數量]', 4, 4, '*'), { value: '[數量] *', caret: 6 });
  assert.deepEqual(insertAt('IF(', 3, 3, '[數量]'), { value: 'IF([數量]', caret: 7 });
});

test('friendlyFormulaError translates server messages', () => {
  assert.equal(friendlyFormulaError('IF needs three parts: IF(condition, then, else).'), 'IF 要寫成 IF(條件, 成立時, 不成立時)');
});
