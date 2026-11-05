// Pure helpers for the flow-mode diagram. They describe the rules exactly as
// AutomationEngine runs them: enabled rules in Id order, conditions read only the
// user's input, later actions overwrite earlier ones, and rule changes never
// trigger other rules.
import { operatorNames } from './viewQuery.js';

const computed = new Set(['formula', 'lookup']);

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

export function describeRule(rule, fields) {
  const definition = rule.definition || {};
  const issues = [];
  const use = id => { const info = fieldInfo(fields, id); if (info.problem && !issues.includes(info.problem)) issues.push(info.problem); return info; };
  let trigger = '新增資料時';
  if (definition.trigger === 'update') trigger = `「${use(definition.triggerFieldId).name}」被修改時`;
  const conditions = (definition.conditions || []).map(c => {
    const info = use(c.fieldId);
    const op = operatorNames[c.operator] || c.operator;
    return c.operator === 'empty' ? `「${info.name}」${op}` : `「${info.name}」${op}「${formatValue(info.field, c.value)}」`;
  });
  const actions = (definition.actions || []).map(a => {
    const info = use(a.fieldId);
    return a.value === null ? `清空「${info.name}」` : `把「${info.name}」設為「${formatValue(info.field, a.value)}」`;
  });
  return { trigger, conditions, actions, issues };
}

// Notes about how enabled rules affect each other within one save.
export function ruleNotes(rules, fields) {
  const ordered = sortRules(rules);
  const notes = new Map(ordered.map(r => [r.id, []]));
  const label = id => fields.find(f => f.id === id)?.label || '已刪除的欄位';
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

// The engine logs server messages in English; show the common one in plain Chinese.
export function friendlyError(message) {
  if (/Automation fields must be ordinary active writable fields/.test(message || '')) return '規則用到的欄位已停用、刪除，或是不能寫入的計算欄位。';
  return message;
}
