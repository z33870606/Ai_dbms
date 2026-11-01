export function layoutItems(table, saved = table.formLayout) {
  const fields = table.fields.filter(f => f.isActive);
  const byId = new Map(fields.map(f => [f.id, f]));
  const seen = new Set();
  const items = [];
  for (const item of saved || []) {
    if (item.fieldId && byId.has(item.fieldId) && !seen.has(item.fieldId)) {
      seen.add(item.fieldId);
      items.push({ fieldId: item.fieldId, width: item.width === 2 ? 2 : 1, field: byId.get(item.fieldId) });
    } else if (!item.fieldId && item.title) {
      items.push({ title: item.title, width: 2 });
    }
  }
  for (const field of fields) {
    if (!seen.has(field.id)) items.push({ fieldId: field.id, width: ['link', 'lookup', 'formula'].includes(field.type) ? 2 : 1, field });
  }
  return items;
}

export function layoutPayload(items) {
  return items.map(item => item.fieldId
    ? { fieldId: item.fieldId, width: item.width }
    : { title: item.title.trim(), width: 2 });
}

export function moveLayout(items, from, to) {
  const result = [...items];
  if (from < 0 || to < 0 || from >= items.length || to >= items.length) return result;
  const [item] = result.splice(from, 1);
  result.splice(to, 0, item);
  return result;
}
