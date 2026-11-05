<script setup>
import { computed, ref } from 'vue';
import { batchFieldTypes, batchProblems, draftRow, MAX_BATCH_FIELDS, moveRow, namesFromPaste } from '../fieldBatch';
import { fieldTypeNames } from '../store';

const props = defineProps({
  showProblems: Boolean,
  modelValue: { type: Array, required: true },
  existingLabels: { type: Array, default: () => [] },
  allowRequired: { type: Boolean, default: true },
});
const emit = defineEmits(['update:modelValue']);
const pasteText = ref('');
const touched = ref(new Set());
const showProblemsFor = row => props.showProblems || touched.value.has(row.id) || !!row.label.trim();
const problems = computed(() => batchProblems(props.modelValue, props.existingLabels));
const typeLabel = type => fieldTypeNames[type].replace(/\s*\(.*\)$/, '');

function update(rows) { emit('update:modelValue', rows); }
function patch(index, change) {
  touched.value.add(props.modelValue[index].id);
  update(props.modelValue.map((row, i) => (i === index ? { ...row, ...change } : row)));
}
function addRow() { update([...props.modelValue, draftRow()]); }
function removeRow(index) { update(props.modelValue.filter((_, i) => i !== index)); }
function addPasted() {
  const names = namesFromPaste(pasteText.value);
  if (!names.length) return;
  const keep = props.modelValue.filter(row => row.label.trim());
  update([...keep, ...names.map(name => draftRow(name))].slice(0, MAX_BATCH_FIELDS));
  pasteText.value = '';
}

defineExpose({ hasDraft: () => !!pasteText.value.trim(), hasProblems: () => Object.keys(problems.value).length > 0 });
</script>

<template>
  <div class="draft-rows">
    <details class="draft-paste">
      <summary>從 Excel 或文字貼上多個欄位名稱</summary>
      <textarea
        v-model="pasteText"
        class="form-control mt-2"
        rows="3"
        placeholder="每行一個名稱，也可以直接貼上 Excel 的標題列"></textarea>
      <button class="btn btn-outline-secondary btn-sm mt-2" type="button" @click="addPasted">加入這些欄位</button>
    </details>

    <div v-for="(row, index) in modelValue" :key="row.id" class="draft-row" :class="{ invalid: showProblemsFor(row) && problems[row.id] }">
      <span class="draft-index">{{ index + 1 }}</span>
      <input
        class="form-control form-control-sm"
        :value="row.label"
        maxlength="200"
        placeholder="欄位名稱"
        :aria-label="`第 ${index + 1} 個欄位名稱`"
        @input="patch(index, { label: $event.target.value })">
      <select
        class="form-select form-select-sm"
        :value="row.type"
        :aria-label="`第 ${index + 1} 個欄位類型`"
        @change="patch(index, { type: $event.target.value })">
        <option v-for="type in batchFieldTypes" :key="type" :value="type">{{ typeLabel(type) }}</option>
      </select>
      <label v-if="allowRequired" class="draft-required"><input type="checkbox" :checked="row.required" @change="patch(index, { required: $event.target.checked })"> 必填</label>
      <span v-else class="draft-required text-secondary" title="這張表已有資料，新欄位先不設必填；之後可在單一欄位設定補預設值">選填</span>
      <div class="draft-actions">
        <button class="btn btn-sm btn-light" type="button" title="上移" :disabled="index === 0" @click="update(moveRow(modelValue, index, -1))">↑</button>
        <button class="btn btn-sm btn-light" type="button" title="下移" :disabled="index === modelValue.length - 1" @click="update(moveRow(modelValue, index, 1))">↓</button>
        <button class="btn btn-sm btn-light" type="button" title="移除" @click="removeRow(index)">✕</button>
      </div>
      <input
        v-if="row.type === 'singleSelect'"
        class="form-control form-control-sm draft-wide"
        :value="row.optionsText"
        placeholder="選項，用逗號分隔，例如：待處理, 進行中, 完成"
        @input="patch(index, { optionsText: $event.target.value })">
      <select
        v-if="row.type === 'number'"
        class="form-select form-select-sm draft-wide"
        :value="row.numberMode"
        @change="patch(index, { numberMode: $event.target.value })">
        <option value="decimal">可以有小數</option>
        <option value="integer">只能整數</option>
      </select>
      <small v-if="showProblemsFor(row) && problems[row.id]" class="draft-problem draft-wide">{{ problems[row.id].join('；') }}</small>
    </div>

    <button class="btn btn-outline-secondary btn-sm" type="button" :disabled="modelValue.length >= MAX_BATCH_FIELDS" @click="addRow">＋ 再加一個欄位</button>
    <small v-if="modelValue.length >= MAX_BATCH_FIELDS" class="text-secondary ms-2">一次最多 {{ MAX_BATCH_FIELDS }} 個</small>
  </div>
</template>
