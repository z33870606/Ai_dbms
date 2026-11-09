<script setup>
import { computed, nextTick, ref } from 'vue';
import { draftRow, rowsToPayloads } from '../fieldBatch';
import FieldDraftRows from './FieldDraftRows.vue';

const props = defineProps({
  table: { type: Object, required: true },
  busy: { type: Boolean, default: false },
  hasRecords: { type: Boolean, default: false },
});
const emit = defineEmits(['save', 'close']);
const rows = ref([draftRow(), draftRow()]);
const editor = ref(null);
const tried = ref(false);
const baseline = JSON.stringify(rows.value);
defineExpose({ hasDraft: () => baseline !== JSON.stringify(rows.value) || !!editor.value?.hasDraft() });

// 只建有名稱的列；空白列送出時直接拿掉。
const namedCount = computed(() => rows.value.filter(row => row.label.trim()).length);
async function submit() {
  tried.value = true;
  if (namedCount.value) { rows.value = rows.value.filter(row => row.label.trim()); await nextTick(); }
  if (!rows.value.length || editor.value?.hasProblems()) return;
  const fields = rowsToPayloads(rows.value, props.table.fields.map(field => field.fieldKey), undefined, { withDefault: props.hasRecords });
  emit('save', { batch: true, fields });
}
</script>

<template>
  <form @submit.prevent="submit">
    <FieldDraftRows
      ref="editor"
      :show-problems="tried"
      v-model="rows"
      :existing-labels="table.fields.map(field => field.label)"
      :need-default="hasRecords" />
    <p v-if="tried && !rows.length" class="text-danger small mt-2">至少要有一個欄位。</p>
    <div class="d-flex justify-content-end gap-2 mt-3">
      <button class="btn btn-link" type="button" @click="$emit('close')">取消</button>
      <button class="btn btn-mint" type="submit" :disabled="busy || !namedCount">{{ namedCount ? `建立 ${namedCount} 個欄位` : '建立欄位' }}</button>
    </div>
  </form>
</template>
