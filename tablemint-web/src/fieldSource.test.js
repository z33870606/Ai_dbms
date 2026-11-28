import assert from 'node:assert/strict';
import test from 'node:test';
import { explainField, fieldSource, sourceSteps, totalScope } from './fieldSource.js';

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

const products = {
  id: 'p', name: '商品', fields: [
    { id: 'p-qty90', fieldKey: 'qty90', label: '近90天出貨量', type: 'formula', rollupLinkFieldId: 'l-product', rollupSourceFieldId: 'l-qty', isActive: true,
      rollup: { function: 'sum', filters: [{ fieldId: 'l-status', operator: 'eq', value: 'shipped' }], periodFieldId: 'l-date', periodDays: 90 } },
    { id: 'p-cnt', fieldKey: 'cnt', label: '筆數', type: 'formula', rollupLinkFieldId: 'l-product', rollupSourceFieldId: 'l-product', isActive: true,
      rollup: { function: 'sum', filters: [{ fieldId: 'l-status', operator: 'ne', value: 'pending' }] } },
    { id: 'p-avg', fieldKey: 'avg', label: '平均數量', type: 'formula', rollupLinkFieldId: 'l-product', rollupSourceFieldId: 'l-qty', isActive: true,
      rollup: { function: 'avg', filters: [] } },
    { id: 'p-daily', fieldKey: 'daily', label: '日均用量', type: 'formula', expression: 'ROUND({qty90} / 90, 2)', isActive: true },
  ],
};
const shipLines = {
  id: 'l', name: '出貨明細', fields: [
    { id: 'l-product', fieldKey: 'product', label: '商品', type: 'link', linkedTableId: 'p', isActive: true },
    { id: 'l-ship', fieldKey: 'ship', label: '所屬出貨單', type: 'link', linkedTableId: 's', isDetail: true, isActive: true },
    { id: 'l-qty', fieldKey: 'qty', label: '數量', type: 'number', isActive: true },
    { id: 'l-status', fieldKey: 'status', label: '出貨狀態', type: 'lookup', lookupSourceFieldId: 'l-ship', lookupTargetFieldId: 's-status', isActive: true },
    { id: 'l-date', fieldKey: 'date', label: '出貨日期', type: 'lookup', lookupSourceFieldId: 'l-ship', lookupTargetFieldId: 's-date', isActive: true },
  ],
};
const shipments = {
  id: 's', name: '出貨單', fields: [
    { id: 's-status', fieldKey: 'status', label: '狀態', type: 'singleSelect', options: [{ value: 'pending', label: '待出貨' }, { value: 'shipped', label: '已出貨' }], isActive: true },
    { id: 's-date', fieldKey: 'date', label: '出貨日期', type: 'date', isActive: true },
  ],
};
const stockTables = [products, shipLines, shipments];

test('有條件與期間的統計寫出條件；帶入欄的單選值用來源的選項名稱', () => {
  const source = fieldSource(products.fields[0], products, stockTables);
  assert.equal(source.kind, 'sum');
  assert.equal(source.scope, '出貨狀態＝已出貨、出貨日期在近 90 天內');
  assert.equal(fieldSource(products.fields[1], products, stockTables).scope, '出貨狀態≠待出貨');
  assert.equal(fieldSource(products.fields[2], products, stockTables).kind, 'avg');
  assert.equal(fieldSource(products.fields[2], products, stockTables).scope, '');
});

test('明細表單的計算說明：統計寫出對象與條件，算式代入這一筆的值', () => {
  assert.deepEqual(explainField(products.fields[0], products, stockTables, {}),
    { text: '出貨明細的數量合計，只算出貨狀態＝已出貨、出貨日期在近 90 天內', steps: '' });
  assert.deepEqual(explainField(products.fields[1], products, stockTables, {}),
    { text: '出貨明細的筆數，只算出貨狀態≠待出貨', steps: '' });
  assert.deepEqual(explainField(products.fields[2], products, stockTables, {}), { text: '出貨明細的數量平均', steps: '' });
  assert.deepEqual(explainField(products.fields[3], products, stockTables, { qty90: '135', daily: '1.5' }),
    { text: 'ROUND([近90天出貨量] ÷ 90, 2)', steps: 'ROUND(135 ÷ 90, 2) = 1.5' });
  assert.deepEqual(explainField(products.fields[3], products, stockTables, { qty90: null, daily: null }),
    { text: 'ROUND([近90天出貨量] ÷ 90, 2)', steps: 'ROUND(空白 ÷ 90, 2) = 空白' });
  assert.equal(explainField(shipLines.fields[3], shipLines, stockTables, {}), null);
  assert.equal(explainField(shipLines.fields[2], shipLines, stockTables, {}), null);
});
