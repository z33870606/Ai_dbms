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

function submit() {
  tried.value = true;
  if (!rows.value.length || editor.value?.hasProblems()) return;
  const fields = rowsToPayloads(rows.value, props.table.fields.map(field => field.fieldKey));
  emit('save', { batch: true, fields });
}
</script>

<template>
  <form @submit.prevent="submit">
    <p class="text-secondary small">
      一次列出要新增的欄位，按「建立」後會一起建立；其中任何一個有問題，全部都不會建立。
      新欄位放在最右邊，已有的資料這些欄位會先是空白。
    </p>
    <FieldDraftRows
      ref="editor"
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
