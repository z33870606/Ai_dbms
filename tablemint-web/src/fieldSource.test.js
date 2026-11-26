import assert from 'node:assert/strict';
import test from 'node:test';
import { fieldSource, sourceSteps, totalScope } from './fieldSource.js';

const event = {
  id: 'e', name: '活動', fields: [
    { id: 'fee', fieldKey: 'fee', label: '報名費 (NT$)', type: 'number', isActive: true },
    { id: 'reg', fieldKey: 'registered', label: '報名人數', type: 'formula', rollupLinkFieldId: 'r-event', rollupSourceFieldId: 'r-event', isActive: true },
    { id: 'paid', fieldKey: 'paid', label: '已收金額', type: 'formula', rollupLinkFieldId: 'r-event', rollupSourceFieldId: 'r-amount', isActive: true },
    { id: 'total', fieldKey: 'total', label: '總金額', type: 'formula', expression: '{fee} * {registered}', isActive: true },
    { id: 'name', fieldKey: 'name', label: '活動名稱', type: 'text', isActive: true },
  ],
};
const registrations = {
  id: 'r', name: '報名紀錄', fields: [
    { id: 'r-event', fieldKey: 'event', label: '活動', type: 'link', linkedTableId: 'e', isDetail: true, isActive: true },
    { id: 'r-amount', fieldKey: 'amount', label: '繳費金額 (NT$)', type: 'number', isActive: true },
    { id: 'r-event-name', fieldKey: 'event_name', label: '活動名稱', type: 'lookup', lookupSourceFieldId: 'r-event', lookupTargetFieldId: 'name', isActive: true },
  ],
};
const tables = [event, registrations];

test('計算欄寫出算式與用到的欄位，代入這一筆的值', () => {
  const field = event.fields[3];
  const source = fieldSource(field, event, tables);
  assert.equal(source.kind, 'formula');
  assert.equal(source.text, '[報名費 (NT$)] × [報名人數]');
  assert.deepEqual(source.refs, ['fee', 'reg']);
  const record = { data: { fee: 200, registered: 3, total: 600 } };
  assert.equal(sourceSteps(source, field, event, record), '200 × 3 = 600');
  assert.equal(sourceSteps(source, field, event, { data: { fee: 200 } }), '200 × 空白 = 空白');
  assert.equal(sourceSteps(source, field, event, null), '');
});

test('加總與筆數寫出子表格名稱與欄位，去掉單位括號', () => {
  assert.deepEqual(fieldSource(event.fields[2], event, tables), { kind: 'sum', child: { id: 'r', name: '報名紀錄' }, sourceLabel: '繳費金額', refs: [] });
  assert.deepEqual(fieldSource(event.fields[1], event, tables), { kind: 'count', child: { id: 'r', name: '報名紀錄' }, sourceLabel: '', refs: [] });
  assert.equal(sourceSteps(fieldSource(event.fields[2], event, tables), event.fields[2], event, { data: { paid: 1500.5 } }), '1500.5');
  assert.equal(fieldSource(event.fields[2], event, [event]).child, null);
});

test('帶入欄寫出從哪個連結欄帶入哪一欄，並標出連結欄', () => {
  const source = fieldSource(registrations.fields[2], registrations, tables);
  assert.deepEqual(source, { kind: 'lookup', linkLabel: '活動', targetLabel: '活動名稱', targetMissing: false, refs: ['r-event'] });
});

test('一般欄位沒有來源；合計說明分全部與篩選後', () => {
  assert.equal(fieldSource(event.fields[0], event, tables), null);
  assert.equal(fieldSource(null, event, tables), null);
  assert.equal(totalScope(4, false), '全部 4 筆');
  assert.equal(totalScope(2, true), '符合條件的 2 筆');
});
