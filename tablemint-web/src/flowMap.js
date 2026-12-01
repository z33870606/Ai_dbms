// 流程圖與建議規則（第三批第 15 項，2026-12-01）：從資料表的結構、規則與頁面按鈕推出來，不寫死任何業務。
// 一條「線」是一張主要的表（不是明細、也不是被別的表參照的基本資料），步驟是它狀態欄（第一個單選欄）的選項：
// 第一個選項是起點，其他選項有規則或按鈕會把資料帶到那裡才列出來；開啟簽核的表多一個「核准」步驟。
import { dataDirectory } from './dataArea.js';
import { sortRules } from './flowDiagram.js';

const statusFieldOf = table => (table?.fields || []).find(field => field.isActive && field.type === 'singleSelect' && field.options?.length) || null;
const valueOf = value => (value && typeof value === 'object' && 'value' in value ? value.value : value);

/** 規則把狀態帶到哪個選項：動作設定狀態欄，或「狀態被改成 X 時」的條件。 */
function ruleTarget(rule, status) {
  const definition = rule.definition || {};
  const set = (definition.actions || []).find(action => action.fieldId === status.id && action.source !== 'today');
  if (set) return valueOf(set.value);
  const when = (definition.conditions || []).find(condition => condition.fieldId === status.id && condition.operator === 'eq');
  return when ? valueOf(when.value) : null;
}

/**
 * tables：工作區的表（含欄位與 approvalEnabled）。rulesByTable：{ 表 Id: 規則 }。pages：頁面（含區塊與按鈕）。
 * 回傳每條線：{ table, status, steps: [{ key, label, kind: 'start'|'state'|'approval', rules, buttons, creates }] }。
 */
export function flowLanes(tables, rulesByTable = {}, pages = []) {
  const main = dataDirectory(tables).find(group => group.key === 'main')?.rows.filter(row => row.depth === 0).map(row => row.table) || [];
  const buttons = new Map();
  for (const page of pages || []) {
    for (const widget of page.widgets || []) {
      for (const action of widget.actions || []) {
        const list = buttons.get(widget.tableId) || [];
        list.push({ ...action, page: page.name });
        buttons.set(widget.tableId, list);
      }
    }
  }
  const lanes = [];
  for (const table of main) {
    const status = statusFieldOf(table);
    const rules = sortRules(rulesByTable[table.id] || []);
    const tableButtons = buttons.get(table.id) || [];
    if (!status && !rules.length && !table.approvalEnabled) continue;
    const steps = [];
    const options = status?.options || [];
    const start = { key: 'start', label: options[0]?.label || '新增', kind: 'start', value: options[0]?.value ?? null, rules: [], buttons: [], creates: [] };
    steps.push(start);
    const approval = table.approvalEnabled ? { key: 'approval', label: '核准', kind: 'approval', rules: [], buttons: [], creates: [] } : null;
    const byValue = new Map();
    const stepFor = value => {
      if (!status || value == null || value === options[0]?.value) return start;
      if (!byValue.has(value)) {
        const option = options.find(item => item.value === value);
        if (!option) return start;
        byValue.set(value, { key: `state-${value}`, label: option.label, kind: 'state', value, rules: [], buttons: [], creates: [] });
      }
      return byValue.get(value);
    };
    let approvalBefore = null;
    for (const rule of rules) {
      const trigger = rule.definition?.trigger;
      let step;
      if (approval && ['submit', 'approve', 'reject'].includes(trigger)) {
        step = approval;
        if (trigger === 'approve' && status) { const target = ruleTarget(rule, status); if (target != null && target !== options[0]?.value) { approvalBefore ??= target; stepFor(target); } }
      } else step = trigger === 'create' ? start : stepFor(status ? ruleTarget(rule, status) : null);
      step.rules.push(rule);
      for (const create of rule.definition?.creates || []) step.creates.push(create.tableId);
    }
    for (const button of tableButtons) {
      if (button.kind === 'create') { start.buttons.push(button); if (button.create?.tableId) start.creates.push(button.create.tableId); continue; }
      if (button.fieldId === status?.id) stepFor(button.value).buttons.push(button);
    }
    // 依選項順序排；核准放在它帶到的那個選項前面（沒有就接在起點後面）。
    const states = options.map(option => byValue.get(option.value)).filter(Boolean);
    if (approval) {
      const at = approvalBefore == null ? 0 : states.findIndex(step => step.value === approvalBefore);
      states.splice(at < 0 ? 0 : at, 0, approval);
    }
    steps.push(...states);
    for (const step of steps) step.creates = [...new Set(step.creates)].map(id => tables.find(item => item.id === id)?.name).filter(Boolean);
    lanes.push({ table, status, steps });
  }
  // 有「新增到別張表」的線排在被新增的那張前面（例如請購單在進貨單前面）。
  const feeds = lane => lanes.filter(other => other !== lane && lane.steps.some(step => step.creates.includes(other.table.name))).length;
  return lanes.map((lane, index) => ({ lane, index })).sort((a, b) => feeds(b.lane) - feeds(a.lane) || a.index - b.index).map(item => item.lane);
}

/**
 * 這張表還沒有規則時建議的 2–3 條（一鍵加入，走一般的新增規則 API 與驗證）。
 * 都從結構推：狀態欄（第一個單選欄）、日期欄、是否開啟簽核。回傳 { name, text, definition }。
 */
export function suggestRules(table) {
  const status = statusFieldOf(table);
  if (!status || status.options.length < 2) return [];
  const [first, second] = status.options;
  // 只挑非必填的日期欄（例如完成日期）：必填的通常是新增時就填好的（例如請購日期），改狀態時蓋掉會錯。
  const date = (table.fields || []).find(field => field.isActive && field.type === 'date' && !field.required);
  const list = [];
  if (date) list.push({
    name: `改成「${second.label}」時填上${date.label}`,
    text: `「${status.label}」改成「${second.label}」時，把「${date.label}」填成今天。`,
    definition: { trigger: 'update', triggerFieldId: status.id, conditions: [{ fieldId: status.id, operator: 'eq', value: second.value }], actions: [{ fieldId: date.id, source: 'today' }], creates: [] },
  });
  if (table.approvalEnabled) list.push({
    name: `核准後改成「${second.label}」`,
    text: `管理者核准時，把「${status.label}」改成「${second.label}」。`,
    definition: { trigger: 'approve', triggerFieldId: null, conditions: [], actions: [{ fieldId: status.id, value: second.value }], creates: [] },
  });
  list.push({
    name: `新增時狀態設成「${first.label}」`,
    text: `新增資料時沒填「${status.label}」，就設成「${first.label}」。`,
    definition: { trigger: 'create', triggerFieldId: null, conditions: [{ fieldId: status.id, operator: 'empty' }], actions: [{ fieldId: status.id, value: first.value }], creates: [] },
  });
  return list.slice(0, 3);
}
