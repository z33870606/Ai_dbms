import { test } from 'node:test';
import assert from 'node:assert/strict';
import { describeRule, enabledCount, formatValue, friendlyError, logStats, ruleNotes, sortRules } from './flowDiagram.js';

const field = (id, type, extra = {}) => ({ id, label: id, type, isActive: true, ...extra });
const status = field('狀態', 'singleSelect', { options: [{ value: 'o1', label: '待處理' }, { value: 'o2', label: '已完成' }] });
const fields = [status, field('金額', 'number'), field('備註', 'text'), field('總計', 'formula'), field('舊欄', 'text', { isActive: false }), field('客戶', 'link')];
const rule = (id, trigger, extra = {}) => ({ id, name: `規則${id}`, enabled: true, version: 1, definition: { trigger, triggerFieldId: null, conditions: [], actions: [], ...extra } });

test('sortRules follows the engine order (Id, case-insensitive)', () => {
  assert.deepEqual(sortRules([{ id: 'B2' }, { id: 'a1' }, { id: 'b1' }]).map(r => r.id), ['a1', 'b1', 'B2']);
});

test('formatValue shows labels, short link ids and blanks', () => {
  assert.equal(formatValue(status, 'o2'), '已完成');
  assert.equal(formatValue(status, 'gone'), 'gone');
  assert.equal(formatValue(field('客戶', 'link'), '12345678-aaaa'), '資料 12345678');
  assert.equal(formatValue(field('x', 'text'), ''), '空白');
  assert.equal(formatValue(field('x', 'number'), 0), '0');
});

test('describeRule writes trigger, conditions and actions in plain words', () => {
  const described = describeRule(rule('a', 'update', {
    triggerFieldId: '狀態',
    conditions: [{ fieldId: '狀態', operator: 'eq', value: 'o2' }, { fieldId: '備註', operator: 'empty' }, { fieldId: '金額', operator: 'gt', value: 100 }],
    actions: [{ fieldId: '備註', value: '完成' }, { fieldId: '金額', value: null }],
  }), fields);
  assert.equal(described.trigger, '「狀態」被修改時');
  assert.deepEqual(described.conditions, ['「狀態」等於「已完成」', '「備註」為空', '「金額」大於「100」']);
  assert.deepEqual(described.actions, ['把「備註」設為「完成」', '清空「金額」']);
  assert.deepEqual(described.issues, []);
  assert.equal(describeRule(rule('b', 'create'), fields).trigger, '新增資料時');
});

test('describeRule flags removed, disabled and computed fields once', () => {
  const described = describeRule(rule('a', 'update', {
    triggerFieldId: '舊欄', conditions: [{ fieldId: '舊欄', operator: 'empty' }], actions: [{ fieldId: 'gone', value: 'x' }, { fieldId: '總計', value: 1 }],
  }), fields);
  assert.equal(described.trigger, '「舊欄」被修改時');
  assert.deepEqual(described.actions, ['把「已刪除的欄位」設為「x」', '把「總計」設為「1」']);
  assert.deepEqual(described.issues, ['欄位「舊欄」已停用', '引用的欄位已刪除', '欄位「總計」是計算欄位，規則不能使用']);
});

test('ruleNotes explains overwrite order, no chaining and condition snapshots', () => {
  const first = rule('a', 'create', { actions: [{ fieldId: '備註', value: '甲' }, { fieldId: '狀態', value: 'o1' }] });
  const second = rule('b', 'create', { conditions: [{ fieldId: '狀態', operator: 'eq', value: 'o1' }], actions: [{ fieldId: '備註', value: '乙' }] });
  const onUpdate = rule('c', 'update', { triggerFieldId: '狀態', actions: [{ fieldId: '金額', value: 1 }] });
  const notes = ruleNotes([onUpdate, second, first], fields);
  assert.deepEqual(notes.get('a'), [
    '第 2 條「規則b」也會設定「備註」，兩條同時符合時以第 2 條為準。',
    '本條改「狀態」不會再觸發「規則c」（規則不連鎖觸發）。',
  ]);
  assert.deepEqual(notes.get('b'), [
    '會覆蓋第 1 條「規則a」對「備註」的設定（兩條同時符合時）。',
    '條件「狀態」只看使用者輸入的值，看不到「規則a」改的結果。',
  ]);
  assert.deepEqual(notes.get('c'), []);
});

test('ruleNotes ignores disabled rules and different triggers', () => {
  const first = rule('a', 'create', { actions: [{ fieldId: '備註', value: '甲' }] });
  const off = { ...rule('b', 'create', { actions: [{ fieldId: '備註', value: '乙' }] }), enabled: false };
  const other = rule('c', 'update', { triggerFieldId: '金額', actions: [{ fieldId: '備註', value: '丙' }] });
  const notes = ruleNotes([first, off, other], fields);
  assert.deepEqual([...notes.values()].flat(), []);
});

test('logStats counts outcomes for one rule and keeps the latest error', () => {
  const logs = [
    { ruleId: 'a', outcome: 'error', error: '新錯誤', at: '2026-11-06T10:00:00Z' },
    { ruleId: 'a', outcome: 'success', at: '2026-11-06T09:00:00Z' },
    { ruleId: 'b', outcome: 'success', at: '2026-11-06T11:00:00Z' },
    { ruleId: 'a', outcome: 'error', error: '舊錯誤', at: '2026-11-06T08:00:00Z' },
    { ruleId: 'a', outcome: 'skipped', at: '2026-11-06T07:00:00Z' },
  ];
  assert.deepEqual(logStats(logs, 'a'), { success: 1, skipped: 1, error: 2, lastError: '新錯誤', lastAt: '2026-11-06T10:00:00Z' });
  assert.deepEqual(logStats([], 'a'), { success: 0, skipped: 0, error: 0, lastError: '', lastAt: null });
});

test('enabledCount counts enabled rules per trigger', () => {
  const rules = [rule('a', 'create'), { ...rule('b', 'create'), enabled: false }, rule('c', 'update')];
  assert.equal(enabledCount(rules, 'create'), 1);
  assert.equal(enabledCount(rules, 'update'), 1);
});

test('friendlyError translates the stale-field engine message and keeps others', () => {
  assert.equal(friendlyError('Automation fields must be ordinary active writable fields of this table.'), '規則用到的欄位已停用、刪除，或是不能寫入的計算欄位。');
  assert.equal(friendlyError('金額 必須是數字'), '金額 必須是數字');
});
