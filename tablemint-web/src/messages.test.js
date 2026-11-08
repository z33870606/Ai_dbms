import test from 'node:test';
import assert from 'node:assert/strict';
import { referencedMessage } from './api.js';
import { fieldTypeLabel, fieldTypeNames } from './fieldTypes.js';
import { missingLinkLabel } from './history.js';

test('blocked delete says which table still links to it, in one short sentence', () => {
  assert.equal(referencedMessage({ referencingTableName: '維修項目', referencingFieldLabel: '所屬工單', referencingCount: 2 }), '「維修項目」有 2 筆連到它，無法刪除。');
  assert.equal(referencedMessage({ referencingTableName: '訂單' }), '「訂單」有資料連到它，無法刪除。');
});

test('field types use plain Chinese names and rollups say what they count', () => {
  assert.ok(Object.values(fieldTypeNames).every(name => !/[A-Za-z]/.test(name)));
  assert.equal(fieldTypeLabel({ type: 'lookup' }), '自動帶入');
  assert.equal(fieldTypeLabel({ type: 'link' }), '連結其他資料表');
  assert.equal(fieldTypeLabel({ type: 'formula', expression: '[a]*2' }), '公式');
  assert.equal(fieldTypeLabel({ type: 'formula', rollupLinkFieldId: 'l', rollupSourceFieldId: 's' }), '加總明細');
  assert.equal(fieldTypeLabel({ type: 'formula', rollupLinkFieldId: 'l', rollupSourceFieldId: 'l' }), '明細筆數');
});

test('links to deleted records are labelled instead of showing a bare id', () => {
  assert.equal(missingLinkLabel('4586a3ba-1111-2222'), '（已刪除的資料 #4586a3ba）');
});
