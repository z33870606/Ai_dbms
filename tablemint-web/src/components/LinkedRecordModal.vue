<script setup>
import { computed, ref, watch } from 'vue';
import { api } from '../api';
import { canEditRecords, getTable, recordLabel, showToast } from '../store';
import ModalDialog from './ModalDialog.vue';
import RecordForm from './RecordForm.vue';

const props = defineProps({
  tableId: { type: String, required: true },
  recordId: { type: String, required: true },
  label: { type: String, default: '' },
});
const emit = defineEmits(['close', 'saved', 'open-source']);

const table = ref(null);
const record = ref(null);
const error = ref('');
const loading = ref(false);
const title = computed(() => {
  const sheet = table.value?.name || '來源 Table';
  const name = table.value && record.value ? recordLabel(table.value, record.value) : props.label;
  return `${sheet} 詳情 — ${name || '這筆資料'}`;
});

async function load() {
  loading.value = true;
  error.value = '';
  table.value = null;
  record.value = null;
  try {
    const [schema, row] = await Promise.all([
      getTable(props.tableId),
      api(`/api/tables/${props.tableId}/records/${props.recordId}`),
    ]);
    table.value = schema;
    record.value = row;
  } catch (caught) {
    error.value = caught.message;
  } finally {
    loading.value = false;
  }
}

async function save(payload) {
  const data = payload?.data;
  if (!data) return;
  try {
    await api(`/api/tables/${props.tableId}/records/${props.recordId}`, {
      method: 'PATCH',
      body: { data, expectedVersion: record.value.version },
    });
    showToast('已儲存，相關欄位已更新');
    emit('saved');
  } catch (caught) {
    showToast(caught.message, 'error');
  }
}

watch(() => [props.tableId, props.recordId], load, { immediate: true });
</script>

<template>
  <ModalDialog stacked size="record" :title="title" @close="emit('close')">
    <div v-if="loading" class="text-secondary">正在讀取…</div>
    <div v-else-if="error" class="alert alert-danger mb-0">{{ error }}</div>
    <RecordForm
      v-else-if="table && record"
      :key="`${tableId}:${recordId}`"
      :table="table"
      :record="record"
      :readonly="!canEditRecords()"
      @save="save"
      @synced="record = $event"
      @open-source="emit('open-source', $event)"
      @close="emit('close')" />
  </ModalDialog>
</template>
