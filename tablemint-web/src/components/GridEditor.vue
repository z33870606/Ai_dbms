<script setup>
import { nextTick, onMounted, ref, watch } from 'vue';
import { api, buildQuery } from '../api';
import { displayFieldOf, getTable, recordLabel } from '../store';

// 單一儲存格的編輯器。Enter 儲存並往下，Tab／Shift+Tab 儲存並左右移動，Esc 放棄。
const props = defineProps({
  field: { type: Object, required: true },
  initial: { type: String, default: '' },
  error: { type: String, default: '' },
  // 直接打字（含中文輸入法）開始編輯時，游標放在最後，接著打不會蓋掉已打的字。
  typed: { type: Boolean, default: false },
});
const emit = defineEmits(['commit', 'cancel']);

const draft = ref(props.initial);
const input = ref(null);
const choices = ref([]);
const highlighted = ref(0);
const loading = ref(false);
const menuStyle = ref({});
let done = false;
let timer = 0;

function finish(payload) {
  if (done) return;
  done = true;
  emit('commit', payload);
}

function cancel() {
  if (done) return;
  done = true;
  emit('cancel');
}

function moveFor(event) {
  if (event.key === 'Tab') return event.shiftKey ? 'previous' : 'next';
  return 'down';
}

function onKey(event) {
  if (event.key === 'Escape') {
    event.preventDefault();
    event.stopPropagation();
    cancel();
    return;
  }
  if (props.field.type === 'link') {
    onLinkKey(event);
    return;
  }
  if (event.key === 'Enter' || event.key === 'Tab') {
    event.preventDefault();
    event.stopPropagation();
    finish({ raw: draft.value, move: moveFor(event) });
  }
}

async function loadChoices() {
  loading.value = true;
  try {
    const table = await getTable(props.field.linkedTableId);
    const display = displayFieldOf(table);
    const textField = display?.type === 'text' ? display : null;
    const text = draft.value.trim();
    const page = await api(`/api/tables/${props.field.linkedTableId}/records?${buildQuery({
      page: 1,
      pageSize: 12,
      searchField: textField && text ? textField.fieldKey : undefined,
      search: textField && text ? text : undefined,
    })}`);
    choices.value = page.items.map(record => ({ id: record.id, label: recordLabel(table, record) }));
    highlighted.value = 0;
  } catch (caught) {
    choices.value = [];
  } finally {
    loading.value = false;
  }
}

function pick(choice, move = 'down') {
  finish({ raw: choice ? choice.id : '', label: choice?.label ?? '', move });
}

function onLinkKey(event) {
  if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
    event.preventDefault();
    event.stopPropagation();
    const step = event.key === 'ArrowDown' ? 1 : -1;
    highlighted.value = Math.min(Math.max(0, highlighted.value + step), Math.max(0, choices.value.length - 1));
  } else if (event.key === 'Enter' || event.key === 'Tab') {
    event.preventDefault();
    event.stopPropagation();
    const choice = choices.value[highlighted.value];
    if (choice) pick(choice, moveFor(event));
  }
}

watch(draft, () => {
  if (props.field.type !== 'link') return;
  window.clearTimeout(timer);
  timer = window.setTimeout(loadChoices, 200);
});

onMounted(() => {
  if (props.field.type === 'link') {
    draft.value = '';
    loadChoices();
  }
  nextTick(() => {
    // 選單用 fixed 定位，才不會被格線的捲動容器裁掉。
    const box = input.value?.getBoundingClientRect();
    if (box) menuStyle.value = { top: `${box.bottom}px`, left: `${box.left}px`, minWidth: `${Math.max(box.width, 260)}px` };
    input.value?.focus();
    if (props.typed) input.value?.setSelectionRange?.(props.initial.length, props.initial.length);
    else if (props.field.type !== 'date' && props.field.type !== 'singleSelect' && props.initial.length > 1) {
      input.value?.select?.();
    }
  });
});
</script>

<template>
  <div class="grid-editor" @mousedown.stop @click.stop @dblclick.stop>
    <select
      v-if="field.type === 'singleSelect'"
      ref="input"
      v-model="draft"
      class="form-select form-select-sm"
      @keydown="onKey"
      @change="finish({ raw: draft, move: null })"
      @blur="finish({ raw: draft, move: null })">
      <option value="">（空白）</option>
      <option
        v-for="option in (field.options || []).filter(item => item.isActive || item.value === draft)"
        :key="option.value"
        :value="option.value">{{ option.label }}</option>
    </select>
    <template v-else-if="field.type === 'link'">
      <input
        ref="input"
        v-model="draft"
        class="form-control form-control-sm"
        placeholder="輸入關鍵字搜尋"
        @keydown="onKey"
        @blur="cancel">
      <div class="grid-link-menu" :style="menuStyle">
        <div v-if="loading" class="grid-link-note">搜尋中…</div>
        <button
          v-for="(choice, index) in choices"
          :key="choice.id"
          type="button"
          :class="{ active: index === highlighted }"
          @mousedown.prevent="pick(choice)">{{ choice.label }}</button>
        <div v-if="!loading && !choices.length" class="grid-link-note">沒有符合的資料</div>
        <button v-if="!field.required" type="button" class="grid-link-clear" @mousedown.prevent="pick(null)">清除選擇</button>
      </div>
    </template>
    <input
      v-else
      ref="input"
      v-model="draft"
      class="form-control form-control-sm"
      :type="field.type === 'date' ? 'date' : 'text'"
      :inputmode="field.type === 'number' ? 'decimal' : undefined"
      @keydown="onKey"
      @blur="finish({ raw: draft, move: null })">
    <div v-if="error" class="grid-editor-error">{{ error }}</div>
  </div>
</template>
