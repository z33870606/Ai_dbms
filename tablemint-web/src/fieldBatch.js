import { defaultValueForPayload } from './fieldDraft.js';
import { allocateFieldKey } from './fieldKey.js';

export const batchFieldTypes = ['text', 'number', 'date', 'singleSelect'];
export const lookupReadableTypes = ['text', 'number', 'date', 'singleSelect', 'formula'];
export const displayFieldTypes = ['text', 'number', 'date', 'singleSelect', 'formula'];
export const MAX_BATCH_FIELDS = 50;

let rowSeq = 0;

export function draftRow(label = '', type = 'text') {
  rowSeq += 1;
  return { id: `row${rowSeq}`, label, type, required: false, optionsText: '', numberMode: 'decimal', defaultValue: '' };
}

/** 從 Excel 標題列或多行文字取出欄位名稱：換行與 Tab 都當分隔，去掉空白與重複。 */
export function namesFromPaste(text) {
  const seen = new Set();
  const names = [];
  for (const part of String(text || '').split(/[\r\n\t]+/)) {
    const name = part.trim();
    if (!name || seen.has(name)) continue;
    seen.add(name);
    names.push(name);
  }
  return names;
}

export function moveRow(rows, index, delta) {
  const target = index + delta;
  if (target < 0 || target >= rows.length) return rows;
  const next = [...rows];
  [next[index], next[target]] = [next[target], next[index]];
  return next;
}

function optionsOf(text) {
  return String(text || '').split(',').map(value => value.trim()).filter(Boolean);
}

/**
 * 每列的問題（空名稱、與既有或同批重名、單選沒選項、超過上限）。回傳 { rowId: [訊息] }。
 * needDefault：表裡已有資料時，必填欄位要填預設值補進舊資料。
 */
export function batchProblems(rows, existingLabels = [], { needDefault = false } = {}) {
  const problems = {};
  const add = (row, message) => { (problems[row.id] ||= []).push(message); };
  const existing = new Set(existingLabels.map(label => label.trim()));
  const counts = new Map();
  for (const row of rows) {
    const label = row.label.trim();
    if (label) counts.set(label, (counts.get(label) || 0) + 1);
  }
  for (const row of rows) {
    const label = row.label.trim();
    if (!label) add(row, '請填欄位名稱');
    else if (existing.has(label)) add(row, '這張表已有同名欄位');
    else if (counts.get(label) > 1) add(row, '這批裡有重複的名稱');
    if (label.length > 200) add(row, '名稱最多 200 字');
    if (row.type === 'singleSelect' && !optionsOf(row.optionsText).length) add(row, '單選至少要一個選項，用逗號分隔');
    if (needDefault && row.required) {
      const raw = String(row.defaultValue ?? '').trim();
      if (!raw) add(row, '已有資料，必填要填預設值');
      else if (row.type === 'number' && defaultOf(row) === undefined) add(row, row.numberMode === 'integer' ? '預設值必須是整數' : '預設值必須是數字');
      else if (row.type === 'singleSelect' && !optionsOf(row.optionsText).includes(raw)) add(row, '預設值要是其中一個選項');
      else if (row.type === 'date' && !/^\d{4}-\d{2}-\d{2}$/.test(raw)) add(row, '預設值要是日期');
    }
  }
  return problems;
}

function optionValue(label, index) {
  const ascii = label.toLowerCase().trim().replace(/\s+/g, '_').replace(/[^a-z0-9_]/g, '');
  return ascii || `option_${index + 1}`;
}

/** 預設值轉成 API 的值；單選回傳選項顯示名稱（轉 value 由呼叫端處理）。不合法回傳 undefined。 */
function defaultOf(row) {
  return defaultValueForPayload(row);
}

/** 轉成 /fields/batch 的欄位陣列；識別碼自動產生並避開已用過的。withDefault：必填欄位帶預設值補舊資料。 */
export function rowsToPayloads(rows, takenKeys, createId, { withDefault = false } = {}) {
  const taken = [...takenKeys];
  return rows.map(row => {
    const fieldKey = allocateFieldKey(taken, createId);
    taken.push(fieldKey);
    const payload = { fieldKey, label: row.label.trim(), type: row.type, required: Boolean(row.required), expectedVersion: 0 };
    if (row.type === 'number') payload.numberMode = row.numberMode === 'integer' ? 'integer' : 'decimal';
    if (row.type === 'singleSelect') {
      const used = new Set();
      payload.options = optionsOf(row.optionsText).map((label, index) => {
        let value = optionValue(label, index);
        while (used.has(value)) value = `${value}_${index + 1}`;
        used.add(value);
        return { value, label, isActive: true };
      });
    }
    if (withDefault && row.required) {
      const value = defaultOf(row);
      if (value !== undefined) {
        payload.defaultValue = row.type === 'singleSelect'
          ? payload.options.find(option => option.label === value)?.value
          : value;
      }
    }
    return payload;
  });
}

/**
 * 關聯精靈的欄位：一個 Link，加上選到的帶入欄位。
 * 帶入欄位用 lookupSourceFieldKey 指向同批建立的 Link，後端在同一個交易建立。
 */
export function relationPayloads({ linkLabel, targetTable, lookupFieldIds, required, takenKeys, createId }) {
  const taken = [...takenKeys];
  const linkKey = allocateFieldKey(taken, createId);
  taken.push(linkKey);
  const fields = [{
    fieldKey: linkKey,
    label: linkLabel.trim(),
    type: 'link',
    required: Boolean(required),
    linkedTableId: targetTable.id,
    expectedVersion: 0,
  }];
  for (const fieldId of lookupFieldIds) {
    const target = targetTable.fields.find(field => field.id === fieldId);
    if (!target) continue;
    const fieldKey = allocateFieldKey(taken, createId);
    taken.push(fieldKey);
    fields.push({
      fieldKey,
      label: `${linkLabel.trim()}的${target.label}`.slice(0, 200),
      type: 'lookup',
      required: false,
      lookupTargetFieldId: target.id,
      lookupSourceFieldKey: linkKey,
      expectedVersion: 0,
    });
  }
  return fields;
}

/** 對既有連結補自動帶入欄位：名稱「連結名稱的欄位名稱」，與關聯精靈相同。 */
export function lookupPayloads({ linkField, targetTable, fieldIds, takenKeys, createId }) {
  const taken = [...takenKeys];
  const fields = [];
  for (const fieldId of fieldIds) {
    const target = targetTable.fields.find(field => field.id === fieldId);
    if (!target) continue;
    const fieldKey = allocateFieldKey(taken, createId);
    taken.push(fieldKey);
    fields.push({
      fieldKey,
      label: `${linkField.label}的${target.label}`.slice(0, 200),
      type: 'lookup',
      required: false,
      lookupSourceFieldId: linkField.id,
      lookupTargetFieldId: target.id,
      expectedVersion: 0,
    });
  }
  return fields;
}

/** 子表格：第一欄是指回母表的 Link（必填），其後是使用者列出的欄位。 */
export function detailTablePayload({ name, parentTable, rows, createId }) {
  const taken = [];
  const linkKey = allocateFieldKey(taken, createId);
  taken.push(linkKey);
  const link = {
    fieldKey: linkKey,
    label: `所屬${parentTable.name}`.slice(0, 200),
    type: 'link',
    required: true,
    linkedTableId: parentTable.id,
    isDetail: true,
    expectedVersion: 1,
  };
  const fields = rowsToPayloads(rows, taken, createId).map(field => ({ ...field, expectedVersion: 1 }));
  return { name: name.trim(), fields: [link, ...fields] };
}
