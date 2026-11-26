<script setup>
import { ref } from 'vue';
import BatchFieldForm from './BatchFieldForm.vue';
import DetailWizard from './DetailWizard.vue';
import RelationWizard from './RelationWizard.vue';

const props = defineProps({
  busy: Boolean,
  table: { type: Object, required: true },
  hasRecords: { type: Boolean, default: false },
  initialMode: { type: String, default: 'batch' },
  initialTargetId: { type: String, default: '' },
});
defineEmits(['save', 'detail-created', 'close']);
// 類型在入口就選好（表頭「＋」的問題選單、關聯圖），面板裡不再切換。
// 計算欄在格線上建；對既有連結加自動帶入在該連結欄的「欄位設定」。
const mode = ref(props.initialMode || 'batch'), editor = ref(null);
defineExpose({ hasDraft: () => !!editor.value?.hasDraft?.(), isBusy: () => !!editor.value?.isBusy?.() });
</script>

<template>
  <div>
    <BatchFieldForm ref="editor" :busy="busy" v-if="mode === 'batch'" :table="table" :has-records="hasRecords" @save="$emit('save', $event)" @close="$emit('close')" />
    <RelationWizard ref="editor" :busy="busy" v-else-if="mode === 'relation'" :table="table" :has-records="hasRecords" :initial-target-id="initialTargetId" @save="$emit('save', $event)" @close="$emit('close')" />
    <DetailWizard ref="editor" v-else-if="mode === 'detail'" :table="table" @created="$emit('detail-created', $event)" @close="$emit('close')" />
  </div>
</template>
