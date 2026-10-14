<script setup>
import { computed, reactive } from 'vue';
import { showToast } from '../store';
import LinkPicker from './LinkPicker.vue';

const props = defineProps({
  table: { type: Object, required: true },
  record: { type: Object, default: null },
});
const emit = defineEmits(['save', 'close']);

const fields = computed(() => props.table.fields.filter(field => field.isActive));
const values = reactive({});
for (const field of fields.value) {
  const current = props.record?.data?.[field.fieldKey];
  values[field.fieldKey] = current == null ? '' : String(current);
}

function inputType(field) {
  if (field.type === 'date') return 'date';
  if (field.type === 'number') return 'number';
  if (field.textFormat === 'email') return 'email';
  return 'text';
}

function collect() {
  const data = {};
  for (const field of fields.value) {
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
</script>

<template>
  <form class="record-fields" @submit.prevent="submit">
    <label v-for="field in fields" :key="field.id" class="form-field" :class="{ wide: field.type === 'link' }">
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
        :required="field.required" />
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
