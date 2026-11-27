<script setup>
import { ref } from 'vue';
import { showToast } from '../store';
import { downloadWorkbook } from '../api';
import RecordList from './RecordList.vue';

// 「資料」區的一張表：左邊是這張表的檢視，中間是表格。不分模式——欄位的事在欄名選單，
// 表的事（改名稱、匯入匯出、回收區、規則與簽核、刪除）在上方資料表分頁的 ▾ 選單。
const props = defineProps({
  table: { type: Object, required: true },
});
const emit = defineEmits(['set-display', 'create-record', 'edit-record', 'create-field', 'rename-field', 'delete-field', 'reorder-fields',
  'records-changed', 'open-link', 'table-updated', 'open-dashboard']);
const records = ref(null);
const exporting = ref(false);
async function exportTable() {
  if (exporting.value) return;
  exporting.value = true;
  try { await downloadWorkbook([props.table.id], props.table.name); }
  catch (caught) { showToast(caught.message, 'error'); }
  finally { exporting.value = false; }
}

defineExpose({
  reloadRecords: () => records.value?.load(),
  hasViewDraft: () => !!records.value?.hasViewDraft(),
  isBusy: () => false,
  allowViewUnload: value => records.value?.allowViewUnload(value),
  openImport: () => records.value?.openImport(),
  openRecycle: () => records.value?.openRecycle(),
  exportTable,
});
</script>

<template>
  <section class="data-layout" :aria-label="table.name">
    <aside id="views-side" class="views-side" aria-label="檢視"></aside>
    <RecordList
      ref="records"
      :table="table"
      @create="$emit('create-record')"
      @edit="$emit('edit-record', $event)"
      @changed="$emit('records-changed')"
      @open-link="$emit('open-link', $event)"
      @open-dashboard="$emit('open-dashboard', $event)"
      @add-field="$emit('create-field')"
      @add-detail="$emit('create-field', 'detail')"
      @add-link="$emit('create-field', 'relation')"
      @table-updated="$emit('table-updated', $event)"
      @field-menu="$emit('rename-field', $event)"
      @delete-field="$emit('delete-field', $event)"
      @set-display="$emit('set-display', $event)"
      @reorder-fields="$emit('reorder-fields', $event)" />
  </section>
</template>
