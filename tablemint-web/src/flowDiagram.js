// Pure helpers for the flow-mode diagram. They describe the rules exactly as
// AutomationEngine runs them: enabled rules in Id order, conditions read only the
// user's input, later actions overwrite earlier ones, rule changes never trigger
// other rules, and records created in another table never run that table's rules.
import { operatorNames } from './viewQuery.js';

const computed = new Set(['formula', 'lookup']);

export const triggerNames = { create: '新增資料時', update: '欄位被修改時', submit: '送審時', approve: '核准時', reject: '退回時' };
export const approvalTriggers = ['submit', 'approve', 'reject'];
// 規則條件的說法與表單設定一致：沒填／有填，不說「為空」。
export const conditionNames = { eq: '等於', ne: '不等於', gt: '大於', lt: '小於', empty: '沒填', notEmpty: '有填' };
export const valuelessConditions = ['empty', 'notEmpty'];
export function conditionOperators(field) {
  const ops = ['eq', 'ne', 'empty', 'notEmpty'];
  return ['number', 'date'].includes(field?.type) ? ['eq', 'ne', 'gt', 'lt', 'empty', 'notEmpty'] : ops;
}

export function sortRules(rules) {
  return [...rules].sort((a, b) => (a.id.toLowerCase() < b.id.toLowerCase() ? -1 : a.id.toLowerCase() > b.id.toLowerCase() ? 1 : 0));
}

export function formatValue(field, value) {
  if (value === null) return '空白';
  if (value === undefined || value === '') return '空白';
  if (field?.type === 'singleSelect') return field.options?.find(o => o.value === value)?.label ?? String(value);
  if (field?.type === 'link') return `資料 ${String(value).slice(0, 8)}`;
  return String(value);
}

function fieldInfo(fields, id) {
  const field = fields.find(f => f.id === id);
  if (!field) return { field: null, name: '已刪除的欄位', problem: '引用的欄位已刪除' };
  if (!field.isActive) return { field, name: field.label, problem: `欄位「${field.label}」已停用` };
  if (computed.has(field.type)) return { field, name: field.label, problem: `欄位「${field.label}」是計算欄位，規則不能使用` };
  return { field, name: field.label, problem: null };
}

const sourceNames = { today: '今天', record: '連到本筆', created: '連到前面新增的那筆' };

function describeCreate(create, fields, tables, issues) {
  const target = tables.find(t => t.id === create.tableId);
  const add = problem => { if (!issues.includes(problem)) issues.push(problem); };
  if (!target) add('新增的目標資料表已刪除');
  const tableName = target?.name || '已刪除的資料表';
  const values = (create.values || []).map(m => {
    const field = target?.fields.find(f => f.id === m.fieldId);
    if (target && (!field || !field.isActive || computed.has(field.type))) add(`「${tableName}」的欄位${field ? `「${field.label}」已停用或不能寫入` : '已刪除'}`);
    const name = field?.label || '已刪除的欄位';
    if (m.source === 'field') {
      const source = fields.find(f => f.id === m.sourceFieldId);
      if (!source || !source.isActive || source.type === 'lookup') add(source ? `欄位「${source.label}」已停用或不能當來源` : '引用的欄位已刪除');
      return `${name}＝本筆「${source?.label || '已刪除的欄位'}」`;
    }
    if (m.source in sourceNames) return `${name}＝${sourceNames[m.source]}`;
    return `${name}＝「${formatValue(field, m.value)}」`;
  });
  return { tableId: create.tableId, tableName, exists: !!target, values, linksBack: (create.values || []).some(m => m.source === 'record') };
}

// tables：工作區所有表（含欄位），用來描述跨表新增。
export function describeRule(rule, fields, tables = []) {
  const definition = rule.definition || {};
  const issues = [];
  const use = id => { const info = fieldInfo(fields, id); if (info.problem && !issues.includes(info.problem)) issues.push(info.problem); return info; };
  let trigger = triggerNames[definition.trigger] || definition.trigger;
  if (definition.trigger === 'update') trigger = `「${use(definition.triggerFieldId).name}」被修改時`;
  const conditions = (definition.conditions || []).map(c => {
    const info = use(c.fieldId);
    const op = conditionNames[c.operator] || operatorNames[c.operator] || c.operator;
    return valuelessConditions.includes(c.operator) ? `「${info.name}」${op}` : `「${info.name}」${op}「${formatValue(info.field, c.value)}」`;
  });
  const actions = (definition.actions || []).map(a => {
    const info = use(a.fieldId);
    if (a.source === 'today') return `把「${info.name}」設為今天`;
    return a.value === null ? `清空「${info.name}」` : `把「${info.name}」設為「${formatValue(info.field, a.value)}」`;
  });
  const creates = (definition.creates || []).map(create => describeCreate(create, fields, tables, issues));
  return { trigger, conditions, actions, creates, issues };
}

// 規則在簽核流程上的位置：每個簽核動作底下掛哪些啟用中的規則（依執行順序）。
export function approvalFlow(rules) {
  const ordered = sortRules(rules);
  const position = new Map(ordered.map((r, i) => [r.id, i + 1]));
  return Object.fromEntries(approvalTriggers.map(trigger => [trigger,
    ordered.filter(r => r.enabled && r.definition?.trigger === trigger).map(r => ({ id: r.id, name: r.name, order: position.get(r.id) }))]));
}

// 與後端 AutomationRules.Compatible 一致的型別相容規則。
export function compatible(source, target) {
  if (!source || !target) return false;
  if (source.type === 'link' && target.type === 'link') return source.linkedTableId === target.linkedTableId;
  if (source.type === 'formula') return target.type === 'number';
  if (source.type === 'singleSelect' && target.type === 'text') return true;
  return source.type === target.type && !['link', 'lookup', 'formula'].includes(source.type);
}

export const writableTarget = field => field.isActive && !computed.has(field.type);

export function sourceFieldsFor(sourceTable, targetField) {
  return sourceTable.fields.filter(f => f.isActive && f.type !== 'lookup' && compatible(f, targetField));
}

// 目標欄位可用的值來源。earlierTableIds：同一條規則前面新增的表（連結欄可以連到前面新增的那筆，例如明細連到剛新增的單頭）。
export function mappingSources(sourceTable, targetField, earlierTableIds = []) {
  const sources = [{ value: 'value', label: '固定值' }];
  if (sourceFieldsFor(sourceTable, targetField).length) sources.push({ value: 'field', label: '本筆欄位' });
  if (targetField.type === 'date') sources.push({ value: 'today', label: '今天' });
  if (targetField.type === 'link' && targetField.linkedTableId === sourceTable.id) sources.push({ value: 'record', label: '連到本筆' });
  if (targetField.type === 'link' && earlierTableIds.includes(targetField.linkedTableId)) sources.push({ value: 'created', label: '連到前面新增的那筆' });
  return sources;
}

// 選好目標表後的建議對應：連到本表的連結欄→連到本筆；同名且型別相容→本筆欄位；其餘必填→固定值（日期用今天）。
export function suggestMappings(sourceTable, targetTable) {
  const result = [];
  for (const field of targetTable.fields.filter(writableTarget)) {
    if (field.type === 'link' && field.linkedTableId === sourceTable.id) { result.push({ fieldId: field.id, source: 'record' }); continue; }
    const same = sourceTable.fields.find(f => f.isActive && f.label === field.label && f.type !== 'lookup' && compatible(f, field));
    if (same) result.push({ fieldId: field.id, source: 'field', sourceFieldId: same.id });
    else if (field.required) result.push(field.type === 'date' ? { fieldId: field.id, source: 'today' } : { fieldId: field.id, source: 'value', value: '' });
  }
  return result.slice(0, 20);
}

// 存檔前整理：只有固定值送 value，只有本筆欄位送 sourceFieldId。
export function createPayload(create) {
  return { tableId: create.tableId, values: create.values.map(m => m.source === 'value' ? { fieldId: m.fieldId, source: 'value', value: m.value }
    : m.source === 'field' ? { fieldId: m.fieldId, source: 'field', sourceFieldId: m.sourceFieldId } : { fieldId: m.fieldId, source: m.source }) };
}

// Notes about how enabled rules affect each other within one save.
export function ruleNotes(rules, fields, tables = []) {
  const ordered = sortRules(rules);
  const notes = new Map(ordered.map(r => [r.id, []]));
  const label = id => fields.find(f => f.id === id)?.label || '已刪除的欄位';
  const tableName = id => tables.find(t => t.id === id)?.name || '已刪除的資料表';
  const position = new Map(ordered.map((r, i) => [r.id, i + 1]));
  const live = ordered.filter(r => r.enabled);
  const actionIds = rule => (rule.definition?.actions || []).map(a => a.fieldId);
  for (const a of live) {
    for (const b of live) {
      if (a === b) continue;
      const sameSave = a.definition?.trigger === b.definition?.trigger;
      if (sameSave && position.get(a.id) < position.get(b.id)) {
        for (const id of actionIds(a).filter(id => actionIds(b).includes(id))) {
          notes.get(a.id).push(`第 ${position.get(b.id)} 條「${b.name}」也會設定「${label(id)}」，兩條同時符合時以第 ${position.get(b.id)} 條為準。`);
          notes.get(b.id).push(`會覆蓋第 ${position.get(a.id)} 條「${a.name}」對「${label(id)}」的設定（兩條同時符合時）。`);
        }
      }
      if (b.definition?.trigger === 'update' && actionIds(a).includes(b.definition.triggerFieldId))
        notes.get(a.id).push(`本條改「${label(b.definition.triggerFieldId)}」不會再觸發「${b.name}」（規則不連鎖觸發）。`);
      if (sameSave) {
        const watched = [...new Set((b.definition?.conditions || []).map(c => c.fieldId).filter(id => actionIds(a).includes(id)))];
        for (const id of watched) notes.get(b.id).push(`條件「${label(id)}」只看使用者輸入的值，看不到「${a.name}」改的結果。`);
      }
    }
  }
  for (const rule of live) {
    const definition = rule.definition || {};
    for (const create of definition.creates || []) {
      const name = tableName(create.tableId);
      notes.get(rule.id).push(`在「${name}」新增的資料不會再觸發「${name}」的規則。`);
      if (approvalTriggers.includes(definition.trigger) && (create.values || []).some(m => m.source === 'record'))
        notes.get(rule.id).push('新增的資料連到本筆；本筆待審或已核准期間，它也會跟著鎖定、不能修改。');
    }
  }
  return notes;
}

export function logStats(logs, ruleId) {
  const stats = { success: 0, skipped: 0, error: 0, lastError: '', lastAt: null };
  for (const log of logs) {
    if (log.ruleId !== ruleId) continue;
    if (log.outcome in stats) stats[log.outcome] += 1;
    if (!stats.lastAt || log.at > stats.lastAt) stats.lastAt = log.at;
    if (log.outcome === 'error' && !stats.lastError) stats.lastError = log.error || '';
  }
  return stats;
}

export function enabledCount(rules, trigger) {
  return rules.filter(r => r.enabled && r.definition?.trigger === trigger).length;
}

// The engine logs server messages in English; show the common ones in plain Chinese.
export function friendlyError(message) {
  const text = message || '';
  if (/Automation fields must be ordinary active writable fields/.test(text)) return '規則用到的欄位已停用、刪除，或是不能寫入的計算欄位。';
  if (/Target table was not found/.test(text)) return '要新增資料的目標資料表已刪除。';
  if (/Target fields must be ordinary/.test(text)) return '目標資料表的欄位已停用、刪除，或是計算欄位。';
  if (/Source fields must be active/.test(text)) return '當來源的欄位已停用或刪除。';
  if (/Source and target field types do not match/.test(text)) return '來源欄位與目標欄位的型別不相符。';
  const option = text.match(/Target field "(.+)" has no option "(.+)"\./);
  if (option) return `目標欄位「${option[1]}」沒有「${option[2]}」這個選項。`;
  if (/linked parent is pending or approved/.test(text)) return '新資料要連到的資料正在待審或已核准，不能新增。';
  const required = [...text.matchAll(/(?:\[([^\]]+)\] )?([^;\]]+?) is required\./g)];
  if (required.length) return required.map(([, table, name]) => table ? `「${table}」的「${name}」必填，但新增時沒有值。` : `「${name}」必填。`).join(' ');
  return message;
}
