/**
 * 關聯圖的純邏輯：由工作區資料表清單（含欄位）推出表之間的連結，並計算版面位置。
 * 只讀取既有結構，不做任何寫入；建立或修改關聯仍走既有精靈與 API。
 */

export const CARD_WIDTH = 220;
const HEADER_HEIGHT = 46;
const ROW_HEIGHT = 28;
const CARD_PADDING = 8;
const COLUMN_GAP = 120;
const ROW_GAP = 28;
const COMPONENT_GAP = 56;
const MARGIN = 24;

/**
 * 每個啟用中的 Link 欄位是一條連結：來源表（有 Link 欄的表，「多」的一方）→ 目標表（被選的那一筆，「一」的一方）。
 * lookups：來源表上依這個 Link 帶入的欄位；rollups：目標表上統計這個 Link 的公式欄。
 */
export function buildRelations(tables) {
  const list = (tables || []).filter(table => table?.id);
  const byId = new Map(list.map(table => [table.id, table]));
  const edges = [];
  for (const table of list) {
    for (const field of table.fields || []) {
      if (!field.isActive || field.type !== 'link' || !field.linkedTableId) continue;
      const target = byId.get(field.linkedTableId) || null;
      edges.push({
        id: field.id,
        sourceId: table.id,
        targetId: field.linkedTableId,
        field,
        missingTarget: !target,
        selfLink: field.linkedTableId === table.id,
        lookups: (table.fields || []).filter(item =>
          item.isActive && item.type === 'lookup' && item.lookupSourceFieldId === field.id),
        rollups: (target?.fields || []).filter(item =>
          item.isActive && item.type === 'formula' && item.rollupLinkFieldId === field.id),
      });
    }
  }
  const nodes = list.map(table => ({
    id: table.id,
    name: table.name,
    fieldCount: (table.fields || []).filter(field => field.isActive).length,
    outgoing: edges.filter(edge => edge.sourceId === table.id),
    incoming: edges.filter(edge => edge.targetId === table.id && !edge.selfLink),
    // 這張表是哪些表的子表格（子表格連結指向的上層）。
    parentIds: edges.filter(edge => edge.sourceId === table.id && edge.field.isDetail && !edge.missingTarget && !edge.selfLink)
      .map(edge => edge.targetId),
  }));
  return { nodes, edges };
}

/** 與指定資料表直接相連的資料表 Id（含自己）。 */
export function neighborIds(relations, tableId) {
  const ids = new Set(tableId ? [tableId] : []);
  for (const edge of relations.edges) {
    if (edge.missingTarget) continue;
    if (edge.sourceId === tableId) ids.add(edge.targetId);
    if (edge.targetId === tableId) ids.add(edge.sourceId);
  }
  return ids;
}

/** 卡片上逐列顯示：本表的每個連結、底下的子表格，以及加總／筆數欄位。 */
export function cardRows(node, relations) {
  const rows = node.outgoing.map(edge => ({ kind: 'link', edge }));
  for (const edge of relations.edges) {
    if (edge.missingTarget || edge.selfLink || edge.targetId !== node.id || !edge.field.isDetail) continue;
    rows.push({ kind: 'child', edge });
  }
  for (const edge of relations.edges) {
    if (edge.missingTarget || edge.targetId !== node.id) continue;
    for (const rollup of edge.rollups) rows.push({ kind: 'rollup', edge, field: rollup });
  }
  return rows;
}

function cardHeight(rows) {
  return rows > 0 ? HEADER_HEIGHT + rows * ROW_HEIGHT + CARD_PADDING : HEADER_HEIGHT;
}

/** 有連結的資料表依連通分組；完全沒有連結的另外列出。 */
function components(nodes, edges) {
  const adjacency = new Map(nodes.map(node => [node.id, new Set()]));
  for (const edge of edges) {
    if (edge.missingTarget || edge.selfLink) continue;
    adjacency.get(edge.sourceId)?.add(edge.targetId);
    adjacency.get(edge.targetId)?.add(edge.sourceId);
  }
  const hasSelf = new Set(edges.filter(edge => edge.selfLink).map(edge => edge.sourceId));
  const seen = new Set(), groups = [], isolated = [];
  for (const node of nodes) {
    if (seen.has(node.id)) continue;
    if (!adjacency.get(node.id).size && !hasSelf.has(node.id) && !node.outgoing.length) {
      seen.add(node.id); isolated.push(node.id); continue;
    }
    const group = [], stack = [node.id];
    seen.add(node.id);
    while (stack.length) {
      const id = stack.pop();
      group.push(id);
      for (const next of adjacency.get(id)) if (!seen.has(next)) { seen.add(next); stack.push(next); }
    }
    groups.push(group);
  }
  groups.sort((left, right) => right.length - left.length);
  return { groups, isolated };
}

/**
 * 層級：被連結的「一」方放左邊，連過去的「多」方放右邊。
 * layer = 1 + 所連目標的最大層級；循環時以 0 截斷，不會無限遞迴。
 */
function layers(ids, edges) {
  const inGroup = new Set(ids);
  const targets = new Map(ids.map(id => [id, []]));
  for (const edge of edges) {
    if (edge.missingTarget || edge.selfLink || !inGroup.has(edge.sourceId)) continue;
    targets.get(edge.sourceId).push(edge.targetId);
  }
  const memo = new Map(), visiting = new Set();
  const depth = id => {
    if (memo.has(id)) return memo.get(id);
    if (visiting.has(id)) return 0;
    visiting.add(id);
    let value = 0;
    for (const target of targets.get(id)) value = Math.max(value, depth(target) + 1);
    visiting.delete(id);
    memo.set(id, value);
    return value;
  };
  return new Map(ids.map(id => [id, depth(id)]));
}

/**
 * 計算卡片位置與連線路徑。nodes 可以是篩選後的子集合，edges 只畫兩端都在畫面上的連結。
 * 回傳 { cards: {id: {x,y,w,h,rows}}, paths: [{edge,d}], width, height, isolated: [id] }。
 */
export function layoutRelations(relations, visibleIds) {
  const visible = visibleIds ? new Set(visibleIds) : null;
  const nodes = relations.nodes.filter(node => !visible || visible.has(node.id));
  const nodeIds = new Set(nodes.map(node => node.id));
  const edges = relations.edges.filter(edge =>
    nodeIds.has(edge.sourceId) && (edge.missingTarget || nodeIds.has(edge.targetId)));
  const nameOf = new Map(nodes.map(node => [node.id, node.name || '']));
  const { groups, isolated } = components(nodes, edges);
  const cards = {};
  let top = MARGIN, width = 0;

  for (const group of groups) {
    const layerOf = layers(group, edges);
    // 子表格與上層放同一欄、排在上層正下方（一張子表格只跟第一個上層）。
    const inGroup = new Set(group);
    const parentOf = new Map();
    for (const edge of edges) {
      if (edge.field.isDetail && !edge.selfLink && !edge.missingTarget && inGroup.has(edge.sourceId) && inGroup.has(edge.targetId) && !parentOf.has(edge.sourceId)) {
        parentOf.set(edge.sourceId, edge.targetId);
      }
    }
    const columnOf = id => {
      let current = id;
      for (let guard = 0; parentOf.has(current) && guard < 16; guard++) current = parentOf.get(current);
      return layerOf.get(current);
    };
    const columns = [];
    for (const id of group) (columns[columnOf(id)] ||= []).push(id);
    const order = new Map();
    let groupHeight = 0;
    columns.forEach((column, index) => {
      if (!column) return;
      // 依所連目標的平均位置排序，減少交叉；第一欄依名稱。
      const weight = id => {
        const linked = edges.filter(edge => edge.sourceId === id && order.has(edge.targetId)).map(edge => order.get(edge.targetId));
        return linked.length ? linked.reduce((sum, value) => sum + value, 0) / linked.length : Number.MAX_SAFE_INTEGER;
      };
      column.sort((left, right) => (weight(left) - weight(right)) || nameOf.get(left).localeCompare(nameOf.get(right), 'zh-Hant'));
      const members = new Set(column), placedIds = new Set(), sorted = [];
      const visit = id => {
        if (placedIds.has(id)) return;
        placedIds.add(id); sorted.push(id);
        for (const child of column) if (parentOf.get(child) === id) visit(child);
      };
      for (const id of column) if (!members.has(parentOf.get(id))) visit(id);
      for (const id of column) visit(id); // 子表格互相循環時仍要放上去
      column.splice(0, column.length, ...sorted);
      let y = top;
      column.forEach((id, position) => {
        order.set(id, position);
        const node = nodes.find(item => item.id === id);
        const rows = cardRows(node, { edges });
        const h = cardHeight(rows.length);
        cards[id] = { x: MARGIN + index * (CARD_WIDTH + COLUMN_GAP), y, w: CARD_WIDTH, h, rows };
        y += h + ROW_GAP;
      });
      groupHeight = Math.max(groupHeight, y - ROW_GAP - top);
      width = Math.max(width, MARGIN * 2 + (index + 1) * CARD_WIDTH + index * COLUMN_GAP);
    });
    top += groupHeight + COMPONENT_GAP;
  }

  const paths = [];
  for (const edge of edges) {
    if (edge.missingTarget) continue;
    const source = cards[edge.sourceId], target = cards[edge.targetId];
    if (!source || !target) continue;
    const rowIndex = source.rows.findIndex(row => row.kind === 'link' && row.edge.id === edge.id);
    const sy = source.y + HEADER_HEIGHT + rowIndex * ROW_HEIGHT + ROW_HEIGHT / 2;
    const ty = target.y + HEADER_HEIGHT / 2;
    let d;
    if (edge.selfLink) {
      const x = source.x + source.w;
      d = `M ${x} ${sy} C ${x + 48} ${sy}, ${x + 48} ${ty}, ${x} ${ty}`;
    } else if (edge.field.isDetail && target.x === source.x && target.y < source.y) {
      // 子表格在上層正下方：從上層底部直直接到子表格頂端。
      const x = source.x + 24;
      d = `M ${x} ${source.y} L ${x} ${target.y + target.h}`;
    } else if (target.x < source.x) {
      const sx = source.x, tx = target.x + target.w, bend = Math.max(40, (sx - tx) / 2);
      d = `M ${sx} ${sy} C ${sx - bend} ${sy}, ${tx + bend} ${ty}, ${tx} ${ty}`;
    } else if (target.x > source.x) {
      const sx = source.x + source.w, tx = target.x, bend = Math.max(40, (tx - sx) / 2);
      d = `M ${sx} ${sy} C ${sx + bend} ${sy}, ${tx - bend} ${ty}, ${tx} ${ty}`;
    } else {
      // 同一欄（循環連結）：從左側繞出去。
      const x = source.x;
      d = `M ${x} ${sy} C ${x - 56} ${sy}, ${x - 56} ${ty}, ${x} ${ty}`;
    }
    paths.push({ edge, d });
  }

  return { cards, paths, width: Math.max(width, CARD_WIDTH + MARGIN * 2), height: Math.max(top - COMPONENT_GAP + MARGIN, 0), isolated };
}

/** 白話說明一條連結。 */
export function describeRelation(edge, nameOf) {
  const source = nameOf(edge.sourceId), target = edge.missingTarget ? '（已不存在的資料表）' : nameOf(edge.targetId);
  if (edge.selfLink) return `每筆「${source}」可以在「${edge.field.label}」選另一筆「${source}」。`;
  if (edge.field.isDetail && !edge.missingTarget) {
    return `「${source}」是「${target}」的子表格：每筆「${target}」底下有多列，在它的表單裡直接填；刪除「${target}」時一起移到回收區。`;
  }
  return `每筆「${source}」在「${edge.field.label}」選一筆「${target}」；一筆「${target}」可以被多筆「${source}」連到，並在它的詳情下方列出。`;
}
