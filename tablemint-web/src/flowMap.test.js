import { test } from 'node:test';
import assert from 'node:assert/strict';
import { flowLanes, suggestRules } from './flowMap.js';

const field = (id, type, extra = {}) => ({ id, label: id, type, isActive: true, ...extra });
const select = (id, ...options) => field(id, 'singleSelect', { options: options.map(([value, label]) => ({ value, label })) });
const rule = (id, trigger, extra = {}) => ({ id, name: `規則${id}`, enabled: true, definition: { trigger, triggerFieldId: null, conditions: [], actions: [], creates: [], ...extra } });

const products = { id: 'p', name: '商品', fields: [field('name', 'text')] };
const shipStatus = select('ship_status', ['pending', '待出貨'], ['shipped', '已出貨'], ['cancelled', '已取消']);
const shipments = { id: 's', name: '出貨單', fields: [field('ship_date', 'date'), shipStatus, field('customer', 'link', { linkedTableId: 'c' })] };
const lines = { id: 'l', name: '出貨明細', fields: [field('shipment', 'link', { linkedTableId: 's', isDetail: true }), field('product', 'link', { linkedTableId: 'p' })] };
const customers = { id: 'c', name: '客戶', fields: [field('name', 'text')] };
const poStatus = select('po_status', ['review', '待核准'], ['pending', '待到貨'], ['received', '已入庫']);
const purchases = { id: 'po', name: '進貨單', approvalEnabled: true, fields: [field('po_date', 'date'), poStatus] };
const todos = { id: 't', name: '待辦', fields: [select('todo_status', ['open', '待處理'], ['done', '完成'])] };
const requests = { id: 'r', name: '請購單', fields: [select('req_status', ['open', '待處理'], ['ordered', '已下單']), field('product', 'link', { linkedTableId: 'p' })] };

test('flowLanes walks each main table through the states rules and buttons reach, with approval before the state it sets', () => {
  const rules = {
    s: [rule('a', 'update', { triggerFieldId: 'ship_status', conditions: [{ fieldId: 'ship_status', operator: 'eq', value: 'shipped' }], actions: [{ fieldId: 'ship_date', source: 'today' }] })],
    po: [rule('b', 'approve', { actions: [{ fieldId: 'po_status', value: 'pending' }], creates: [{ tableId: 't', values: [] }] })],
  };
  const pages = [{ name: '倉管頁', widgets: [{ tableId: 'po', actions: [{ label: '入庫', fieldId: 'po_status', value: 'received' }] }] },
    { name: '出貨頁', widgets: [{ tableId: 's', actions: [{ label: '標為已出貨', fieldId: 'ship_status', value: 'shipped' }] }] }];
  const lanes = flowLanes([products, customers, shipments, lines, purchases, todos, requests], rules, pages);
  // 商品、客戶是基本資料，明細不是一條線；待辦被進貨單的規則新增，所以進貨單排在它前面。
  assert.deepEqual(lanes.map(lane => lane.table.name), ['進貨單', '出貨單', '待辦', '請購單']);
  const [po, ship] = lanes;
  assert.deepEqual(ship.steps.map(step => step.label), ['待出貨', '已出貨']); // 已取消沒有規則或按鈕帶到，不列
  assert.deepEqual(ship.steps[1].rules.map(r => r.id), ['a']);
  assert.deepEqual(ship.steps[1].buttons.map(b => b.label), ['標為已出貨']);
  assert.deepEqual(po.steps.map(step => [step.label, step.kind]), [['待核准', 'start'], ['核准', 'approval'], ['待到貨', 'state'], ['已入庫', 'state']]);
  assert.deepEqual(po.steps[1].creates, ['待辦']);
  assert.deepEqual(lanes[3].steps.map(step => step.label), ['待處理']);
});

test('flowLanes skips tables without a state, rules or approval', () => {
  assert.deepEqual(flowLanes([products, { id: 'x', name: '備忘', fields: [field('memo', 'text')] }]).map(lane => lane.table.name), []);
});

test('suggestRules builds two or three ready rules from the structure', () => {
  const shipping = suggestRules(shipments);
  assert.deepEqual(shipping.map(item => item.name), ['改成「已出貨」時填上ship_date', '新增時狀態設成「待出貨」']);
  assert.deepEqual(shipping[0].definition, { trigger: 'update', triggerFieldId: 'ship_status', conditions: [{ fieldId: 'ship_status', operator: 'eq', value: 'shipped' }], actions: [{ fieldId: 'ship_date', source: 'today' }], creates: [] });
  assert.deepEqual(suggestRules(purchases).map(item => item.definition.trigger), ['update', 'approve', 'create']);
  // 必填的日期（例如請購日期）是新增時就填的，不建議在改狀態時蓋掉。
  const dated = { ...requests, fields: [...requests.fields, field('requested_on', 'date', { required: true })] };
  assert.deepEqual(suggestRules(dated).map(item => item.definition.trigger), ['create']);
  assert.deepEqual(suggestRules(products), []);
});
