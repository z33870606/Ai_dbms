<script setup>
import { ref } from 'vue';
import RecordDetailEntry from './RecordDetailEntry.vue';

// 明細區塊：跟著清單選的那筆（或那筆連到的資料），直接用單筆詳情（同一套表單、子表格、簽核、修改紀錄與 409 處理）。
// emptyText：跟著「選的那筆連到的資料」而那筆沒填連結時的說明。
const props = defineProps({ tableId: { type: String, required: true }, recordId: { type: String, default: '' }, emptyText: { type: String, default: '' } });
const emit = defineEmits(['changed', 'open-source']);
const entry = ref(null);
defineExpose({ hasDraft: () => !!entry.value?.hasDraft(), isBusy: () => !!entry.value?.isBusy() });
</script>

<template>
  <p v-if="!recordId" class="dash-state">{{ emptyText || '選一筆，這裡就會顯示詳情。' }}</p>
  <RecordDetailEntry v-else :key="recordId" ref="entry" class="detail-block" :target="{ tableId, recordId }"
    @changed="emit('changed')" @open-source="emit('open-source', $event)" />
</template>
