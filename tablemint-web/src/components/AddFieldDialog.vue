<script setup>
import { ref } from 'vue';
import BatchFieldForm from './BatchFieldForm.vue';
import DetailWizard from './DetailWizard.vue';
import FieldForm from './FieldForm.vue';
import RelationWizard from './RelationWizard.vue';

defineProps({
  table: { type: Object, required: true },
  hasRecords: { type: Boolean, default: false },
});
defineEmits(['save', 'detail-created', 'close']);
const mode = ref('batch');
const modes = [
  ['batch', '一般欄位'],
  ['relation', '連結其他資料表'],
  ['detail', '明細表'],
  ['single', '進階（公式、單一欄位）'],
];
</script>

<template>
  <div>
    <div class="tabs mb-3" role="tablist">
      <button
        v-for="[key, label] in modes"
        :key="key"
        class="tab-button"
        :class="{ active: mode === key }"
        type="button"
        role="tab"
        @click="mode = key">{{ label }}</button>
    </div>
    <BatchFieldForm v-if="mode === 'batch'" :table="table" :has-records="hasRecords" @save="$emit('save', $event)" @close="$emit('close')" />
    <RelationWizard v-else-if="mode === 'relation'" :table="table" :has-records="hasRecords" @save="$emit('save', $event)" @close="$emit('close')" />
    <DetailWizard v-else-if="mode === 'detail'" :table="table" @created="$emit('detail-created', $event)" @close="$emit('close')" />
    <FieldForm v-else :table="table" :has-records="hasRecords" @save="$emit('save', $event)" @close="$emit('close')" />
  </div>
</template>
