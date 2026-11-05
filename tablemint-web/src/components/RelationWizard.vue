<script setup>
import { computed, ref, watch } from 'vue';
import { api, buildQuery } from '../api';
import { displayFieldTypes, lookupReadableTypes, relationPayloads } from '../fieldBatch';
import { displayFieldOf, store } from '../store';

const props = defineProps({
  table: { type: Object, required: true },
  hasRecords: { type: Boolean, default: false },
  busy: { type: Boolean, default: false },
});
const emit = defineEmits(['save', 'close']);

const step = ref(1);
const targetId = ref('');
const target = ref(null);
const linkLabel = ref('');
const required = ref(false);
const displayId = ref('');
const lookupIds = ref([]);
const samples = ref([]);
const saving = ref(false), loading = ref(false), previewBusy = ref(false);
const error = ref(''), previewError = ref(''), displaySaved = ref(false);
defineExpose({ hasDraft: () => !!targetId.value || !!linkLabel.value || required.value, isBusy: () => saving.value });

const others = computed(() => store.tables.filter(item => item.id !== props.table.id));
const displayChoices = computed(() => (target.value?.fields || []).filter(field =>
  field.isActive && displayFieldTypes.includes(field.type)));
const lookupChoices = computed(() => (target.value?.fields || []).filter(field =>
  field.isActive && lookupReadableTypes.includes(field.type) && field.id !== displayId.value));
const displayField = computed(() => target.value?.fields.find(field => field.id === displayId.value) || null);
const lookups = computed(() => lookupIds.value
  .map(id => target.value?.fields.find(field => field.id === id))
  .filter(Boolean));
const labelTaken = computed(() => props.table.fields.some(field => field.label === linkLabel.value.trim()));

let loadSeq = 0, previewSeq = 0;
async function loadTarget(id = targetId.value) {
  const seq = ++loadSeq;
  target.value = null; lookupIds.value = []; error.value = ''; loading.value = !!id;
  if (!id) return;
  try {
    const table = await api(`/api/tables/${id}`);
    if (seq !== loadSeq) return;
    store.tableCache[id] = table;
    target.value = table; displayId.value = displayFieldOf(table)?.id || '';
    if (!linkLabel.value.trim() || others.value.some(item => item.name === linkLabel.value)) linkLabel.value = table.name;
  } catch (caught) { if (seq === loadSeq) error.value = caught.message; }
  finally { if (seq === loadSeq) loading.value = false; }
}
watch(targetId, id => { previewSeq++; previewBusy.value = false; displaySaved.value = false; loadTarget(id); });

async function reloadSource() {
  saving.value = true;
  try { target.value = await api(`/api/tables/${targetId.value}`); store.tableCache[targetId.value] = target.value; error.value = ''; }
  catch (caught) { error.value = caught.message; }
  finally { saving.value = false; }
}
function cellText(field, record) {
  const value = record?.data?.[field.fieldKey];
  if (value == null || value === '') return '';
  if (field.type === 'singleSelect') return field.options.find(option => option.value === value)?.label || '';
  return String(value);
}

async function goPreview() {
  const seq = ++previewSeq;
  step.value = 4; previewBusy.value = true; previewError.value = ''; samples.value = [];
  try {
    const page = await api(`/api/tables/${target.value.id}/records?${buildQuery({ page: 1, pageSize: 3 })}`);
    if (seq === previewSeq) samples.value = page.items;
  } catch (caught) { if (seq === previewSeq) previewError.value = caught.message; }
  finally { if (seq === previewSeq) previewBusy.value = false; }
}

function next() {
  if (step.value === 1 && (!target.value || !linkLabel.value.trim() || labelTaken.value)) return;
  if (step.value === 3) {
    goPreview();
    return;
  }
  step.value += 1;
}

async function create() {
  if (saving.value || props.busy || previewBusy.value || previewError.value) return;
  saving.value = true; error.value = '';
  try {
    let current = target.value;
    if (displayId.value && displayId.value !== displayFieldOf(current)?.id) {
      current = await api(`/api/tables/${current.id}`, {
        method: 'PATCH',
        body: { expectedVersion: current.version, displayFieldId: displayId.value },
      });
      store.tableCache[current.id] = current;
      target.value = current; displaySaved.value = true;
    }
    const fields = relationPayloads({
      linkLabel: linkLabel.value,
      targetTable: current,
      lookupFieldIds: lookupIds.value,
      required: required.value && !props.hasRecords,
      takenKeys: props.table.fields.map(field => field.fieldKey),
    });
    emit('save', { batch: true, fields });
  } catch (caught) {
    error.value = caught.message;
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <div class="wizard">
    <p v-if="loading" role="status">正在讀取資料表…</p>
    <div v-if="error" class="alert alert-danger" role="alert">{{ error }} <button v-if="!target" type="button" class="btn btn-link" @click="loadTarget()">重試讀取資料表</button><button v-else type="button" class="btn btn-link" @click="reloadSource">重新讀取來源設定</button></div>
    <p v-if="displaySaved" class="alert alert-info" role="status">來源表的顯示名稱已更新；新增連結仍須完成保存。</p>
    <ol class="wizard-steps">
      <li :aria-current="step === 1 ? 'step' : undefined" :class="{ active: step === 1, done: step > 1 }">選擇資料表</li>
      <li :class="{ active: step === 2, done: step > 2 }">選擇顯示名稱</li>
      <li :class="{ active: step === 3, done: step > 3 }">選擇要帶入的資料</li>
      <li :class="{ active: step === 4 }">預覽並建立</li>
    </ol>

    <section v-if="step === 1">
      <label class="form-field">
        <span>要連到哪一張資料表 <b>*</b></span>
        <select v-model="targetId" class="form-select">
          <option value="">請選擇</option>
          <option v-for="item in others" :key="item.id" :value="item.id">{{ item.name }}</option>
        </select>
      </label>
      <p v-if="!others.length" class="text-secondary small mt-2">目前沒有其他資料表可以連結，請先建立另一張表。</p>
      <label class="form-field mt-3">
        <span>這個欄位在「{{ table.name }}」裡叫什麼 <b>*</b></span>
        <input v-model="linkLabel" class="form-control" maxlength="200" placeholder="例如：客戶">
      </label>
      <small v-if="labelTaken" class="text-danger">「{{ table.name }}」已有同名欄位，請換一個名稱。</small>
      <label v-if="!hasRecords" class="required-check mt-3">
        <input v-model="required" type="checkbox">
        <span>每筆資料都必須選一個</span>
      </label>
    </section>

    <section v-else-if="step === 2">
      <p class="small text-secondary">
        選擇時要看到「{{ target.name }}」的哪一個欄位，才認得出是哪一筆。
        這是「{{ target.name }}」本身的設定，其他連到它的地方也會一起改用這個名稱。
      </p>
      <div class="choice-list">
        <label v-for="field in displayChoices" :key="field.id" class="choice">
          <input v-model="displayId" type="radio" :value="field.id">
          <span>{{ field.label }}</span>
        </label>
      </div>
      <p v-if="!displayChoices.length" class="text-secondary small">這張表沒有可當名稱的欄位，選單會顯示資料編號。</p>
    </section>

    <section v-else-if="step === 3">
      <p class="small text-secondary">
        選擇要自動帶入的唯讀欄位，也可以略過。
      </p>
      <div class="choice-list">
        <label v-for="field in lookupChoices" :key="field.id" class="choice">
          <input v-model="lookupIds" type="checkbox" :value="field.id">
          <span>{{ field.label }}</span>
        </label>
      </div>
      <p v-if="!lookupChoices.length" class="text-secondary small">沒有其他可以帶入的欄位。</p>
    </section>

    <section v-else>
      <p v-if="previewBusy" role="status">正在讀取預覽…</p>
      <div v-if="previewError" role="alert" class="alert alert-danger">{{ previewError }} <button type="button" class="btn btn-link" @click="goPreview">重試預覽</button></div>
      <p class="small">
        會在「{{ table.name }}」新增：
        <b>{{ linkLabel }}</b>（選擇一筆「{{ target.name }}」）<template v-for="field in lookups" :key="field.id">、<b>{{ linkLabel }}的{{ field.label }}</b>（自動帶入）</template>。
      </p>
      <p class="alert alert-info small py-2">帶入的內容是<b>即時顯示</b>，來源資料變更時也會更新。</p>
      <div class="table-responsive">
        <table class="table table-sm">
          <thead>
            <tr>
              <th>{{ linkLabel }}</th>
              <th v-for="field in lookups" :key="field.id">{{ linkLabel }}的{{ field.label }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="record in samples" :key="record.id">
              <td>{{ displayField ? cellText(displayField, record) || '（空白）' : `#${record.id.slice(0, 8)}` }}</td>
              <td v-for="field in lookups" :key="field.id">{{ cellText(field, record) }}</td>
            </tr>
            <tr v-if="!samples.length && !previewBusy && !previewError"><td :colspan="lookups.length + 1" class="text-secondary">「{{ target.name }}」目前沒有資料，建立後一樣可以使用。</td></tr>
          </tbody>
        </table>
      </div>
      <p class="small text-secondary mb-0">預覽最多 3 筆資料。</p>
    </section>

    <div class="d-flex justify-content-between gap-2 mt-3">
      <button class="btn btn-link" type="button" @click="step > 1 ? step -= 1 : $emit('close')">{{ step > 1 ? '上一步' : '取消' }}</button>
      <button v-if="step < 4" class="btn btn-mint" type="button" :disabled="step === 1 && (!target || !linkLabel.trim() || labelTaken)" @click="next">下一步</button>
      <button v-else class="btn btn-mint" type="button" :disabled="busy || saving || previewBusy || !!previewError" @click="create">建立連結</button>
    </div>
  </div>
</template>
