<script setup>
import { ref } from 'vue';
import RecordDetailEntry from './RecordDetailEntry.vue';
import DetailSummary from './DetailSummary.vue';

// 明細區塊：跟著清單選的那筆（或那筆連到的資料）。
// - 唯讀摘要（detailMode=summary）：只顯示選定欄位與按鈕，要改再點「修改」。
// - 表單（form）：單筆詳情（同一套表單、子表格、簽核、修改紀錄與 409 處理）。使用時是精簡版：
//   算式點數字才出現、不列「連到這筆的…」、沒有調整版面；編輯頁面時才是完整版。
// emptyText：跟著「選的那筆連到的資料」而那筆沒填連結時的說明。
const props = defineProps({
  pageId: { type: String, default: '' }, widget: { type: Object, required: true },
  tableId: { type: String, required: true }, recordId: { type: String, default: '' }, emptyText: { type: String, default: '' },
  editing: Boolean, warning: { type: String, default: '' }, revision: { type: Number, default: 0 },
});
const emit = defineEmits(['changed', 'open-source', 'open-record']);
const entry = ref(null);
defineExpose({ hasDraft: () => !!entry.value?.hasDraft?.(), isBusy: () => !!entry.value?.isBusy?.() });
</script>

<template>
  <p v-if="!recordId" class="dash-state">{{ emptyText || '選一筆，這裡就會顯示詳情。' }}</p>
  <DetailSummary v-else-if="widget.detailMode === 'summary'" :key="`s-${recordId}`" :page-id="pageId" :widget="widget" :table-id="tableId" :record-id="recordId"
    :warning="warning" :revision="revision" @changed="emit('changed')" @open-record="emit('open-record', $event)" />
  <RecordDetailEntry v-else :key="recordId" ref="entry" class="detail-block" :target="{ tableId, recordId }" :simple="!editing"
    @changed="emit('changed')" @open-source="emit('open-source', $event)" />
</template>
