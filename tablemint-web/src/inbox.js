// 收件匣畫面的純邏輯：提案每一項的標題、還要人決定的地方、送給後端的選擇，以及原文標出依據。

const qty = value => (value == null ? '' : String(Number(value)));

/** 一項提案的標題，例如「新訂單：白紙 10」「改數量：原子筆 → 5」。 */
export function actionTitle(action) {
  const term = action.term ? `「${action.term}」` : '';
  switch (action.kind) {
    case 'add_line':
      if (action.note?.startsWith('補送')) return `補送 ${term} ${qty(action.quantity)}`.trim();
      return `${action.newOrder ? '新訂單' : '加到訂單'}：${term} ${qty(action.quantity)}`.trim();
    case 'set_qty':
      return action.delta
        ? `改數量：${term} ${action.quantity > 0 ? '多' : '少'} ${qty(Math.abs(action.quantity))}`
        : `改數量：${term} 改成 ${qty(action.quantity)}`;
    case 'cancel_order': return `取消訂單${term ? `（${term}）` : ''}`;
    case 'ignore': return `不用處理：${action.note || ''}`;
    default: return '要問';
  }
}

export const writable = action => ['add_line', 'set_qty', 'cancel_order'].includes(action.kind);

/** 這一項還要人決定什麼（沒選品項、沒選訂單、沒填日期）。跳過的不算。 */
export function missing(action, pick = {}, leadsNewOrder = true) {
  if (!writable(action) || pick.skip) return [];
  const result = [];
  if (action.item && !(pick.item || action.item.chosen)) result.push('品項');
  if (action.order && !(pick.order || action.order.chosen)) result.push('訂單');
  if (action.newOrder && leadsNewOrder && !(pick.date || action.newOrder.date)) result.push('送貨日期');
  return result;
}

/** 整則提案還有幾個地方要人決定。 */
export function openDecisions(proposal, picks = {}) {
  if (!proposal?.party?.chosen) return 1;
  const seen = new Set();
  return proposal.actions.reduce((sum, action) => {
    const lead = !action.newOrder || !seen.has(action.newOrder.ref);
    if (action.newOrder) seen.add(action.newOrder.ref);
    return sum + missing(action, picks[action.id], lead).length;
  }, 0);
}

/** 人的選擇 → 後端的 choices（只送有選的欄位）。 */
export function buildChoices(picks = {}) {
  const actions = {};
  for (const [id, pick] of Object.entries(picks)) {
    const entry = {};
    for (const key of ['item', 'order', 'date', 'quantity']) if (pick[key] !== undefined && pick[key] !== '' && pick[key] !== null) entry[key] = pick[key];
    if (pick.skip) entry.skip = true;
    if (pick.remember) entry.remember = true;
    if (Object.keys(entry).length) actions[id] = entry;
  }
  return { actions };
}

/** 可以存成規則：品項有多個候選（或人改選了），而且不是由規則對到的。 */
export function canRemember(action, pick = {}) {
  if (!action.term || action.term.length > 50 || !action.item || action.item.ruleId) return false;
  const chosen = pick.item || action.item.chosen;
  return !!chosen && (action.item.options.length > 1 || (!!pick.item && pick.item !== action.item.chosen));
}

/**
 * 原文標出每一項的依據：回傳片段 [{ text, marks: [序號…] }]。依據找不到（例如合併過的句子）就標它的第一段。
 * marks 是提案項目的序號（1 起算），讓原文與右邊的項目對得起來。
 */
export function markEvidence(text, actions) {
  const ranges = [];
  actions.forEach((action, index) => {
    for (const part of String(action.evidence || '').split('，')) {
      const piece = part.trim();
      if (!piece) continue;
      const at = text.indexOf(piece);
      if (at >= 0) ranges.push({ start: at, end: at + piece.length, mark: index + 1 });
    }
  });
  const cuts = [...new Set([0, text.length, ...ranges.flatMap(range => [range.start, range.end])])].sort((a, b) => a - b);
  const segments = [];
  for (let i = 0; i < cuts.length - 1; i++) {
    const [start, end] = [cuts[i], cuts[i + 1]];
    const marks = [...new Set(ranges.filter(range => range.start <= start && range.end >= end).map(range => range.mark))];
    segments.push({ text: text.slice(start, end), marks });
  }
  return segments;
}

export const statusNames = { pending: '待處理', confirmed: '已寫入', dismissed: '不處理' };

/** 範例訊息的短標籤：「LINE 群組：晨光設計工作室」→「晨光設計工作室」。 */
export function sampleLabel(sample) {
  const name = String(sample.source || '').split('：').pop().trim();
  const first = String(sample.text || '').split('\n').find(line => line.trim() && !/^(老闆早|早安|你好)/.test(line.trim())) || '';
  return `${name}・${first.trim().slice(0, 10).trimEnd()}`;
}
