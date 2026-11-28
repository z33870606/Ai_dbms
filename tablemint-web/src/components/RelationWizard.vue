<script setup>
import { computed, ref, watch } from 'vue';
import { api, buildQuery } from '../api';
import { displayFieldTypes, lookupReadableTypes, relationPayloads } from '../fieldBatch';
import { displayFieldOf, store } from '../store';

const props = defineProps({
  table: { type: Object, required: true },
  hasRecords: { type: Boolean, default: false },
  busy: { type: Boolean, default: false },
  // 從關聯圖拖拉進來時，先選好要連到的表。
  initialTargetId: { type: String, default: '' },
});
const emit = defineEmits(['save', 'close']);

const targetId = ref('');
const target = ref(null);
const linkLabel = ref('');
const required = ref(false);
const displayId = ref('');
const lookupIds = ref([]);
const samples = ref([]);
const saving = ref(false), loading = ref(false), previewBusy = ref(false);
const error = ref(''), previewError = ref(''), displaySaved = ref(false);
defineExpose({ hasDraft: () => (!!targetId.value && targetId.value !== props.initialTargetId) || (!!linkLabel.value && linkLabel.value !== target.value?.name) || required.value, isBusy: () => saving.value });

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
    goPreview();
  } catch (caught) { if (seq === loadSeq) error.value = caught.message; }
  finally { if (seq === loadSeq) loading.value = false; }
}
watch(targetId, id => { previewSeq++; previewBusy.value = false; displaySaved.value = false; loadTarget(id); });
if (props.initialTargetId && props.initialTargetId !== props.table.id) targetId.value = props.initialTargetId;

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
  previewBusy.value = true; previewError.value = ''; samples.value = [];
  try {
    const page = await api(`/api/tables/${target.value.id}/records?${buildQuery({ page: 1, pageSize: 3 })}`);
    if (seq === previewSeq) samples.value = page.items;
  } catch (caught) { if (seq === previewSeq) previewError.value = caught.message; }
  finally { if (seq === previewSeq) previewBusy.value = false; }
}

const canCreate = computed(() => !!target.value && !!linkLabel.value.trim() && !labelTaken.value);

async function create() {
  if (saving.value || props.busy || !canCreate.value) return;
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
    <label class="form-field">
      <span>要連到哪一張資料表 <b>*</b></span>
      <select v-model="targetId" class="form-select">
        <option value="">請選擇</option>
        <option v-for="item in others" :key="item.id" :value="item.id">{{ item.name }}</option>
      </select>
    </label>
    <p v-if="!others.length" class="text-secondary small mt-2">沒有其他資料表可以連結。</p>
    <p v-if="target" class="relation-sentence">每筆「{{ table.name }}」可以選一筆「{{ target.name }}」。一筆底下要列好幾筆明細時，改用子表格。</p>

    <template v-if="target">
      <label class="form-field mt-3">
        <span>欄位名稱 <b>*</b></span>
        <input v-model="linkLabel" class="form-control" maxlength="200">
      </label>
      <small v-if="labelTaken" class="text-danger">已有同名欄位</small>

      <label v-if="displayChoices.length" class="form-field mt-3">
        <span>選擇時顯示</span>
        <select v-model="displayId" class="form-select">
          <option v-for="field in displayChoices" :key="field.id" :value="field.id">{{ field.label }}</option>
        </select>
      </label>

      <fieldset v-if="lookupChoices.length" class="mt-3">
        <legend class="form-legend">從「{{ target?.name }}」帶過來顯示</legend>
        <p class="small text-secondary mb-2">勾選的欄位會加在「{{ table.name }}」上。只是要看的話不必勾，點連結就能打開那筆；要拿來計算或篩選才需要。</p>
        <div class="choice-list choice-inline">
          <label v-for="field in lookupChoices" :key="field.id" class="choice">
            <input v-model="lookupIds" type="checkbox" :value="field.id">
            <span>{{ field.label }}</span>
          </label>
        </div>
      </fieldset>

      <label v-if="!hasRecords" class="required-check mt-3">
        <input v-model="required" type="checkbox">
        <span>必填</span>
      </label>

      <div class="mt-3">
        <p v-if="previewBusy" role="status" class="small text-secondary">讀取預覽…</p>
        <div v-if="previewError" role="alert" class="alert alert-danger">{{ previewError }} <button type="button" class="btn btn-link" @click="goPreview">重試預覽</button></div>
        <div v-if="samples.length" class="table-responsive">
          <table class="table table-sm relation-preview">
            <caption class="small text-secondary">預覽</caption>
            <thead>
              <tr>
                <th>{{ linkLabel || target.name }}</th>
                <th v-for="field in lookups" :key="field.id">{{ linkLabel }}的{{ field.label }}</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="record in samples" :key="record.id">
                <td>{{ displayField ? cellText(displayField, record) || '（空白）' : `#${record.id.slice(0, 8)}` }}</td>
                <td v-for="field in lookups" :key="field.id">{{ cellText(field, record) }}</td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
    </template>

    <div class="d-flex justify-content-between gap-2 mt-3">
      <button class="btn btn-link" type="button" @click="$emit('close')">取消</button>
      <button class="btn btn-mint" type="button" :disabled="busy || saving || !canCreate" @click="create">建立連結</button>
    </div>
  </div>
</template>
