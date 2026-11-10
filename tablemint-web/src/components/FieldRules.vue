<script setup>
import { computed, ref } from 'vue';
import { newOptionValue, rulesDraft, rulesPayload, rulesProblem } from '../fieldRules';

// 欄位設定裡的「規則」：必填、字數、Email、數字上下限、單選選項（改名、新增、停用；不刪，舊資料仍看得懂）。
const props = defineProps({ field: { type: Object, required: true }, busy: Boolean });
const emit = defineEmits(['save']);
const draft = ref(rulesDraft(props.field));
const baseline = JSON.stringify(draft.value);
const dirty = computed(() => JSON.stringify(draft.value) !== baseline);
const problem = computed(() => rulesProblem(props.field, draft.value));
const newOption = ref('');
function addOption() {
  const label = newOption.value.trim();
  if (!label) return;
  draft.value.options.push({ value: newOptionValue(label, draft.value.options), label, isActive: true });
  newOption.value = '';
}
function onOptionKey(event) {
  if (event.isComposing) return;
  event.preventDefault();
  addOption();
}
function save() { if (dirty.value && !problem.value) emit('save', rulesPayload(props.field, draft.value)); }
defineExpose({ hasDraft: () => dirty.value || !!newOption.value.trim() });
</script>

<template>
  <form class="field-rules" @submit.prevent="save">
    <span class="small fw-semibold">規則</span>
    <label class="required-check"><input v-model="draft.required" type="checkbox"> 必填</label>
    <div v-if="field.type === 'text'" class="field-rule-row">
      <span>字數</span>
      <input v-model="draft.minLength" class="form-control form-control-sm" type="number" min="0" step="1" placeholder="不限" aria-label="最少字數">
      <span>～</span>
      <input v-model="draft.maxLength" class="form-control form-control-sm" type="number" min="0" step="1" placeholder="不限" aria-label="最多字數">
      <select v-model="draft.format" class="form-select form-select-sm" aria-label="格式">
        <option value="plain">一般文字</option>
        <option value="email">Email</option>
      </select>
    </div>
    <div v-if="field.type === 'number'" class="field-rule-row">
      <span>範圍</span>
      <input v-model="draft.min" class="form-control form-control-sm" type="number" step="any" placeholder="不限" aria-label="最小值">
      <span>～</span>
      <input v-model="draft.max" class="form-control form-control-sm" type="number" step="any" placeholder="不限" aria-label="最大值">
    </div>
    <div v-if="field.type === 'singleSelect'" class="field-rule-options">
      <div v-for="(option, index) in draft.options" :key="option.value" class="field-rule-option" :class="{ inactive: !option.isActive }">
        <input v-model="option.label" class="form-control form-control-sm" maxlength="200" :aria-label="`第 ${index + 1} 個選項`">
        <label class="small"><input v-model="option.isActive" type="checkbox"> 可選</label>
      </div>
      <input v-model="newOption" class="form-control form-control-sm" maxlength="200" placeholder="＋ 新選項，按 Enter 加入" aria-label="新選項"
        @keydown.enter="onOptionKey">
    </div>
    <div class="d-flex align-items-center justify-content-end gap-2">
      <small v-if="dirty && problem" class="text-danger me-auto" role="alert">{{ problem }}</small>
      <button class="btn btn-mint btn-sm" type="submit" :disabled="busy || !dirty || !!problem">儲存規則</button>
    </div>
  </form>
</template>
