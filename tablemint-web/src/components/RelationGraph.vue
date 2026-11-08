<script setup>
import { computed, nextTick, onMounted, ref, watch } from 'vue';
import { canManageSchema, loadTables, store } from '../store';
import { buildRelations, describeRelation, layoutRelations, neighborIds } from '../relationGraph';

const props = defineProps({ focusId: { type: String, default: '' } });
const emit = defineEmits(['open-table', 'add-link', 'add-detail', 'field-settings', 'create']);

const loading = ref(false), error = ref('');
const search = ref(''), onlyRelated = ref(false), searchMiss = ref(false);
const selected = ref(props.focusId ? { kind: 'table', id: props.focusId } : null);
const canvas = ref(null), detail = ref(null);

const relations = computed(() => buildRelations(store.tables));
const nodeOf = id => relations.value.nodes.find(node => node.id === id) || null;
const nameOf = id => nodeOf(id)?.name || '（已不存在的資料表）';
const selectedNode = computed(() => selected.value?.kind === 'table' ? nodeOf(selected.value.id) : null);
const selectedEdge = computed(() => selected.value?.kind === 'link'
  ? relations.value.edges.find(edge => edge.id === selected.value.id) || null : null);
const focusTableId = computed(() => selectedNode.value?.id || selectedEdge.value?.sourceId || '');
const visibleIds = computed(() => onlyRelated.value && focusTableId.value ? neighborIds(relations.value, focusTableId.value) : null);
const layout = computed(() => layoutRelations(relations.value, visibleIds.value));
const related = computed(() => {
  if (selectedNode.value) return neighborIds(relations.value, selectedNode.value.id);
  if (selectedEdge.value) return new Set([selectedEdge.value.sourceId, selectedEdge.value.targetId]);
  return null;
});
const term = computed(() => search.value.trim().toLocaleLowerCase());
const matches = node => !!term.value && (node.name || '').toLocaleLowerCase().includes(term.value);
const placed = computed(() => relations.value.nodes.filter(node => layout.value.cards[node.id]));
const isolated = computed(() => layout.value.isolated.map(nodeOf).filter(Boolean));
const canManage = computed(() => canManageSchema());

// 選取的表或連結被刪除（例如在別的分頁）時，清掉選取，不顯示失效詳情。
watch(relations, () => {
  if (selected.value && !selectedNode.value && !selectedEdge.value) selected.value = null;
});
watch(() => props.focusId, id => { if (id) { selected.value = { kind: 'table', id }; reveal(id); } });

async function refresh() {
  loading.value = true; error.value = '';
  try { await loadTables(); }
  catch (caught) { error.value = caught.message; }
  finally { loading.value = false; }
}
onMounted(async () => {
  await refresh();
  if (props.focusId) reveal(props.focusId);
});

// 讓選取的表與直接相連的表一起出現在畫面中央；已經都看得到時不捲動，避免點選時畫面跳動。
async function reveal(id) {
  await nextTick();
  const box = canvas.value;
  const cards = [...neighborIds(relations.value, id)].map(item => layout.value.cards[item]).filter(Boolean);
  if (!box || !cards.length) return;
  const left = Math.min(...cards.map(card => card.x)), top = Math.min(...cards.map(card => card.y));
  const right = Math.max(...cards.map(card => card.x + card.w)), bottom = Math.max(...cards.map(card => card.y + card.h));
  const visible = left >= box.scrollLeft && top >= box.scrollTop
    && right <= box.scrollLeft + box.clientWidth && bottom <= box.scrollTop + box.clientHeight;
  if (visible) return;
  const focus = layout.value.cards[id];
  const centerX = right - left <= box.clientWidth ? (left + right) / 2 : focus.x + focus.w / 2;
  const centerY = bottom - top <= box.clientHeight ? (top + bottom) / 2 : focus.y + focus.h / 2;
  box.scrollTo({ left: Math.max(centerX - box.clientWidth / 2, 0), top: Math.max(centerY - box.clientHeight / 2, 0), behavior: 'smooth' });
}
// 選取改變、或新增連結後版面重排時，讓選取的表保持在畫面內。
watch(() => [focusTableId.value, layout.value], ([id]) => { if (id) reveal(id); });
function selectTable(id) { selected.value = { kind: 'table', id }; }
function selectLink(id) { selected.value = { kind: 'link', id }; }
function clearSelection() { selected.value = null; }
function findTable() {
  const found = relations.value.nodes.find(matches);
  searchMiss.value = !found;
  if (!found) return;
  selectTable(found.id);
  if (layout.value.cards[found.id]) reveal(found.id);
  else detail.value?.focus();
}
watch(search, () => { searchMiss.value = false; });

function cardStyle(card) {
  return { left: `${card.x}px`, top: `${card.y}px`, width: `${card.w}px`, height: `${card.h}px` };
}
function cardClass(node) {
  return {
    selected: selectedNode.value?.id === node.id,
    related: !!related.value?.has(node.id) && selectedNode.value?.id !== node.id,
    // 有選取時以選取的關係為準；沒有選取時才依搜尋文字淡化。
    dim: related.value ? !related.value.has(node.id) : (!!term.value && !matches(node)),
    match: matches(node),
  };
}
function pathClass(edge) {
  const active = selectedEdge.value?.id === edge.id
    || (!!selectedNode.value && (edge.sourceId === selectedNode.value.id || edge.targetId === selectedNode.value.id));
  return { active, dim: !!selected.value && !active, detail: !!edge.field.isDetail };
}
const summary = computed(() => {
  const linked = relations.value.edges.length;
  return `${relations.value.nodes.length} 張資料表、${linked} 個連結`;
});
</script>

<template>
  <section class="rg" aria-label="資料關聯圖" @keydown.esc="clearSelection">
    <header class="rg-toolbar">
      <form class="rg-search" role="search" @submit.prevent="findTable">
        <input v-model="search" type="search" class="form-control" aria-label="尋找資料表" placeholder="尋找資料表，按 Enter 定位">
      </form>
      <label class="required-check">
        <input v-model="onlyRelated" type="checkbox" :disabled="!focusTableId">
        <span>只顯示選取表的相關表</span>
      </label>
      <span class="rg-summary">{{ summary }}</span>
      <button class="btn btn-outline-secondary ms-auto" type="button" :disabled="loading" @click="refresh">{{ loading ? '讀取中…' : '重新整理' }}</button>
    </header>
    <p v-if="searchMiss" class="small text-danger mb-0" role="status">找不到名稱含「{{ search.trim() }}」的資料表。</p>
    <div v-if="error" class="alert alert-danger" role="alert">
      無法讀取資料表：{{ error }}
      <button type="button" class="btn btn-link" @click="refresh">重試</button>
    </div>
    <details class="context-help">
      <summary>怎麼看這張圖</summary>
      <p>每張卡片是一張資料表。左邊是被選擇的一方（例如客戶），右邊是連過去的一方（例如訂單）：每筆訂單選一筆客戶，一位客戶可以有多筆訂單。
        卡片裡的「↗」是本表的連結欄位，「▤」是底下的子表格（綠色粗線），「Σ」是加總或筆數欄位。點選卡片或連結可在右側查看詳情、開啟資料表或新增連結。</p>
    </details>

    <div v-if="!loading && !error && !store.tables.length" class="home-panel rg-empty">
      <p class="home-empty">這個工作區還沒有資料表。</p>
      <button v-if="canManage" type="button" class="btn btn-mint" @click="emit('create')">建立與範本</button>
      <p v-else class="home-empty">請聯絡管理者建立。</p>
    </div>

    <div v-else-if="store.tables.length" class="rg-body">
      <div class="rg-main">
        <div v-if="!placed.length" class="home-panel rg-empty">
          <p class="home-empty">資料表之間還沒有連結。在下方選一張表，按「新增連結」連到另一張表，例如讓「訂單」選擇「客戶」。</p>
        </div>
        <div v-else ref="canvas" class="rg-canvas" tabindex="-1" @click.self="clearSelection">
          <div class="rg-stage" :style="{ width: `${layout.width}px`, height: `${layout.height}px` }" @click.self="clearSelection">
            <svg class="rg-lines" :width="layout.width" :height="layout.height" aria-hidden="true">
              <defs>
                <marker id="rg-arrow" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
                  <path d="M 0 0 L 10 5 L 0 10 z" class="rg-arrow" />
                </marker>
              </defs>
              <g v-for="path in layout.paths" :key="path.edge.id" class="rg-path" :class="pathClass(path.edge)" @click="selectLink(path.edge.id)">
                <path :d="path.d" class="rg-hit" />
                <path :d="path.d" class="rg-line" :marker-end="path.edge.field.isDetail ? undefined : 'url(#rg-arrow)'" />
              </g>
            </svg>
            <div v-for="node in placed" :key="node.id" class="rg-card" :class="cardClass(node)" :style="cardStyle(layout.cards[node.id])">
              <button class="rg-card-head" type="button" :title="node.name" :aria-pressed="selectedNode?.id === node.id"
                :aria-label="`${node.name}，${node.fieldCount} 個欄位`" @click="selectTable(node.id)" @dblclick="emit('open-table', node.id)">
                <b>{{ node.name }}</b><small v-if="node.parentIds.length" class="rg-child-tag">{{ nameOf(node.parentIds[0]) }}的子表格</small><small v-else>{{ node.fieldCount }} 個欄位</small>
              </button>
              <button v-for="row in layout.cards[node.id].rows" :key="`${row.kind}-${row.field?.id || row.edge.id}`" class="rg-row" type="button"
                :class="{ active: selectedEdge?.id === row.edge.id }" :aria-pressed="selectedEdge?.id === row.edge.id"
                :title="row.kind === 'link' ? `${row.edge.field.label} → ${nameOf(row.edge.targetId)}` : row.kind === 'child' ? `子表格：${nameOf(row.edge.sourceId)}` : `${row.field.label}（統計 ${nameOf(row.edge.sourceId)}）`"
                :aria-label="row.kind === 'link' ? `連結 ${row.edge.field.label}，連到 ${nameOf(row.edge.targetId)}` : row.kind === 'child' ? `子表格 ${nameOf(row.edge.sourceId)}` : `統計 ${row.field.label}，來自 ${nameOf(row.edge.sourceId)}`"
                @click="selectLink(row.edge.id)">
                <template v-if="row.kind === 'link'">
                  <span class="rg-icon" aria-hidden="true">↗</span>
                  <span class="rg-row-label">{{ row.edge.field.label }}</span>
                  <small :class="{ 'text-danger': row.edge.missingTarget }">{{ row.edge.selfLink ? '本表' : nameOf(row.edge.targetId) }}</small>
                </template>
                <template v-else-if="row.kind === 'child'">
                  <span class="rg-icon" aria-hidden="true">▤</span>
                  <span class="rg-row-label">{{ nameOf(row.edge.sourceId) }}</span>
                  <small>子表格</small>
                </template>
                <template v-else>
                  <span class="rg-icon" aria-hidden="true">Σ</span>
                  <span class="rg-row-label">{{ row.field.label }}</span>
                  <small>{{ nameOf(row.edge.sourceId) }}</small>
                </template>
              </button>
            </div>
          </div>
        </div>

        <details v-if="isolated.length" class="home-panel rg-isolated" :open="isolated.length <= 12 || !placed.length">
          <summary>尚未連結的資料表（{{ isolated.length }}）</summary>
          <div class="rg-chips">
            <button v-for="node in isolated" :key="node.id" type="button" class="rg-chip" :class="{ selected: selectedNode?.id === node.id, match: matches(node) }"
              :aria-pressed="selectedNode?.id === node.id" @click="selectTable(node.id)">{{ node.name }}</button>
          </div>
        </details>
      </div>

      <aside ref="detail" class="home-panel rg-detail" tabindex="-1" aria-live="polite" aria-label="關聯詳情">
        <template v-if="selectedNode">
          <h2 class="h5">{{ selectedNode.name }}</h2>
          <p class="small text-secondary">{{ selectedNode.fieldCount }} 個欄位</p>
          <div class="rg-actions">
            <button type="button" class="btn btn-mint" @click="emit('open-table', selectedNode.id)">開啟資料表</button>
            <button v-if="canManage" type="button" class="btn btn-outline-secondary" @click="emit('add-link', selectedNode.id)">＋ 新增連結</button>
            <button v-if="canManage" type="button" class="btn btn-outline-secondary" @click="emit('add-detail', selectedNode.id)">＋ 建立子表格</button>
          </div>
          <h3 class="rg-subhead">連到其他資料表</h3>
          <ul class="rg-list">
            <li v-for="edge in selectedNode.outgoing" :key="edge.id">
              <button type="button" class="btn btn-link" @click="selectLink(edge.id)">{{ edge.field.label }} → {{ edge.selfLink ? '本表' : nameOf(edge.targetId) }}</button>
            </li>
            <li v-if="!selectedNode.outgoing.length" class="text-secondary">沒有。</li>
          </ul>
          <h3 class="rg-subhead">被這些資料表連到</h3>
          <ul class="rg-list">
            <li v-for="edge in selectedNode.incoming" :key="edge.id">
              <button type="button" class="btn btn-link" @click="selectLink(edge.id)">{{ nameOf(edge.sourceId) }} 的「{{ edge.field.label }}」</button>
            </li>
            <li v-if="!selectedNode.incoming.length" class="text-secondary">沒有。</li>
          </ul>
        </template>

        <template v-else-if="selectedEdge">
          <h2 class="h5">{{ nameOf(selectedEdge.sourceId) }}．{{ selectedEdge.field.label }}</h2>
          <p class="small">{{ describeRelation(selectedEdge, nameOf) }}</p>
          <p v-if="selectedEdge.missingTarget" class="alert alert-warning small py-2" role="alert">連結的資料表已不存在，這個欄位無法再選擇資料。可以在欄位設定刪除它。</p>
          <h3 class="rg-subhead">自動帶入的欄位</h3>
          <ul class="rg-list">
            <li v-for="field in selectedEdge.lookups" :key="field.id">{{ field.label }}</li>
            <li v-if="!selectedEdge.lookups.length" class="text-secondary">沒有。</li>
          </ul>
          <h3 class="rg-subhead">「{{ nameOf(selectedEdge.targetId) }}」上的統計</h3>
          <ul class="rg-list">
            <li v-for="field in selectedEdge.rollups" :key="field.id">{{ field.label }}</li>
            <li v-if="!selectedEdge.rollups.length" class="text-secondary">沒有。</li>
          </ul>
          <div class="rg-actions">
            <button type="button" class="btn btn-mint" @click="emit('open-table', selectedEdge.sourceId)">開啟「{{ nameOf(selectedEdge.sourceId) }}」</button>
            <button v-if="!selectedEdge.missingTarget && !selectedEdge.selfLink" type="button" class="btn btn-outline-secondary" @click="emit('open-table', selectedEdge.targetId)">開啟「{{ nameOf(selectedEdge.targetId) }}」</button>
            <button v-if="canManage" type="button" class="btn btn-outline-secondary" @click="emit('field-settings', { tableId: selectedEdge.sourceId, fieldId: selectedEdge.field.id })">連結欄位設定</button>
          </div>
        </template>

        <template v-else>
          <h2 class="h5">關聯詳情</h2>
          <p class="small text-secondary mb-0">點選資料表或連結，查看它和哪些表有關、開啟資料表{{ canManage ? '或新增連結' : '' }}。</p>
        </template>
      </aside>
    </div>
  </section>
</template>
