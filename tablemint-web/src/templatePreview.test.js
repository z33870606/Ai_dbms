import test from 'node:test';
import assert from 'node:assert/strict';
import { describeField, sampleCount, templateSummary } from './templatePreview.js';

test('fields read as plain Chinese descriptions', () => {
  assert.equal(describeField({ kind: 'text' }), '文字');
  assert.equal(describeField({ kind: 'select', detail: '高、中、低' }), '單選：高、中、低');
  assert.equal(describeField({ kind: 'link', detail: '客戶名單 2' }), '連結 → 客戶名單 2');
  assert.equal(describeField({ kind: 'lookup', detail: '商品目錄．商品名稱' }), '自動帶入 商品目錄．商品名稱');
  assert.equal(describeField({ kind: 'formula', detail: '數量 × 單價' }), '公式：數量 × 單價');
  assert.equal(describeField({ kind: 'sum', detail: '訂單明細．小計' }), '加總 訂單明細．小計');
  assert.equal(describeField({ kind: 'count', detail: '報名紀錄' }), '計數 報名紀錄 筆數');
});

test('summary counts tables, links, views and sample rows', () => {
  const template = {
    tables: [{ sampleRows: 2 }, { sampleRows: 0 }, { sampleRows: 5 }],
    relations: [{}, {}],
    views: [],
  };
  assert.equal(templateSummary(template), '3 張表 · 2 個連結');
  assert.equal(templateSummary({ ...template, views: [{}] }), '3 張表 · 2 個連結 · 1 個預設檢視');
  assert.equal(sampleCount(template), 7);
});
