<script setup>
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { api } from '../api';
import { canManageSchema, confirmAction, loadTables, showToast, store } from '../store';
import { useDraftGuard } from '../useDraftGuard';
import { draftSnapshot, MAX_WIDGETS, moveItem, widgetProblem } from '../dashboard';
import DashboardWidget from './DashboardWidget.vue';
import DashboardWidgetEditor from './DashboardWidgetEditor.vue';

// 工作區共用儀表板：所有成員可看；管理者在同一頁切換到編輯，改完按「儲存儀表板」才寫入。
const emit = defineEmits(['create-table']);
const dashboards = ref([]), selectedId = ref(''), loading = ref(true), loadError = ref('');
const results = ref({}), computing = ref(false), revision = ref(0);
const draft = ref(null), saving = ref(false), saveError = ref(''), conflict = ref(''), editorTarget = ref(null);
const canManage = computed(() => canManageSchema());
const memoryKey = () => `tablemint_dashboard_${store.currentWorkspaceId || 'local'}`;
const selected = computed(() => dashboards.value.find(d => d.id === selectedId.value) || null);
const shown = computed(() => draft.value || selected.value);
const tableOf = id => store.tables.find(t => t.id === id) || null;
const guard = useDraftGuard(() => draftSnapshot(draft.value), saving);
guard.markSaved();

function remember(id) { try { localStorage.setItem(memoryKey(), id); } catch { /* 私密模式等情況下不記住，不影響使用 */ } }
function recalled() { try { return localStorage.getItem(memoryKey()) || ''; } catch { return ''; } }

async function load(preferId = selectedId.value) {
  loading.value = true; loadError.value = '';
  try {
    const [list] = await Promise.all([api('/api/dashboards'), loadTables()]);
    dashboards.value = list;
    const wanted = preferId || recalled();
    selectedId.value = list.some(d => d.id === wanted) ? wanted : list[0]?.id || '';
    revision.value++; // 重新整理時即使設定沒變也要重算
  } catch (error) { loadError.value = error.message; }
  finally { loading.value = false; }
}

let seq = 0, timer;
// 一次送出整頁元件；後端逐一計算，單一元件失效只影響自己。指向已刪表或欄位的元件不送出。
async function compute() {
  clearTimeout(timer);
  const current = ++seq, widgets = (shown.value?.widgets || []).filter(w => !widgetProblem(w, store.tables));
  if (!widgets.length) { results.value = {}; computing.value = false; return; }
  computing.value = true;
  try {
    const list = await api('/api/dashboards/data', { method: 'POST', body: { widgets } });
    if (current === seq) results.value = Object.fromEntries(list.map(r => [r.widgetId, r]));
  } catch (error) {
    if (current !== seq) return;
    results.value = Object.fromEntries(widgets.map(w => [w.id, { widgetId: w.id, errorCode: 'request_failed', error: error.message }]));
    showToast(`無法計算儀表板：${error.message}`, 'error');
  } finally { if (current === seq) computing.value = false; }
}
watch(() => [JSON.stringify(shown.value?.widgets || []), revision.value], () => {
  ++seq; clearTimeout(timer); computing.value = true;
  timer = setTimeout(compute, draft.value ? 300 : 0);
});
onBeforeUnmount(() => { ++seq; clearTimeout(timer); });

function choose(event) {
  selectedId.value = event.target.value;
  remember(selectedId.value);
}
function startEdit() {
  draft.value = JSON.parse(JSON.stringify({ id: selected.value.id, name: selected.value.name, widgets: selected.value.widgets, version: selected.value.version }));
  guard.markSaved(); saveError.value = ''; conflict.value = '';
}
function startNew() {
  draft.value = { id: null, name: '新儀表板', widgets: [], version: 0 };
  guard.markSaved(); saveError.value = ''; conflict.value = '';
}
async function cancelEdit() {
  if (saving.value) return;
  if (guard.hasDraft() && !await confirmAction('放棄儀表板的修改？', '尚未儲存的元件與排序都會放棄，已保存的儀表板不受影響。', '放棄修改')) return;
  draft.value = null; guard.markSaved(); saveError.value = ''; conflict.value = '';
}
async function save(asNew = false) {
  if (saving.value || !draft.value) return;
  const name = draft.value.name.trim();
  if (!name) { saveError.value = '請填寫儀表板名稱。'; return; }
  saving.value = true; saveError.value = '';
  const body = { name: asNew && draft.value.id ? `${name} 副本`.slice(0, 100) : name, widgets: draft.value.widgets, expectedVersion: draft.value.version };
  try {
    const saved = draft.value.id && !asNew
      ? await api(`/api/dashboards/${draft.value.id}`, { method: 'PUT', body })
      : await api('/api/dashboards', { method: 'POST', body });
    draft.value = null; guard.markSaved(); conflict.value = '';
    // 重新取清單：另存副本時，原儀表板可能剛被別人改名，不能沿用舊資料。
    try { dashboards.value = await api('/api/dashboards'); }
    catch { dashboards.value = [...dashboards.value.filter(d => d.id !== saved.id), saved].sort((a, b) => a.name.localeCompare(b.name, 'zh-TW')); }
    selectedId.value = saved.id; remember(saved.id);
    showToast(asNew ? `已另存為「${saved.name}」` : '已儲存儀表板');
  } catch (error) {
    if (error.status === 409 || error.body?.code === 'dashboard_not_found') {
      conflict.value = error.status === 409 ? '其他管理者剛修改或刪除了這個儀表板。' : '這個儀表板已被刪除。';
    } else saveError.value = error.message;
  } finally { saving.value = false; }
}
async function reloadLatest() {
  if (!await confirmAction('載入最新版本？', '你在這次編輯中的修改會放棄。', '放棄修改並載入')) return;
  draft.value = null; guard.markSaved(); conflict.value = '';
  await load();
}
async function remove() {
  const target = selected.value;
  if (!target || !await confirmAction(`刪除「${target.name}」？`, '所有成員都將看不到這個儀表板。資料表與資料不受影響。', '刪除儀表板')) return;
  saving.value = true;
  try {
    await api(`/api/dashboards/${target.id}?expectedVersion=${target.version}`, { method: 'DELETE' });
    draft.value = null; guard.markSaved();
    showToast('已刪除儀表板');
    await load('');
  } catch (error) {
    saveError.value = error.status === 409 ? '這個儀表板剛被其他管理者修改，請先載入最新版本再決定是否刪除。' : error.message;
  } finally { saving.value = false; }
}

function applyWidget(widget) {
  const list = draft.value.widgets, index = list.findIndex(w => w.id === widget.id);
  if (index >= 0) list.splice(index, 1, widget); else list.push(widget);
  editorTarget.value = null;
}
function move(index, delta) { draft.value.widgets = moveItem(draft.value.widgets, index, delta); }
async function removeWidget(index) {
  const widget = draft.value.widgets[index];
  if (await confirmAction(`移除「${widget.title}」？`, '儲存儀表板後才會生效。', '移除元件')) draft.value.widgets.splice(index, 1);
}

defineExpose({ hasDraft: guard.hasDraft, isBusy: () => saving.value, allowUnload: guard.allowUnload });
onMounted(() => load());
</script>
<template>
  <section class="dash" aria-label="儀表板">
    <header class="dash-toolbar">
      <template v-if="draft">
        <label class="dash-name">儀表板名稱 <input v-model="draft.name" class="form-control" maxlength="100" required :disabled="saving"></label>
        <span class="dash-draft-note" role="status">{{ guard.hasDraft() ? '有未儲存的修改' : '編輯中' }}</span>
        <div class="dash-toolbar-actions">
          <button type="button" class="btn btn-outline-secondary" :disabled="saving || draft.widgets.length >= MAX_WIDGETS || !store.tables.length" @click="editorTarget = { widget: null }">新增元件</button>
          <button type="button" class="btn btn-link" :disabled="saving" @click="cancelEdit">取消</button>
          <button type="button" class="btn btn-mint" :disabled="saving || !!conflict" @click="save()">{{ saving ? '儲存中…' : '儲存儀表板' }}</button>
        </div>
      </template>
      <template v-else>
        <label v-if="dashboards.length > 1" class="dash-picker">儀表板
          <select class="form-select" :value="selectedId" @change="choose"><option v-for="d in dashboards" :key="d.id" :value="d.id">{{ d.name }}</option></select>
        </label>
        <h2 v-else-if="selected" class="h5 mb-0">{{ selected.name }}</h2>
        <div class="dash-toolbar-actions">
          <button type="button" class="btn btn-outline-secondary" :disabled="loading || computing" @click="load()">{{ computing ? '計算中…' : '重新整理' }}</button>
          <template v-if="canManage">
            <button v-if="selected" type="button" class="btn btn-mint" :disabled="loading" @click="startEdit">編輯儀表板</button>
            <button v-if="dashboards.length" type="button" class="btn btn-outline-secondary" :disabled="loading" @click="startNew">新增儀表板</button>
          </template>
        </div>
      </template>
    </header>

    <div v-if="conflict" class="alert alert-warning" role="alert">
      <p class="mb-2">{{ conflict }}你的修改仍保留在畫面上，尚未儲存。</p>
      <button type="button" class="btn btn-outline-secondary btn-sm me-2" :disabled="saving" @click="save(true)">另存為新儀表板</button>
      <button type="button" class="btn btn-outline-danger btn-sm" :disabled="saving" @click="reloadLatest">放棄我的修改並載入最新</button>
    </div>
    <p v-if="saveError" class="alert alert-danger" role="alert">{{ saveError }}</p>

    <p v-if="loading" class="dash-state" role="status">讀取儀表板…</p>
    <div v-else-if="loadError" class="alert alert-danger" role="alert">
      無法讀取儀表板：{{ loadError }} <button type="button" class="btn btn-link" @click="load()">重試</button>
    </div>
    <div v-else-if="!shown" class="home-panel dash-empty">
      <template v-if="canManage">
        <p>還沒有儀表板。把常看的數字（例如未完成工單、本月訂單金額）集中在一頁，所有成員打開就能看到。</p>
        <button v-if="store.tables.length" type="button" class="btn btn-mint" @click="startNew">建立第一個儀表板</button>
        <template v-else><p>請先建立資料表。</p><button type="button" class="btn btn-mint" @click="emit('create-table')">建立與範本</button></template>
      </template>
      <p v-else>管理者尚未建立儀表板。</p>
    </div>
    <template v-else>
      <p v-if="draft" class="small text-secondary mb-0">數字是目前全部資料的即時計算結果。用「上移／下移」調整順序，用「修改」換大小或條件。</p>
      <div v-if="!shown.widgets.length" class="home-panel dash-empty">
        <p v-if="draft">按「新增元件」加入第一個數字卡或長條圖。</p>
        <p v-else>這個儀表板還沒有元件。<template v-if="canManage">按「編輯儀表板」開始加入。</template></p>
      </div>
      <div v-else class="dash-grid">
        <DashboardWidget v-for="(widget, i) in shown.widgets" :key="widget.id" :widget="widget" :table="tableOf(widget.tableId)"
          :result="results[widget.id]" :loading="computing && !results[widget.id]" :problem="widgetProblem(widget, store.tables)" @retry="compute">
          <template v-if="draft" #actions>
            <div class="dash-card-actions">
              <button type="button" class="btn btn-sm btn-outline-secondary" :aria-label="`修改「${widget.title}」`" @click="editorTarget = { widget }">修改</button>
              <button type="button" class="btn btn-sm btn-outline-secondary" :aria-label="`將「${widget.title}」上移`" :disabled="i === 0" @click="move(i, -1)">↑</button>
              <button type="button" class="btn btn-sm btn-outline-secondary" :aria-label="`將「${widget.title}」下移`" :disabled="i === shown.widgets.length - 1" @click="move(i, 1)">↓</button>
              <button type="button" class="btn btn-sm btn-outline-danger" :aria-label="`移除「${widget.title}」`" @click="removeWidget(i)">移除</button>
            </div>
          </template>
        </DashboardWidget>
      </div>
      <div v-if="draft && draft.id" class="dash-danger-zone">
        <button type="button" class="btn btn-outline-danger btn-sm" :disabled="saving" @click="remove">刪除這個儀表板</button>
      </div>
    </template>

    <DashboardWidgetEditor v-if="editorTarget" :widget="editorTarget.widget" :default-table-id="draft?.widgets.at(-1)?.tableId || ''" @apply="applyWidget" @close="editorTarget = null" />
  </section>
</template>
