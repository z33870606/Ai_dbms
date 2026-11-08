<script setup>
import { nextTick, ref } from 'vue';
import BatchFieldForm from './BatchFieldForm.vue';
import DetailWizard from './DetailWizard.vue';
import FieldForm from './FieldForm.vue';
import RelationWizard from './RelationWizard.vue';

const props = defineProps({
  busy: Boolean,
  table: { type: Object, required: true },
  hasRecords: { type: Boolean, default: false },
  initialMode: { type: String, default: 'batch' },
});
defineEmits(['save', 'detail-created', 'close']);
const mode = ref(props.initialMode || 'batch'), editor = ref(null), pending = ref(''), warning = ref(null);
async function changeMode(next) {
  if (next === mode.value || props.busy || editor.value?.isBusy?.()) return;
  if (editor.value?.hasDraft?.()) { pending.value = next; await nextTick(); warning.value?.querySelector('button')?.focus(); }
  else mode.value = next;
}
function discardMode() { if (!props.busy && !editor.value?.isBusy?.()) { mode.value = pending.value; pending.value = ''; } }
defineExpose({ hasDraft: () => !!editor.value?.hasDraft?.(), isBusy: () => !!editor.value?.isBusy?.() });
const modes = [
  ['batch', '一般欄位'],
  ['relation', '連結其他資料表'],
  ['detail', '子表格'],
  ['single', '其他'],
];
</script>

<template>
  <div>
    <nav class="tabs mb-3 schema-modes" aria-label="新增類型">
      <button
        v-for="[key, label] in modes"
        :key="key"
        class="tab-button"
        :class="{ active: mode === key }"
        type="button"
        :aria-pressed="mode === key"
        @click="changeMode(key)">{{ label }}</button>
    </nav>
    <section v-if="pending" ref="warning" class="alert alert-warning" role="alert">
      <p>切換類型會放棄目前草稿。</p>
      <button type="button" class="btn btn-outline-secondary me-2" @click="pending = ''">繼續編輯</button>
      <button type="button" class="btn btn-danger" @click="discardMode">放棄草稿並切換</button>
    </section>
    <p class="small text-secondary">計算欄在表格表頭的「＋」建立；加總、筆數在上層表單的子表格下方加。</p>
    <BatchFieldForm ref="editor" :busy="busy" v-if="mode === 'batch'" :table="table" :has-records="hasRecords" @save="$emit('save', $event)" @close="$emit('close')" />
    <RelationWizard ref="editor" :busy="busy" v-else-if="mode === 'relation'" :table="table" :has-records="hasRecords" @save="$emit('save', $event)" @close="$emit('close')" />
    <DetailWizard ref="editor" v-else-if="mode === 'detail'" :table="table" @created="$emit('detail-created', $event)" @close="$emit('close')" />
    <FieldForm ref="editor" v-else :table="table" :has-records="hasRecords" @save="$emit('save', $event)" @close="$emit('close')" />
  </div>
</template>
