<script setup>
import { computed, nextTick, onMounted, ref } from 'vue';
import { api } from '../api';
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

// 常用欄位：點一下就加一列（類型、必填、選項都帶好）；表裡已有同名的就不能再加。
const presets = ref([]);
onMounted(async () => {
  try {
    // 同名的常用欄位只列一個（後存的優先）。
    const list = (await api('/api/field-presets')).filter(preset => ['text', 'number', 'date', 'singleSelect'].includes(preset.type));
    presets.value = [...new Map(list.map(preset => [preset.label, preset])).values()];
  }
  catch { presets.value = []; } // 讀不到常用欄位不影響手動新增
});
const takenLabels = computed(() => new Set([...props.table.fields.map(field => field.label), ...rows.value.map(row => row.label.trim())]));
function usePreset(preset) {
  const row = { ...draftRow(preset.label, preset.type), required: !!preset.required, numberMode: preset.numberMode || 'decimal', optionsText: (preset.options || []).join(', ') };
  const blank = rows.value.findIndex(item => !item.label.trim());
  if (blank >= 0) rows.value.splice(blank, 1, row);
  else rows.value.push(row);
}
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
    <div v-if="presets.length" class="preset-chips" aria-label="常用欄位">
      <span class="small text-secondary">常用</span>
      <button v-for="preset in presets" :key="preset.id" class="btn btn-sm btn-light" type="button"
        :disabled="takenLabels.has(preset.label)" @click="usePreset(preset)">＋ {{ preset.label }}</button>
    </div>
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
