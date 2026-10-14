<script setup>
import { computed, reactive, watch } from 'vue';
import { api } from '../api';
import { getTable, lookupDisplay, showToast, store } from '../store';
import LinkPicker from './LinkPicker.vue';

const props = defineProps({
  table: { type: Object, required: true },
  record: { type: Object, default: null },
});
const emit = defineEmits(['save', 'close', 'open-source']);

const fields = computed(() => props.table.fields.filter(field => field.isActive));
const values = reactive({});
const lookupText = reactive({});
for (const field of fields.value) {
  if (field.type === 'lookup') {
    const current = props.record?.lookups?.[field.fieldKey];
    lookupText[field.fieldKey] = current == null ? '' : String(current);
    continue;
  }
  const current = props.record?.data?.[field.fieldKey];
  values[field.fieldKey] = current == null ? '' : String(current);
}

function inputType(field) {
  if (field.type === 'date') return 'date';
  if (field.type === 'number') return 'number';
  if (field.textFormat === 'email') return 'email';
  return 'text';
}

let lookupGeneration = 0;
async function refreshLookups() {
  const generation = ++lookupGeneration;
  const cache = new Map();
  for (const field of fields.value.filter(item => item.type === 'lookup')) {
    const source = props.table.fields.find(item => item.id === field.lookupSourceFieldId);
    const recordId = source ? values[source.fieldKey] : '';
    if (!source?.linkedTableId || !recordId) {
      lookupText[field.fieldKey] = '';
      continue;
    }
    const cacheKey = `${source.linkedTableId}:${recordId}`;
    if (!cache.has(cacheKey)) {
      cache.set(cacheKey, Promise.all([
        getTable(source.linkedTableId),
        api(`/api/tables/${source.linkedTableId}/records/${recordId}`).catch(() => null),
      ]));
    }
    const [linked, record] = await cache.get(cacheKey);
    if (generation !== lookupGeneration) return;
    lookupText[field.fieldKey] = lookupDisplay(linked, field.lookupTargetFieldId, record);
  }
}

watch(
  () => fields.value
    .filter(field => field.type === 'link')
    .map(field => values[field.fieldKey] || '')
    .join('\n'),
  () => { refreshLookups(); },
  { immediate: true },
);
watch(() => store.linkedRevision, () => { refreshLookups(); });

function collect() {
  const data = {};
  for (const field of fields.value) {
    if (field.type === 'lookup') continue;
    const raw = values[field.fieldKey];
    if (raw === '' || raw == null) continue;
    if (field.type === 'number') {
      const number = Number(raw);
      if (!Number.isFinite(number)) {
        showToast(`${field.label}必須是數字`, 'error');
        return null;
      }
      if (Math.abs(number) > Number.MAX_SAFE_INTEGER) {
        showToast(`${field.label}的數字太大，無法精確保存。`, 'error');
        return null;
      }
      data[field.fieldKey] = number;
    } else {
      data[field.fieldKey] = raw;
    }
  }
  return data;
}

function submit() {
  const data = collect();
  if (data) emit('save', data);
}

function openLink(field) {
  const recordId = values[field.fieldKey];
  if (!field.linkedTableId || !recordId) return;
  emit('open-source', { tableId: field.linkedTableId, recordId });
}

</script>

<template>
  <form class="record-fields" @submit.prevent="submit">
    <label v-for="field in fields" :key="field.id" class="form-field" :class="{ wide: field.type === 'link' || field.type === 'lookup' }">
      <span>{{ field.label }} <b v-if="field.required">*</b></span>
      <select
        v-if="field.type === 'singleSelect'"
        v-model="values[field.fieldKey]"
        class="form-select"
        :required="field.required">
        <option value="">請選擇</option>
        <option
          v-for="option in field.options.filter(item => item.isActive || item.value === values[field.fieldKey])"
          :key="option.value"
          :value="option.value">{{ option.label }}</option>
      </select>
      <LinkPicker
        v-else-if="field.type === 'link' && field.linkedTableId"
        v-model="values[field.fieldKey]"
        :linked-table-id="field.linkedTableId"
        :required="field.required"
        @open="openLink(field)" />
      <template v-else-if="field.type === 'lookup'">
        <input
          class="form-control"
          :value="lookupText[field.fieldKey] || ''"
          readonly
          tabindex="-1"
          aria-readonly="true">
        <small class="field-note">由連結帶出，不能修改</small>
      </template>
      <input
        v-else
        v-model="values[field.fieldKey]"
        class="form-control"
        :type="inputType(field)"
        :required="field.required"
        :step="field.type === 'number' ? (field.numberMode === 'integer' ? '1' : 'any') : undefined"
        :min="field.min"
        :max="field.max"
        :minlength="field.minLength"
        :maxlength="field.maxLength">
    </label>
    <div class="wide d-flex justify-content-end gap-2 mt-2">
      <button class="btn btn-link" type="button" @click="$emit('close')">取消</button>
      <button class="btn btn-mint" type="submit">{{ record ? '儲存變更' : '儲存資料' }}</button>
    </div>
  </form>
</template>
