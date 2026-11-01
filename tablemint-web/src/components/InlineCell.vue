<script setup>
import { nextTick, ref, watch } from 'vue';

const props = defineProps({
  field: { type: Object, required: true },
  text: { type: String, required: true },
  raw: { default: null },
  active: { type: Boolean, default: false },
});
const emit = defineEmits(['start', 'cancel', 'commit']);

const draft = ref('');
const input = ref(null);
let canceling = false;
let committed = false;

watch(() => props.active, (active) => {
  if (!active) return;
  canceling = false;
  committed = false;
  draft.value = props.raw == null ? '' : String(props.raw);
  nextTick(() => {
    input.value?.focus();
    if (typeof input.value?.select === 'function' && props.field.type !== 'date') input.value.select();
  });
});

function cancel() {
  canceling = true;
  emit('cancel');
}

function commit() {
  if (canceling) {
    canceling = false;
    return;
  }
  if (!props.active || committed) return;
  committed = true;
  emit('commit', draft.value);
}

function onKey(event) {
  if (event.key === 'Escape') {
    event.preventDefault();
    event.stopPropagation();
    cancel();
  } else if (event.key === 'Enter') {
    event.preventDefault();
    event.stopPropagation();
    commit();
  }
}
</script>

<template>
  <span v-if="active" class="inline-cell inline-editor" @click.stop @dblclick.stop>
    <select
      v-if="field.type === 'singleSelect'"
      ref="input"
      v-model="draft"
      class="form-select form-select-sm inline-input"
      @keydown="onKey"
      @change="commit"
      @blur="commit">
      <option value="">請選擇</option>
      <option
        v-for="option in (field.options || []).filter(item => item.isActive || item.value === draft)"
        :key="option.value"
        :value="option.value">{{ option.label }}</option>
    </select>
    <input
      v-else
      ref="input"
      v-model="draft"
      class="form-control form-control-sm inline-input"
      :type="field.type === 'date' ? 'date' : field.type === 'number' ? 'number' : 'text'"
      :step="field.type === 'number' ? (field.numberMode === 'integer' ? '1' : 'any') : undefined"
      @keydown="onKey"
      @blur="commit">
  </span>
  <span v-else class="inline-cell">
    <span v-if="field.type === 'singleSelect' && raw" class="pill">{{ text }}</span>
    <span v-else>{{ text }}</span>
    <button class="cell-edit" type="button" aria-label="編輯此格" title="編輯此格" @click.stop="$emit('start')">✎</button>
  </span>
</template>
