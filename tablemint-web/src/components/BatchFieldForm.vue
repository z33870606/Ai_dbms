<script setup>
import { ref } from 'vue';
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

function submit() {
  tried.value = true;
  if (!rows.value.length || editor.value?.hasProblems()) return;
  const fields = rowsToPayloads(rows.value, props.table.fields.map(field => field.fieldKey));
  emit('save', { batch: true, fields });
}
</script>

<template>
  <form @submit.prevent="submit">
    <details class="context-help"><summary>建立說明</summary><p>所有欄位一起建立；任何一欄失敗都不保存。既有資料的新欄位先留空。</p></details>
    <FieldDraftRows
      ref="editor"
      :show-problems="tried"
      v-model="rows"
      :existing-labels="table.fields.map(field => field.label)"
      :allow-required="!hasRecords" />
    <p v-if="tried && !rows.length" class="text-danger small mt-2">至少要有一個欄位。</p>
    <div class="d-flex justify-content-end gap-2 mt-3">
      <button class="btn btn-link" type="button" @click="$emit('close')">取消</button>
      <button class="btn btn-mint" type="submit" :disabled="busy">建立 {{ rows.length }} 個欄位</button>
    </div>
  </form>
</template>
