<script setup>
import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { api } from '../api';
import { canEditRecords } from '../store';
import SidePanel from './SidePanel.vue';
import { operators, operatorNames, queryDefinition } from '../viewQuery';
const props = defineProps({ table: { type: Object, required: true } });
const emit = defineEmits(['apply']);
const views = ref([]), selected = ref(''), name = ref(''), version = ref(0);
const filters = ref([]), sorts = ref([]), ids = ref([]);
const formats = ref([]);
const expanded = ref(false), busy = ref(false), error = ref(''), notice = ref('');
const conflict = ref(false), pending = ref(null), baseline = ref('');
const appliedSummary = ref('預設列表');
let unloadAllowed = false;
const snapshot = () => JSON.stringify({ name: name.value, filters: filters.value, sorts: sorts.value, ids: ids.value, formats: formats.value });
const dirty = computed(() => baseline.value !== snapshot());
const fields = computed(() => props.table.fields.filter(f => f.isActive));
const queryFields = computed(() => fields.value.filter(f => f.type !== 'lookup'));
const field = id => fields.value.find(f => f.id === id);
const ordered = computed(() => ids.value.map(field).filter(Boolean));
function reset() {
  filters.value = []; sorts.value = []; formats.value = []; ids.value = fields.value.map(f => f.id); name.value = ''; version.value = 0;
  baseline.value = snapshot();
}
async function load() {
  busy.value = true; error.value = '';
  try { views.value = await api(`/api/tables/${props.table.id}/views`); return true; }
  catch (caught) { error.value = caught.message; return false; }
  finally { busy.value = false; }
}
function choose(id) {
  selected.value = id;
  error.value = ''; notice.value = ''; conflict.value = false; pending.value = null;
  const view = views.value.find(v => v.id === selected.value);
  if (!view) { selected.value = ''; reset(); appliedSummary.value = '預設列表'; emit('apply', null); return; }
  name.value = view.name; version.value = view.version;
  filters.value = JSON.parse(JSON.stringify(view.definition.filters || []));
  sorts.value = JSON.parse(JSON.stringify(view.definition.sorts || []));
  ids.value = [...(view.definition.visibleFieldIds || fields.value.map(f => f.id))];
  formats.value = JSON.parse(JSON.stringify(view.definition.formats || []));
  baseline.value = snapshot();
  apply();
}
function requestChoose(event) {
  const id = event.target.value;
  event.target.value = selected.value;
  if (id === selected.value) return;
  if (dirty.value) pending.value = { kind: 'choose', id };
  else choose(id);
}
async function confirmPending() {
  const action = pending.value;
  if (!action) return;
  pending.value = null;
  if (action.kind === 'choose') choose(action.id);
  if (action.kind === 'reset') choose('');
  if (action.kind === 'reload' && await load()) choose(selected.value);
  if (action.kind === 'delete') await remove();
}
function beforeUnload(event) {
  if (dirty.value && !unloadAllowed) { event.preventDefault(); event.returnValue = ''; }
}
window.addEventListener('beforeunload', beforeUnload);
onBeforeUnmount(() => window.removeEventListener('beforeunload', beforeUnload));
function definition() {
  if (formats.value.some(f => f.threshold === '' || !Number.isFinite(Number(f.threshold)))) throw new Error('請填入條件格式的數字門檻');
  return { ...queryDefinition(filters.value, sorts.value, ids.value, fields.value), formats: formats.value.map(f => ({ ...f, threshold: Number(f.threshold) })) };
}
function apply() {
  error.value = ''; notice.value = '';
  try {
    if (!ids.value.length) throw new Error('至少顯示一欄');
    emit('apply', definition());
    appliedSummary.value = `${filters.value.length} 個篩選 · ${sorts.value.length} 個排序 · ${ids.value.length} 欄 · ${formats.value.length} 個格式`;
    return true;
  }
  catch (caught) { error.value = caught.message; }
}
async function save(copy = false) {
  if (busy.value) return;
  error.value = ''; notice.value = '';
  if (!name.value.trim()) { error.value = '請填寫檢視名稱'; return; }
  if (!ids.value.length) { error.value = '至少顯示一欄'; return; }
  busy.value = true;
  try {
    const id = !copy && selected.value;
    const saved = await api(`/api/tables/${props.table.id}/views${id ? '/' + id : ''}`, {
      method: id ? 'PUT' : 'POST', body: { name: name.value.trim(), definition: definition(), expectedVersion: version.value },
    });
    views.value = [...views.value.filter(view => view.id !== saved.id), saved];
    selected.value = saved.id; version.value = saved.version;
    baseline.value = snapshot(); conflict.value = false;
    apply(); notice.value = '共用檢視已儲存';
  } catch (caught) {
    conflict.value = caught.status === 409;
    error.value = conflict.value ? '檢視已被其他人修改。你的草稿保留，可另存新檢視，或放棄草稿載入最新版本。' : caught.message;
  }
  finally { busy.value = false; }
}
async function remove() {
  if (!selected.value || busy.value) return;
  busy.value = true;
  try {
    await api(`/api/tables/${props.table.id}/views/${selected.value}?expectedVersion=${version.value}`, { method: 'DELETE' });
    views.value = views.value.filter(view => view.id !== selected.value);
    choose(''); notice.value = '共用檢視已刪除，資料保留';
  }
  catch (caught) { error.value = caught.message; }
  finally { busy.value = false; }
}
function toggle(id) { ids.value = ids.value.includes(id) ? ids.value.filter(x => x !== id) : [...ids.value, id]; }
function move(i, delta) { const j = i + delta; if (j < 0 || j >= ids.value.length) return; [ids.value[i], ids.value[j]] = [ids.value[j], ids.value[i]]; }
watch(() => props.table.id, () => { selected.value = ''; reset(); load(); }, { immediate: true });
defineExpose({ openSettings: () => { expanded.value = true; }, hasDraft: () => dirty.value, allowUnload: value => { unloadAllowed = value; } });
</script>

<template>
  <section class="view-panel">
    <div class="table-toolbar" aria-label="資料表工具列">
      <label class="toolbar-view">共用檢視 <select :value="selected" class="form-select" aria-label="共用檢視" :disabled="busy" @change="requestChoose"><option value="">預設列表</option><option v-for="view in views" :key="view.id" :value="view.id">{{ view.name }}</option></select></label>
      <button class="btn btn-outline-secondary" type="button" :aria-expanded="expanded" @click="expanded = true">檢視設定<span v-if="dirty"> · 草稿</span></button>
      <slot name="search" />
      <div class="table-toolbar-actions"><slot name="actions" /></div>
    </div>
    <div v-if="appliedSummary !== '預設列表' || busy || dirty || notice" class="view-summary" aria-live="polite">
      <span v-if="appliedSummary !== '預設列表'">{{ appliedSummary }}</span>
      <span v-if="busy">處理中…</span>
      <span v-if="dirty">設定草稿尚未儲存為共用檢視</span>
      <span v-if="notice">{{ notice }}</span>
    </div>
    <div v-if="pending && !expanded" class="view-pending" role="alert">
      <p>切換檢視會放棄目前的設定草稿。</p>
      <button type="button" class="btn btn-outline-danger btn-sm" @click="confirmPending">放棄草稿並切換</button>
      <button type="button" class="btn btn-outline-secondary btn-sm" @click="pending = null">保留草稿</button>
    </div>
    <div v-if="error && !expanded" class="view-feedback" role="alert">{{ error }} <button type="button" class="btn btn-link btn-sm" @click="expanded = true">開啟設定處理</button></div>
    <SidePanel v-if="expanded" title="檢視設定" @close="expanded = false; pending = null">
      <p class="small text-secondary">關閉後保留本表設定草稿。套用只影響目前畫面；儲存共用檢視會影響工作區成員。</p>
      <p v-if="error" class="text-danger" role="alert">{{ error }}</p>
      <p v-if="notice" role="status">{{ notice }}</p>
      <div v-if="pending" class="view-pending" role="alert">
        <p>{{ pending.kind === 'delete' ? '刪除後所有成員都無法再使用這個檢視；資料不會刪除。' : '這會放棄目前草稿，改用最新保存的設定。' }}</p>
        <button type="button" class="btn btn-outline-danger btn-sm" @click="confirmPending">{{ pending.kind === 'delete' ? '確認刪除檢視' : '確認放棄草稿' }}</button>
        <button type="button" class="btn btn-outline-secondary btn-sm" @click="pending = null">取消</button>
      </div>
      <div class="d-flex flex-wrap gap-2 mb-3">
        <button class="btn btn-outline-secondary btn-sm" type="button" :disabled="busy" @click="load">重新載入檢視清單</button>
        <button class="btn btn-outline-secondary btn-sm" type="button" :disabled="busy" @click="pending = { kind: 'reset' }">重設為預設列表</button>
        <button v-if="selected" class="btn btn-outline-secondary btn-sm" type="button" :disabled="busy" @click="pending = { kind: 'reload' }">放棄草稿並載入最新版本</button>
      </div>
      <slot name="personal-columns" />
    <fieldset :disabled="busy" class="view-settings">
      <h3 class="h6">全部條件都符合（AND）</h3>
      <div v-for="(filter, i) in filters" :key="i" class="d-flex gap-2 mb-2 view-filter">
        <select v-model="filter.fieldId" aria-label="篩選欄位" class="form-select" @change="filter.operator = 'eq'; filter.value = ''"><option v-for="f in queryFields" :key="f.id" :value="f.id">{{ f.label }}</option></select>
        <select v-model="filter.operator" aria-label="比較方式" class="form-select"><option v-for="op in operators(field(filter.fieldId))" :key="op" :value="op">{{ operatorNames[op] }}</option></select>
        <template v-if="!['empty', 'notEmpty'].includes(filter.operator)">
          <select v-if="field(filter.fieldId)?.type === 'singleSelect'" v-model="filter.value" aria-label="篩選值" class="form-select"><option v-for="o in field(filter.fieldId).options" :value="o.value" :key="o.value">{{ o.label }}</option></select>
          <input v-else v-model="filter.value" aria-label="篩選值" class="form-control" :type="field(filter.fieldId)?.type === 'date' ? 'date' : ['number','formula'].includes(field(filter.fieldId)?.type) ? 'number' : 'text'" :placeholder="field(filter.fieldId)?.type === 'link' ? '連結資料的 Id' : '比較值'">
        </template>
        <button class="btn btn-outline-secondary" type="button" @click="filters.splice(i, 1)">移除</button>
      </div>
      <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!queryFields.length || filters.length >= 20" @click="filters.push({ fieldId: queryFields[0].id, operator: 'eq', value: '' })">新增篩選條件</button>
      <h3 class="h6 mt-3">欄位排序（由上而下優先）</h3>
      <div v-for="(sort, i) in sorts" :key="i" class="d-flex gap-2 mb-2">
        <select v-model="sort.fieldId" aria-label="排序欄位" class="form-select"><option v-for="f in queryFields" :key="f.id" :value="f.id">{{ f.label }}</option></select>
        <select v-model="sort.direction" aria-label="排序方向" class="form-select"><option value="asc">遞增</option><option value="desc">遞減</option></select>
        <button class="btn btn-outline-secondary" type="button" @click="sorts.splice(i, 1)">移除</button>
      </div>
      <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!queryFields.length || sorts.length >= 10" @click="sorts.push({ fieldId: queryFields[0].id, direction: 'asc' })">新增排序</button>
      <p class="small text-secondary mt-2">空值排最後。帶入欄位可顯示，但不支援篩選與排序。</p>
      <h3 class="h6">條件格式（符合時以黃色醒目顯示）</h3>
      <div v-for="(format,i) in formats" :key="i" class="d-flex gap-2 mb-2">
        <select v-model="format.fieldId" class="form-select" aria-label="醒目欄位"><option v-for="f in queryFields.filter(f => ['number','formula'].includes(f.type))" :key="f.id" :value="f.id">{{ f.label }}</option></select>
        <select v-model="format.operator" class="form-select" aria-label="醒目條件"><option value="lt">低於</option><option value="gt">高於</option></select>
        <input v-model="format.threshold" type="number" step="any" class="form-control" aria-label="醒目門檻">
        <button type="button" class="btn btn-outline-secondary" @click="formats.splice(i,1)">移除</button>
      </div>
      <button type="button" class="btn btn-sm btn-outline-secondary mb-3" :disabled="!queryFields.some(f => ['number','formula'].includes(f.type)) || formats.length >= 20" @click="formats.push({fieldId:queryFields.find(f => ['number','formula'].includes(f.type)).id,operator:'lt',threshold:0})">新增條件格式</button>
      <h3 class="h6">顯示欄位與順序</h3>
      <div class="d-flex flex-wrap gap-3"><label v-for="f in fields" :key="f.id"><input type="checkbox" :checked="ids.includes(f.id)" @change="toggle(f.id)"> {{ f.label }}</label></div>
      <div class="d-flex flex-wrap gap-2 mt-2"><span v-for="(f,i) in ordered" :key="f.id" class="border rounded p-1">{{ f.label }} <button type="button" :aria-label="`將${f.label}往左移`" :disabled="i===0" @click="move(i,-1)">←</button> <button type="button" :aria-label="`將${f.label}往右移`" :disabled="i===ordered.length-1" @click="move(i,1)">→</button></span></div>
      <div class="view-settings-footer">
        <button type="button" class="btn btn-mint" @click="apply">套用條件</button>
        <template v-if="canEditRecords()"><input v-model="name" aria-label="檢視名稱" placeholder="檢視名稱" maxlength="200" class="form-control w-auto">
          <button type="button" class="btn btn-outline-secondary" :disabled="conflict" @click="save(false)">儲存共用檢視</button>
          <button v-if="selected" type="button" class="btn btn-outline-secondary" @click="save(true)">另存新檢視</button>
          <button v-if="selected" type="button" class="btn btn-outline-danger" @click="pending = { kind: 'delete' }">刪除檢視</button></template>
      </div>
    </fieldset>
    </SidePanel>
  </section>
</template>
