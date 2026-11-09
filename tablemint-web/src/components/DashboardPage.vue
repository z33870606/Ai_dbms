<script setup>
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { api } from '../api';
import { canManageSchema, confirmAction, loadTables, showToast, store } from '../store';
import { MAX_WIDGETS, widgetProblem } from '../dashboard';
import { recalledDashboard, rememberDashboard, updateDashboard } from '../dashboardSave';
import DashboardWidget from './DashboardWidget.vue';
import DashboardWidgetEditor from './DashboardWidgetEditor.vue';

// 工作區共用儀表板：所有成員可看；管理者的每個動作（加卡片、修改、排序、移除、改名）都直接保存。
// 別人剛改過時以最新版本重做一次（dashboardSave.updateDashboard）。
const emit = defineEmits(['create-table']);
const dashboards = ref([]), selectedId = ref(''), loading = ref(true), loadError = ref('');
const results = ref({}), computing = ref(false), revision = ref(0);
const saving = ref(false), editorTarget = ref(null), menuOpen = ref(false);
const nameDraft = ref(''), renaming = ref(false), nameInput = ref(null);
const canManage = computed(() => canManageSchema());
const selected = computed(() => dashboards.value.find(d => d.id === selectedId.value) || null);
const tableOf = id => store.tables.find(t => t.id === id) || null;

async function load(preferId = selectedId.value) {
  loading.value = true; loadError.value = '';
  try {
    const [list] = await Promise.all([api('/api/dashboards'), loadTables()]);
    dashboards.value = list;
    const wanted = preferId || recalledDashboard();
    selectedId.value = list.some(d => d.id === wanted) ? wanted : list[0]?.id || '';
    revision.value++;
  } catch (error) { loadError.value = error.message; }
  finally { loading.value = false; }
}

let seq = 0, timer;
// 一次送出整頁卡片；後端逐一計算，單一卡片失效只影響自己。指向已刪表或欄位的卡片不送出。
async function compute() {
  clearTimeout(timer);
  const current = ++seq, widgets = (selected.value?.widgets || []).filter(w => !widgetProblem(w, store.tables));
  if (!widgets.length) { results.value = {}; computing.value = false; return; }
  computing.value = true;
  try {
    const list = await api('/api/dashboards/data', { method: 'POST', body: { widgets } });
    if (current === seq) results.value = { ...results.value, ...Object.fromEntries(list.map(r => [r.widgetId, r])) };
  } catch (error) {
    if (current !== seq) return;
    results.value = Object.fromEntries(widgets.map(w => [w.id, { widgetId: w.id, errorCode: 'request_failed', error: error.message }]));
  } finally { if (current === seq) computing.value = false; }
}
watch(() => [JSON.stringify(selected.value?.widgets || []), revision.value], () => {
  ++seq; clearTimeout(timer); computing.value = true;
  timer = setTimeout(compute, 0);
});
onBeforeUnmount(() => { ++seq; clearTimeout(timer); });

function choose(event) {
  selectedId.value = event.target.value;
  rememberDashboard(selectedId.value);
}
function replace(saved) {
  dashboards.value = [...dashboards.value.filter(d => d.id !== saved.id), saved].sort((a, b) => a.name.localeCompare(b.name, 'zh-TW'));
  selectedId.value = saved.id; rememberDashboard(saved.id);
}
// 直接保存：change 收到最新的儀表板，回傳新的 { name, widgets }。
async function change(run, done = '') {
  const target = selected.value;
  if (!target || saving.value) return false;
  saving.value = true;
  try {
    replace(await updateDashboard(target.id, latest => run(latest)));
    if (done) showToast(done);
    return true;
  } catch (error) {
    if (error.status === 404) { showToast('這個儀表板已被刪除', 'error'); await load(''); }
    else { showToast(error.status === 409 ? '別人剛改過這個儀表板，已載入最新版本' : error.message, 'error'); await load(); }
    return false;
  } finally { saving.value = false; }
}

async function create() {
  if (saving.value) return;
  saving.value = true; menuOpen.value = false;
  try {
    const taken = new Set(dashboards.value.map(d => d.name));
    let name = dashboards.value.length ? '新儀表板' : '總覽';
    for (let i = 2; taken.has(name); i++) name = `新儀表板 ${i}`;
    replace(await api('/api/dashboards', { method: 'POST', body: { name, widgets: [] } }));
    editorTarget.value = { widget: null };
  } catch (error) { showToast(error.message, 'error'); }
  finally { saving.value = false; }
}
async function removeDashboard() {
  const target = selected.value;
  menuOpen.value = false;
  if (!target || !await confirmAction(`刪除「${target.name}」？`, '資料不受影響。', '刪除儀表板')) return;
  saving.value = true;
  try {
    const latest = await api(`/api/dashboards/${target.id}`);
    await api(`/api/dashboards/${target.id}?expectedVersion=${latest.version}`, { method: 'DELETE' });
    showToast('已刪除儀表板');
    await load('');
  } catch (error) { showToast(error.message, 'error'); await load(); }
  finally { saving.value = false; }
}

function startRename() {
  if (!canManage.value || !selected.value) return;
  nameDraft.value = selected.value.name; renaming.value = true;
  nextTick(() => nameInput.value?.select());
}
async function finishRename() {
  if (!renaming.value) return;
  renaming.value = false;
  const name = nameDraft.value.trim();
  if (!name || name === selected.value?.name) return;
  await change(latest => ({ name, widgets: latest.widgets }));
}

async function saveWidget(widget) {
  const ok = await change(latest => {
    const widgets = [...latest.widgets];
    const index = widgets.findIndex(w => w.id === widget.id);
    if (index >= 0) widgets.splice(index, 1, widget);
    else {
      if (widgets.length >= MAX_WIDGETS) throw new Error(`最多 ${MAX_WIDGETS} 張卡片`);
      widgets.push(widget);
    }
    return { name: latest.name, widgets };
  });
  if (ok) editorTarget.value = null;
}
function move(widget, delta) {
  change(latest => {
    const widgets = [...latest.widgets];
    const index = widgets.findIndex(w => w.id === widget.id), target = index + delta;
    if (index < 0 || target < 0 || target >= widgets.length) return { name: latest.name, widgets };
    [widgets[index], widgets[target]] = [widgets[target], widgets[index]];
    return { name: latest.name, widgets };
  });
}
async function removeWidget(widget) {
  if (!await confirmAction(`移除「${widget.title}」？`, '', '移除')) return;
  change(latest => ({ name: latest.name, widgets: latest.widgets.filter(w => w.id !== widget.id) }));
}

function closeMenu(event) { if (!event.target.closest?.('.dash-more')) menuOpen.value = false; }
watch(menuOpen, open => { if (open) window.addEventListener('mousedown', closeMenu); else window.removeEventListener('mousedown', closeMenu); });
onBeforeUnmount(() => window.removeEventListener('mousedown', closeMenu));

defineExpose({ hasDraft: () => false, isBusy: () => saving.value, allowUnload: () => {} });
onMounted(() => load());
</script>
<template>
  <section class="dash" aria-label="儀表板">
    <header class="dash-toolbar">
      <label v-if="dashboards.length > 1 && !renaming" class="dash-picker"><span class="visually-hidden">儀表板</span>
        <select class="form-select" :value="selectedId" aria-label="儀表板" @change="choose"><option v-for="d in dashboards" :key="d.id" :value="d.id">{{ d.name }}</option></select>
      </label>
      <h2 v-else-if="selected && !renaming" class="h5 mb-0">{{ selected.name }}</h2>
      <form v-if="renaming" class="dash-name" @submit.prevent="finishRename">
        <input ref="nameInput" v-model="nameDraft" class="form-control" maxlength="100" aria-label="儀表板名稱" @blur="finishRename" @keydown.esc="renaming = false">
      </form>
      <div class="dash-toolbar-actions">
        <span v-if="saving" class="dash-draft-note" role="status">儲存中…</span>
        <button type="button" class="btn btn-outline-secondary" :disabled="loading || computing" @click="load()">{{ computing ? '計算中…' : '重新整理' }}</button>
        <template v-if="canManage && selected">
          <button type="button" class="btn btn-mint" :disabled="saving || selected.widgets.length >= MAX_WIDGETS || !store.tables.length" @click="editorTarget = { widget: null }">＋ 新增卡片</button>
          <div class="dash-more">
            <button type="button" class="btn btn-outline-secondary" aria-haspopup="menu" :aria-expanded="String(menuOpen)" aria-label="儀表板選單" @click="menuOpen = !menuOpen">⋯</button>
            <div v-if="menuOpen" class="grid-add-menu dash-menu" role="menu" @keydown.esc="menuOpen = false">
              <button type="button" role="menuitem" @click="menuOpen = false; startRename()">改名稱</button>
              <button type="button" role="menuitem" @click="create">新增儀表板</button>
              <button type="button" role="menuitem" class="text-danger" @click="removeDashboard">刪除這個儀表板</button>
            </div>
          </div>
        </template>
      </div>
    </header>

    <p v-if="loading" class="dash-state" role="status">讀取中…</p>
    <div v-else-if="loadError" class="alert alert-danger" role="alert">
      無法讀取儀表板：{{ loadError }} <button type="button" class="btn btn-link" @click="load()">重試</button>
    </div>
    <div v-else-if="!selected" class="home-panel dash-empty">
      <template v-if="canManage">
        <button v-if="store.tables.length" type="button" class="btn btn-mint" :disabled="saving" @click="create">建立儀表板</button>
        <template v-else><p>請先建立資料表。</p><button type="button" class="btn btn-mint" @click="emit('create-table')">建立與範本</button></template>
      </template>
      <p v-else>還沒有儀表板。</p>
    </div>
    <template v-else>
      <div v-if="!selected.widgets.length" class="home-panel dash-empty">
        <button v-if="canManage" type="button" class="btn btn-mint" @click="editorTarget = { widget: null }">＋ 新增卡片</button>
        <p v-else>這個儀表板還沒有卡片。</p>
      </div>
      <div v-else class="dash-grid">
        <DashboardWidget v-for="(widget, i) in selected.widgets" :key="widget.id" :widget="widget" :table="tableOf(widget.tableId)"
          :result="results[widget.id]" :loading="computing && !results[widget.id]" :problem="widgetProblem(widget, store.tables)" @retry="compute">
          <template v-if="canManage" #actions>
            <div class="dash-card-actions">
              <button type="button" class="btn btn-sm btn-light" :aria-label="`修改「${widget.title}」`" title="修改" :disabled="saving" @click="editorTarget = { widget }">✎</button>
              <button type="button" class="btn btn-sm btn-light" :aria-label="`將「${widget.title}」往前移`" title="往前" :disabled="saving || i === 0" @click="move(widget, -1)">↑</button>
              <button type="button" class="btn btn-sm btn-light" :aria-label="`將「${widget.title}」往後移`" title="往後" :disabled="saving || i === selected.widgets.length - 1" @click="move(widget, 1)">↓</button>
              <button type="button" class="btn btn-sm btn-light" :aria-label="`移除「${widget.title}」`" title="移除" :disabled="saving" @click="removeWidget(widget)">×</button>
            </div>
          </template>
        </DashboardWidget>
      </div>
    </template>

    <DashboardWidgetEditor v-if="editorTarget" :widget="editorTarget.widget" :saving="saving" :default-table-id="selected?.widgets.at(-1)?.tableId || ''" @apply="saveWidget" @close="editorTarget = null" />
  </section>
</template>
