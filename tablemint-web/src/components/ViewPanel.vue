<script setup>
import { computed, ref, watch } from 'vue';
import { api } from '../api';
import { canEditRecords, confirmAction } from '../store';
import { operators, operatorNames, queryDefinition } from '../viewQuery';
const props = defineProps({ table: { type: Object, required: true } });
const emit = defineEmits(['apply']);
const views = ref([]), selected = ref(''), name = ref(''), version = ref(0);
const filters = ref([]), sorts = ref([]), ids = ref([]);
const formats = ref([]);
const expanded = ref(false), busy = ref(false), error = ref(''), notice = ref('');
const fields = computed(() => props.table.fields.filter(f => f.isActive));
const queryFields = computed(() => fields.value.filter(f => f.type !== 'lookup'));
const field = id => fields.value.find(f => f.id === id);
const ordered = computed(() => ids.value.map(field).filter(Boolean));
function reset() {
  filters.value = []; sorts.value = []; formats.value = []; ids.value = fields.value.map(f => f.id); name.value = ''; version.value = 0;
}
async function load() {
  busy.value = true;
  try { views.value = await api(`/api/tables/${props.table.id}/views`); }
  catch (caught) { error.value = caught.message; }
  finally { busy.value = false; }
}
function choose() {
  error.value = ''; notice.value = '';
  const view = views.value.find(v => v.id === selected.value);
  if (!view) { reset(); emit('apply', null); return; }
  name.value = view.name; version.value = view.version;
  filters.value = JSON.parse(JSON.stringify(view.definition.filters || []));
  sorts.value = JSON.parse(JSON.stringify(view.definition.sorts || []));
  ids.value = [...(view.definition.visibleFieldIds || fields.value.map(f => f.id))];
  formats.value = JSON.parse(JSON.stringify(view.definition.formats || []));
  apply();
}
function definition() {
  if (formats.value.some(f => f.threshold === '' || !Number.isFinite(Number(f.threshold)))) throw new Error('請填入條件格式的數字門檻');
  return { ...queryDefinition(filters.value, sorts.value, ids.value, fields.value), formats: formats.value.map(f => ({ ...f, threshold: Number(f.threshold) })) };
}
function apply() {
  error.value = ''; notice.value = '';
  try { if (!ids.value.length) throw new Error('至少顯示一欄'); emit('apply', definition()); }
  catch (caught) { error.value = caught.message; }
}
async function save(copy = false) {
  error.value = ''; notice.value = '';
  if (!name.value.trim()) { error.value = '請填寫檢視名稱'; return; }
  busy.value = true;
  try {
    const id = !copy && selected.value;
    const saved = await api(`/api/tables/${props.table.id}/views${id ? '/' + id : ''}`, {
      method: id ? 'PUT' : 'POST', body: { name: name.value.trim(), definition: definition(), expectedVersion: version.value },
    });
    await load(); selected.value = saved.id; version.value = saved.version;
    apply(); notice.value = '共用檢視已儲存';
  } catch (caught) { error.value = caught.status === 409 ? '檢視已被修改；草稿保留。可另存新檢視，或重新載入清單後重新選取。' : caught.message; }
  finally { busy.value = false; }
}
async function remove() {
  if (!selected.value || !await confirmAction('刪除共用檢視？', '工作區成員將無法再使用這個檢視，資料不會刪除。')) return;
  busy.value = true;
  try { await api(`/api/tables/${props.table.id}/views/${selected.value}?expectedVersion=${version.value}`, { method: 'DELETE' }); selected.value = ''; choose(); await load(); }
  catch (caught) { error.value = caught.message; }
  finally { busy.value = false; }
}
function toggle(id) { ids.value = ids.value.includes(id) ? ids.value.filter(x => x !== id) : [...ids.value, id]; }
function move(i, delta) { const j = i + delta; if (j < 0 || j >= ids.value.length) return; [ids.value[i], ids.value[j]] = [ids.value[j], ids.value[i]]; }
watch(() => props.table.id, () => { selected.value = ''; reset(); load(); }, { immediate: true });
</script>

<template>
  <section class="panel-card p-3 mb-3 view-panel">
    <div class="d-flex gap-2 flex-wrap align-items-center">
      <label>共用檢視 <select v-model="selected" class="form-select" aria-label="共用檢視" :disabled="busy" @change="choose"><option value="">預設列表</option><option v-for="view in views" :key="view.id" :value="view.id">{{ view.name }}</option></select></label>
      <button class="btn btn-outline-secondary" type="button" @click="expanded = !expanded">篩選與排序設定</button>
      <button class="btn btn-link" type="button" :disabled="busy" @click="load">重新載入檢視清單</button>
      <span v-if="busy" role="status">處理中…</span>
    </div>
    <p v-if="error" class="text-danger mt-2" role="alert">{{ error }}</p><p v-if="notice" role="status">{{ notice }}</p>
    <fieldset v-if="expanded" :disabled="busy" class="mt-3">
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
      <h3 class="h6">顯示欄位與順序</h3>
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
      <div class="d-flex flex-wrap gap-2 mt-2"><span v-for="(f,i) in ordered" :key="f.id" class="border rounded p-1">{{ f.label }} <button type="button" :disabled="i===0" @click="move(i,-1)">←</button> <button type="button" :disabled="i===ordered.length-1" @click="move(i,1)">→</button></span></div>
      <div class="d-flex flex-wrap gap-2 mt-3">
        <button type="button" class="btn btn-mint" @click="apply">套用條件</button>
        <template v-if="canEditRecords()"><input v-model="name" aria-label="檢視名稱" placeholder="檢視名稱" maxlength="200" class="form-control w-auto">
          <button type="button" class="btn btn-outline-secondary" @click="save(false)">儲存共用檢視</button>
          <button v-if="selected" type="button" class="btn btn-outline-secondary" @click="save(true)">另存新檢視</button>
          <button v-if="selected" type="button" class="btn btn-outline-danger" @click="remove">刪除檢視</button></template>
      </div>
    </fieldset>
  </section>
</template>
