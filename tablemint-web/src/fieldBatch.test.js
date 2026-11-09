import assert from 'node:assert/strict';
import test from 'node:test';
import {
  batchProblems,
  detailTablePayload,
  lookupPayloads,
  draftRow,
  moveRow,
  namesFromPaste,
  relationPayloads,
  rowsToPayloads,
} from './fieldBatch.js';

function counter() {
  let n = 0;
  return () => `id${(n += 1)}`;
}

test('namesFromPaste splits lines and tabs and drops blanks and duplicates', () => {
  assert.deepEqual(namesFromPaste('名稱\t數量\r\n單價\n\n數量\n'), ['名稱', '數量', '單價']);
});

test('moveRow swaps neighbours and ignores moves past the ends', () => {
  const rows = [draftRow('a'), draftRow('b'), draftRow('c')];
  assert.deepEqual(moveRow(rows, 0, 1).map(row => row.label), ['b', 'a', 'c']);
  assert.equal(moveRow(rows, 0, -1), rows);
});

test('batchProblems flags empty, duplicate, existing and option-less rows', () => {
  const rows = [draftRow(''), draftRow('數量'), draftRow('數量'), draftRow('名稱'), { ...draftRow('狀態'), type: 'singleSelect' }];
  const problems = batchProblems(rows, ['名稱']);
  assert.deepEqual(problems[rows[0].id], ['請填欄位名稱']);
  assert.deepEqual(problems[rows[1].id], ['這批裡有重複的名稱']);
  assert.deepEqual(problems[rows[3].id], ['這張表已有同名欄位']);
  assert.match(problems[rows[4].id][0], /單選/);
});

test('rowsToPayloads allocates unique keys that avoid taken ones', () => {
  const ids = ['dup', 'dup', 'x1'];
  const createId = () => ids.shift();
  const select = { ...draftRow('狀態'), type: 'singleSelect', optionsText: 'Open, 進行中, 完成' };
  const payloads = rowsToPayloads([draftRow('名稱'), select], ['fdup'], createId);
  assert.notEqual(payloads[0].fieldKey, 'fdup');
  assert.equal(new Set(payloads.map(p => p.fieldKey)).size, 2);
  assert.deepEqual(payloads[1].options.map(o => o.label), ['Open', '進行中', '完成']);
  assert.equal(new Set(payloads[1].options.map(o => o.value)).size, 3);
});

test('relationPayloads binds lookups to the link created in the same batch', () => {
  const target = { id: 't1', name: '客戶', fields: [{ id: 'f1', label: '電話' }, { id: 'f2', label: '地址' }] };
  const fields = relationPayloads({
    linkLabel: '客戶', targetTable: target, lookupFieldIds: ['f2'], required: false, takenKeys: [], createId: counter(),
  });
  assert.equal(fields.length, 2);
  assert.equal(fields[0].type, 'link');
  assert.equal(fields[1].lookupSourceFieldKey, fields[0].fieldKey);
  assert.equal(fields[1].lookupTargetFieldId, 'f2');
  assert.equal(fields[1].label, '客戶的地址');
});

test('detailTablePayload starts with a required link back to the parent', () => {
  const payload = detailTablePayload({
    name: ' 訂單明細 ', parentTable: { id: 'p', name: '訂單' }, rows: [draftRow('數量')], createId: counter(),
  });
  assert.equal(payload.name, '訂單明細');
  assert.deepEqual(payload.fields.map(f => [f.type, f.required]), [['link', true], ['text', false]]);
  assert.equal(payload.fields[0].linkedTableId, 'p');
  assert.equal(payload.fields[0].isDetail, true);
});

test('batchProblems requires a valid default for required rows when the table has data', () => {
  const rows = [
    { ...draftRow('A', 'text'), required: true },
    { ...draftRow('B', 'number'), required: true, numberMode: 'integer', defaultValue: '1.5' },
    { ...draftRow('C', 'singleSelect'), required: true, optionsText: '待處理,完成', defaultValue: '其他' },
    { ...draftRow('D', 'date'), required: true, defaultValue: '2026-11-09' },
    { ...draftRow('E', 'text'), required: false },
  ];
  const problems = batchProblems(rows, [], { needDefault: true });
  assert.deepEqual(problems[rows[0].id], ['已有資料，必填要填預設值']);
  assert.deepEqual(problems[rows[1].id], ['預設值必須是整數']);
  assert.deepEqual(problems[rows[2].id], ['預設值要是其中一個選項']);
  assert.equal(problems[rows[3].id], undefined);
  assert.equal(problems[rows[4].id], undefined);
  assert.deepEqual(batchProblems(rows.slice(0, 1), []), {});
});

test('rowsToPayloads sends defaults only for required rows when asked', () => {
  const rows = [
    { ...draftRow('數量', 'number'), required: true, defaultValue: '3' },
    { ...draftRow('狀態', 'singleSelect'), required: true, optionsText: '待處理,完成', defaultValue: '完成' },
    { ...draftRow('備註', 'text'), required: false, defaultValue: 'x' },
  ];
  const [qty, status, note] = rowsToPayloads(rows, [], () => crypto.randomUUID(), { withDefault: true });
  assert.equal(qty.defaultValue, 3);
  assert.equal(status.defaultValue, status.options[1].value);
  assert.equal(note.defaultValue, undefined);
  assert.equal(rowsToPayloads(rows, [], () => crypto.randomUUID())[0].defaultValue, undefined);
});

test('lookupPayloads adds lookups on an existing link with readable names', () => {
  const linkField = { id: 'link-1', label: '客戶' };
  const targetTable = { fields: [{ id: 't1', label: '電話' }, { id: 't2', label: '地址' }] };
  const fields = lookupPayloads({ linkField, targetTable, fieldIds: ['t2', 'missing'], takenKeys: ['f1'] });
  assert.equal(fields.length, 1);
  assert.deepEqual({ ...fields[0], fieldKey: undefined }, {
    fieldKey: undefined, label: '客戶的地址', type: 'lookup', required: false,
    lookupSourceFieldId: 'link-1', lookupTargetFieldId: 't2', expectedVersion: 0,
  });
  assert.notEqual(fields[0].fieldKey, 'f1');
});
