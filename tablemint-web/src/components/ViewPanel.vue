<script setup>
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue';
import { api } from '../api';
import { canEditRecords, confirmAction, displayFieldOf } from '../store';
import LinkPicker from './LinkPicker.vue';
import PopoverPanel from './PopoverPanel.vue';
import { operators, operatorNames, readyDefinition } from '../viewQuery';

// 檢視：篩選、排序、醒目顯示與顯示欄位。改了畫面立刻跟著變（像 Excel 的篩選），要留給大家用才「存成檢視」。
// 「全部資料」的顯示欄位是個人設定（存此瀏覽器，改了就存）；選了已存的檢視時，欄位跟著檢視走。
const props = defineProps({
  table: { type: Object, required: true },
  defaultIds: { type: Array, default: () => [] }, // 「全部資料」時的個人顯示欄位（依順序）
});
const emit = defineEmits(['apply', 'personal-ids']);
const views = ref([]), selected = ref(''), version = ref(0);
const filters = ref([]), sorts = ref([]), ids = ref([]), formats = ref([]);
// 簽核狀態篩選（後端篩選）：空字串＝不限。
const approvalState = ref('');
const approvalOptions = [['draft', '草稿'], ['pending', '待審'], ['approved', '已核准'], ['rejected', '已退回']];
const approvalPart = () => approvalState.value ? { approvalStates: [approvalState.value] } : {};
// 打開的設定：'' | 'filter' | 'sort' | 'columns'（顯示欄位與醒目顯示）。
const section = ref(''), busy = ref(false), error = ref(''), conflict = ref(false);
const naming = ref(false), newName = ref(''), nameInput = ref(null);
const baseline = ref('');
const fields = computed(() => props.table.fields.filter(f => f.isActive));
const queryFields = computed(() => fields.value.filter(f => f.type !== 'lookup'));
const numberFields = computed(() => queryFields.value.filter(f => ['number', 'formula'].includes(f.type)));
const field = id => fields.value.find(f => f.id === id);
const current = computed(() => views.value.find(v => v.id === selected.value) || null);
const canSave = computed(() => canEditRecords());

// 只有條件（與已存檢視的欄位）算「改過」；「全部資料」的個人欄位不算。
const readyFormats = () => formats.value.filter(f => f.threshold !== '' && f.threshold != null && Number.isFinite(Number(f.threshold)))
  .map(f => ({ fieldId: f.fieldId, operator: f.operator, threshold: Number(f.threshold) }));
const snapshot = () => {
  const ready = readyDefinition(filters.value, sorts.value, ids.value, fields.value);
  return JSON.stringify({ filters: ready.filters, sorts: ready.sorts, formats: readyFormats(), approval: approvalState.value, ids: selected.value ? ready.visibleFieldIds : null });
};
const changed = computed(() => baseline.value !== snapshot());
const filterCount = computed(() => readyDefinition(filters.value, [], [], fields.value).filters.length + (approvalState.value ? 1 : 0));
const sectionTitles = { filter: '篩選', sort: '排序', columns: '顯示欄位' };

function setState(view) {
  filters.value = JSON.parse(JSON.stringify(view?.definition.filters || []));
  sorts.value = JSON.parse(JSON.stringify(view?.definition.sorts || []));
  formats.value = JSON.parse(JSON.stringify(view?.definition.formats || []));
  approvalState.value = view?.definition.approvalStates?.[0] || '';
  ids.value = view ? [...(view.definition.visibleFieldIds || fields.value.map(f => f.id))] : [...props.defaultIds];
  baseline.value = snapshot();
}
async function load() {
  busy.value = true; error.value = '';
  try { views.value = await api(`/api/tables/${props.table.id}/views`); return true; }
  catch (caught) { error.value = caught.message; return false; }
  finally { busy.value = false; }
}
function choose(id) {
  selected.value = views.value.some(v => v.id === id) ? id : '';
  error.value = ''; conflict.value = false; naming.value = false;
  setState(current.value);
  applyNow();
}

// 套用：不完整的條件（還沒填值）先略過，填好就生效。
function applyNow() {
  clearTimeout(timer);
  const definition = readyDefinition(filters.value, sorts.value, ids.value, fields.value);
  const highlights = readyFormats();
  const plain = !selected.value && !definition.filters.length && !definition.sorts.length && !highlights.length && !approvalState.value;
  emit('apply', plain ? null : { ...definition, formats: highlights, ...approvalPart() });
}
let timer = 0;
watch([filters, sorts, formats, approvalState], () => { clearTimeout(timer); timer = setTimeout(applyNow, 300); }, { deep: true });
watch(ids, () => {
  if (!selected.value) emit('personal-ids', [...ids.value]);
  applyNow();
}, { deep: true });
watch(() => props.defaultIds.join(','), () => {
  if (selected.value || props.defaultIds.join(',') === ids.value.join(',')) return;
  ids.value = [...props.defaultIds];
});
onBeforeUnmount(() => clearTimeout(timer));

function revert() { setState(current.value); applyNow(); }
function startNaming() {
  naming.value = true; newName.value = ''; error.value = '';
  setTimeout(() => nameInput.value?.focus());
}
function definitionToSave() {
  const definition = readyDefinition(filters.value, sorts.value, ids.value, fields.value);
  if (definition.filters.length !== filters.value.length) throw new Error('有條件還沒填好');
  return { ...definition, formats: readyFormats(), ...approvalPart() };
}
async function save(asNew) {
  if (busy.value) return;
  error.value = '';
  const name = asNew ? newName.value.trim() : current.value?.name;
  if (!name) { error.value = '請填檢視名稱'; return; }
  busy.value = true;
  try {
    const id = !asNew && selected.value;
    const saved = await api(`/api/tables/${props.table.id}/views${id ? '/' + id : ''}`, {
      method: id ? 'PUT' : 'POST', body: { name, definition: definitionToSave(), expectedVersion: id ? version.value : 0 },
    });
    views.value = [...views.value.filter(view => view.id !== saved.id), saved];
    selected.value = saved.id; version.value = saved.version;
    baseline.value = snapshot(); conflict.value = false; naming.value = false;
    applyNow();
  } catch (caught) {
    conflict.value = caught.status === 409;
    error.value = conflict.value ? '這個檢視剛被別人改過' : caught.message;
  } finally { busy.value = false; }
}
async function loadLatest() {
  if (await load()) choose(selected.value);
}
async function remove() {
  const view = current.value;
  if (!view || busy.value || !await confirmAction(`刪除檢視「${view.name}」？`, '資料不會刪除。', '刪除檢視')) return;
  busy.value = true;
  try {
    await api(`/api/tables/${props.table.id}/views/${view.id}?expectedVersion=${view.version}`, { method: 'DELETE' });
    views.value = views.value.filter(item => item.id !== view.id);
    choose('');
  } catch (caught) { error.value = caught.status === 409 ? '這個檢視剛被別人改過' : caught.message; }
  finally { busy.value = false; }
}
watch(current, view => { version.value = view?.version || 0; });

// 顯示欄位：勾選顯示，拖拉（或在 ⠿ 上按上下鍵）調整順序。
const columns = computed(() => [...ids.value.map(field).filter(Boolean), ...fields.value.filter(f => !ids.value.includes(f.id))]);
function toggle(id) {
  if (ids.value.includes(id)) { if (ids.value.length > 1) ids.value = ids.value.filter(x => x !== id); }
  else {
    const order = columns.value.map(f => f.id);
    ids.value = order.filter(x => x === id || ids.value.includes(x));
  }
}
function moveColumn(from, to) {
  const order = columns.value.map(f => f.id);
  if (to < 0 || to >= order.length || from === to) return;
  const [item] = order.splice(from, 1);
  order.splice(to, 0, item);
  ids.value = order.filter(x => ids.value.includes(x));
}
// 表頭直接拖拉：把一欄放到另一欄前面（與這裡的 ⠿ 拖拉同一份顯示欄位順序）。
function moveBefore(fieldId, beforeId) {
  const order = columns.value.map(f => f.id);
  const from = order.indexOf(fieldId);
  if (from < 0 || fieldId === beforeId || !order.includes(beforeId)) return;
  order.splice(from, 1);
  order.splice(order.indexOf(beforeId), 0, fieldId);
  ids.value = order.filter(x => ids.value.includes(x));
}
const dragging = ref(-1);
function onHandleKey(event, index) {
  if (event.key === 'ArrowUp' || event.key === 'ArrowDown') {
    event.preventDefault();
    const target = index + (event.key === 'ArrowUp' ? -1 : 1);
    moveColumn(index, target);
    nextTick(() => document.querySelectorAll('.view-column-handle')[target]?.focus());
  }
}

// 表頭選單用：直接排序或加一個篩選。
function sortBy(fieldId, direction) {
  sorts.value = [{ fieldId, direction }];
}
function filterBy(fieldId) {
  const target = field(fieldId);
  if (!target) return;
  filters.value.push({ fieldId, operator: target.type === 'text' ? 'contains' : 'eq', value: '' });
  section.value = 'filter';
  setTimeout(() => document.querySelector('.view-filter:last-of-type [aria-label="篩選值"], .view-filter:last-of-type input')?.focus(), 50);
}
const sortState = computed(() => sorts.value[0] || null);
// 還沒有條件時，打開「篩選」直接給第一列（沒填值前不生效），不必再按「＋ 篩選」。
function openFilter() {
  if (!filters.value.length && queryFields.value.length) filterBy(queryFields.value[0].id);
  else section.value = 'filter';
}

watch(() => props.table.id, async () => {
  selected.value = ''; naming.value = false; conflict.value = false;
  setState(null);
  await load();
}, { immediate: true });
// 名稱欄一定顯示（固定在第一欄），顯示欄位裡不能取消。
const nameFieldId = computed(() => displayFieldOf(props.table)?.id || '');
// 表頭「隱藏這欄」。
function hideField(id) { if (ids.value.includes(id) && id !== nameFieldId.value && ids.value.length > 1) ids.value = ids.value.filter(x => x !== id); }
defineExpose({ openSettings: (name = 'filter') => { section.value = name; }, isViewSelected: () => !!selected.value, hideField, sortBy, filterBy, sortState, moveBefore, hasDraft: () => false, allowUnload: () => {} });
</script>

<template>
  <section class="view-panel">
    <!-- 檢視清單放在左側欄（寬螢幕）；窄螢幕改用工具列的下拉。 -->
    <Teleport defer to="#views-side">
      <div class="views-side-head">檢視</div>
      <nav class="views-side-list" aria-label="檢視清單">
        <button type="button" :class="{ active: !selected }" :aria-current="!selected ? 'true' : undefined" :disabled="busy" @click="choose('')">全部資料</button>
        <button v-for="view in views" :key="view.id" type="button" :class="{ active: selected === view.id }" :aria-current="selected === view.id ? 'true' : undefined"
          :disabled="busy" @click="choose(view.id)">{{ view.name }}</button>
      </nav>
      <p v-if="canSave" class="views-side-hint">設好篩選、排序或顯示欄位後，可以「存成檢視」給大家用。</p>
    </Teleport>
    <div class="table-toolbar" aria-label="資料表工具列">
      <label class="toolbar-view">檢視 <select :value="selected" class="form-select" aria-label="檢視" :disabled="busy" @change="choose($event.target.value)"><option value="">全部資料</option><option v-for="view in views" :key="view.id" :value="view.id">{{ view.name }}</option></select></label>
      <slot name="search" />
      <button class="btn btn-outline-secondary" type="button" :aria-expanded="section === 'filter'" @click="openFilter">篩選<span v-if="filterCount" class="view-count">{{ filterCount }}</span></button>
      <button class="btn btn-outline-secondary" type="button" :aria-expanded="section === 'sort'" @click="section = 'sort'">排序<span v-if="sorts.length" class="view-count">{{ sorts.length }}</span></button>
      <button class="btn btn-outline-secondary" type="button" :aria-expanded="section === 'columns'" @click="section = 'columns'">顯示欄位</button>
      <slot name="tools" />
      <div class="table-toolbar-actions"><slot name="actions" /></div>
    </div>
    <div v-if="changed && !section" class="view-changed" role="status">
      <span>{{ selected ? `已改「${current?.name}」` : '已套用條件' }}</span>
      <template v-if="canSave">
        <button v-if="selected" type="button" class="btn btn-link btn-sm" :disabled="busy || conflict" @click="save(false)">更新檢視</button>
        <button type="button" class="btn btn-link btn-sm" :disabled="busy" @click="section = 'columns'; startNaming()">{{ selected ? '另存新檢視' : '存成檢視' }}</button>
      </template>
      <button type="button" class="btn btn-link btn-sm" @click="revert">{{ selected ? '還原' : '清除條件' }}</button>
      <span v-if="error" class="text-danger">{{ error }} <button v-if="conflict" type="button" class="btn btn-link btn-sm" @click="loadLatest">載入最新</button></span>
    </div>

    <PopoverPanel v-if="section" :title="sectionTitles[section]" @close="section = ''; naming = false">
      <fieldset :disabled="busy" class="view-settings">
        <template v-if="section === 'filter'">
        <div v-for="(filter, i) in filters" :key="i" class="view-filter">
          <select v-model="filter.fieldId" aria-label="篩選欄位" class="form-select" @change="filter.operator = 'eq'; filter.value = ''"><option v-for="f in queryFields" :key="f.id" :value="f.id">{{ f.label }}</option></select>
          <select v-model="filter.operator" aria-label="比較方式" class="form-select view-narrow"><option v-for="op in operators(field(filter.fieldId))" :key="op" :value="op">{{ operatorNames[op] }}</option></select>
          <template v-if="!['empty', 'notEmpty'].includes(filter.operator)">
            <select v-if="field(filter.fieldId)?.type === 'singleSelect'" v-model="filter.value" aria-label="篩選值" class="form-select"><option value="" disabled>選擇</option><option v-for="o in field(filter.fieldId).options" :value="o.value" :key="o.value">{{ o.label }}</option></select>
            <LinkPicker v-else-if="field(filter.fieldId)?.type === 'link'" v-model="filter.value" class="view-filter-link" :linked-table-id="field(filter.fieldId).linkedTableId" />
            <input v-else v-model="filter.value" aria-label="篩選值" class="form-control" :type="field(filter.fieldId)?.type === 'date' ? 'date' : ['number','formula'].includes(field(filter.fieldId)?.type) ? 'number' : 'text'">
          </template>
          <button class="btn btn-link btn-sm view-remove" type="button" :aria-label="`移除第 ${i + 1} 個篩選`" @click="filters.splice(i, 1)">×</button>
        </div>
        <button type="button" class="btn btn-sm btn-light" :disabled="!queryFields.length || filters.length >= 20" @click="filterBy(queryFields[0].id)">＋ 篩選</button>
        <label v-if="table.approvalEnabled || approvalState" class="view-filter view-approval mt-3"><span>簽核狀態</span>
          <select v-model="approvalState" class="form-select" aria-label="簽核狀態"><option value="">全部</option><option v-for="[value, label] in approvalOptions" :key="value" :value="value">{{ label }}</option></select>
        </label>
        </template>

        <template v-if="section === 'sort'">
        <div v-for="(sort, i) in sorts" :key="i" class="view-filter">
          <select v-model="sort.fieldId" aria-label="排序欄位" class="form-select"><option v-for="f in queryFields" :key="f.id" :value="f.id">{{ f.label }}</option></select>
          <select v-model="sort.direction" aria-label="排序方向" class="form-select view-narrow"><option value="asc">由小到大</option><option value="desc">由大到小</option></select>
          <button class="btn btn-link btn-sm view-remove" type="button" :aria-label="`移除第 ${i + 1} 個排序`" @click="sorts.splice(i, 1)">×</button>
        </div>
        <button type="button" class="btn btn-sm btn-light" :disabled="!queryFields.length || sorts.length >= 10" @click="sorts.push({ fieldId: queryFields[0].id, direction: 'asc' })">＋ 排序</button>
        </template>

        <template v-if="section === 'columns'">
        <p class="small text-secondary">沒勾的欄位，打開一筆就看得到。</p>
        <ul class="view-columns">
          <li v-for="(f, i) in columns" :key="f.id" :class="{ dragging: dragging === i }" draggable="true"
            @dragstart="dragging = i" @dragend="dragging = -1" @dragover.prevent @drop.prevent="moveColumn(dragging, i); dragging = -1">
            <button type="button" class="view-column-handle" :aria-label="`移動「${f.label}」`" title="拖拉或按上下鍵移動" @keydown="onHandleKey($event, i)">⠿</button>
            <label><input type="checkbox" :checked="ids.includes(f.id) || f.id === nameFieldId" :disabled="f.id === nameFieldId || (ids.length === 1 && ids.includes(f.id))" @change="toggle(f.id)"> {{ f.label }}<small v-if="f.id === nameFieldId" class="text-secondary">（名稱欄，固定顯示）</small></label>
          </li>
        </ul>
        <h3 class="h6 mt-4">醒目顯示</h3>
        <div v-for="(format, i) in formats" :key="i" class="view-filter">
          <select v-model="format.fieldId" class="form-select" aria-label="醒目欄位"><option v-for="f in numberFields" :key="f.id" :value="f.id">{{ f.label }}</option></select>
          <select v-model="format.operator" class="form-select view-narrow" aria-label="醒目條件"><option value="lt">低於</option><option value="gt">高於</option></select>
          <input v-model="format.threshold" type="number" step="any" class="form-control" aria-label="醒目門檻">
          <button type="button" class="btn btn-link btn-sm view-remove" :aria-label="`移除第 ${i + 1} 個醒目顯示`" @click="formats.splice(i, 1)">×</button>
        </div>
        <button type="button" class="btn btn-sm btn-light" :disabled="!numberFields.length || formats.length >= 20" @click="formats.push({ fieldId: numberFields[0].id, operator: 'lt', threshold: '' })">＋ 醒目顯示</button>
        </template>
      </fieldset>

      <div class="view-settings-footer">
        <p v-if="error" class="text-danger mb-2" role="alert">{{ error }} <button v-if="conflict" type="button" class="btn btn-link btn-sm" @click="loadLatest">載入最新</button></p>
        <form v-if="naming" class="d-flex gap-2" @submit.prevent="save(true)">
          <input ref="nameInput" v-model="newName" aria-label="檢視名稱" placeholder="檢視名稱" maxlength="200" class="form-control">
          <button type="submit" class="btn btn-mint" :disabled="busy">儲存</button>
          <button type="button" class="btn btn-link" @click="naming = false">取消</button>
        </form>
        <div v-else class="d-flex flex-wrap gap-2 align-items-center">
          <template v-if="canSave">
            <button v-if="selected && changed" type="button" class="btn btn-mint" :disabled="busy || conflict" @click="save(false)">更新「{{ current?.name }}」</button>
            <button v-if="changed || selected" type="button" class="btn" :class="selected && changed ? 'btn-outline-secondary' : 'btn-mint'" :disabled="busy" @click="startNaming">{{ selected ? '另存新檢視' : '存成檢視' }}</button>
          </template>
          <button v-if="changed" type="button" class="btn btn-link" @click="revert">{{ selected ? '還原' : '清除條件' }}</button>
          <button v-if="selected && canSave" type="button" class="btn btn-link text-danger ms-auto" :disabled="busy" @click="remove">刪除檢視</button>
        </div>
      </div>
    </PopoverPanel>
  </section>
</template>
