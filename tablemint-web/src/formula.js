/** 表單預覽用，語法與後端公式相同。真正寫入仍由伺服器計算。 */

export function previewFormulas(fields, values, lookups = {}) {
  const formulas = (fields || []).filter(field =>
    field.type === 'formula' && field.expression && !field.rollupLinkFieldId);
  const pending = new Map(formulas.map(field => [field.fieldKey, referencesOf(field.expression)]));
  const known = new Map();
  const result = {};
  while (pending.size) {
    const ready = [...pending.keys()].filter(key =>
      pending.get(key).every(ref => !pending.has(ref)));
    if (!ready.length) break;
    for (const key of ready) {
      const field = formulas.find(item => item.fieldKey === key);
      const value = evaluate(field.expression, ref => readNumber(fields, values, lookups, known, ref));
      known.set(key, value);
      result[key] = value;
      pending.delete(key);
    }
  }
  return result;
}

function referencesOf(expression) {
  return [...String(expression).matchAll(/\{([A-Za-z][A-Za-z0-9_]*)\}/g)].map(match => match[1]);
}

function readNumber(fields, values, lookups, known, key) {
  if (known.has(key)) return known.get(key);
  const field = (fields || []).find(item => item.fieldKey === key);
  if (!field) return null;
  if (field.type === 'lookup') return asNumber(lookups?.[key]);
  return asNumber(values?.[key]);
}

function asNumber(value) {
  if (value == null || value === '') return null;
  const number = Number(value);
  return Number.isFinite(number) ? number : null;
}

function evaluate(expression, resolve) {
  let index = 0;
  const text = String(expression);
  try {
    const value = parseExpression();
    skip();
    return index === text.length ? value : null;
  } catch {
    return null;
  }

  function parseExpression() {
    let left = parseTerm();
    while (take('+') || take('-')) {
      const operator = text[index - 1];
      const right = parseTerm();
      if (left == null || right == null) return null;
      left = operator === '+' ? left + right : left - right;
    }
    return left;
  }

  function parseTerm() {
    let left = parseFactor();
    while (take('*') || take('/')) {
      const operator = text[index - 1];
      const right = parseFactor();
      if (left == null || right == null) return null;
      if (operator === '/' && right === 0) return null;
      left = operator === '*' ? left * right : left / right;
    }
    return left;
  }

  function parseFactor() {
    skip();
    if (take('-')) {
      const inner = parseFactor();
      return inner == null ? null : -inner;
    }
    if (take('(')) {
      const inner = parseExpression();
      if (!take(')')) throw new Error('paren');
      return inner;
    }
    if (take('{')) {
      const match = /^[A-Za-z][A-Za-z0-9_]*/.exec(text.slice(index));
      if (!match) throw new Error('ref');
      index += match[0].length;
      if (!take('}')) throw new Error('brace');
      return resolve(match[0]);
    }
    return parseNumber();
  }

  function parseNumber() {
    skip();
    const match = /^\d+(?:\.\d+)?/.exec(text.slice(index));
    if (!match) throw new Error('number');
    index += match[0].length;
    return Number(match[0]);
  }

  function take(symbol) {
    skip();
    if (text[index] !== symbol) return false;
    index += 1;
    return true;
  }

  function skip() {
    while (text[index] === ' ' || text[index] === '\t') index += 1;
  }
}
