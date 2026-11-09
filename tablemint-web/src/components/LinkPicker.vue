<script setup>
import { nextTick, onMounted, ref, watch } from 'vue';
import { api, buildQuery } from '../api';
import { displayFieldOf, getTable, recordLabel, store } from '../store';

const props = defineProps({
  modelValue: { type: String, default: '' },
  linkedTableId: { type: String, required: true },
  required: { type: Boolean, default: false },
  disabled: { type: Boolean, default: false },
});
const emit = defineEmits(['update:modelValue', 'open']);

const query = ref('');
const choices = ref([]);
const labels = ref({});
const selectedLabel = ref('');
const truncated = ref(false);
const loading = ref(false);
const menuOpen = ref(!props.modelValue);
// 清單只在搜尋框有焦點時展開，表單才不會被每個連結欄的選項撐長。
const listing = ref(false), root = ref(null), input = ref(null);
function leave(event) { if (!root.value?.contains(event.relatedTarget)) listing.value = false; }
let timer = 0;

async function labelOf(record) {
  const table = await getTable(props.linkedTableId);
  return recordLabel(table, record);
}

async function loadChoices() {
  loading.value = true;
  try {
    const table = await getTable(props.linkedTableId);
    const display = displayFieldOf(table);
    const textField = display?.type === 'text' ? display : null;
    const page = await api(`/api/tables/${props.linkedTableId}/records?${buildQuery({
      page: 1,
      pageSize: 20,
      searchField: textField && query.value.trim() ? textField.fieldKey : undefined,
      search: textField ? query.value.trim() : undefined,
    })}`);
    choices.value = page.items;
    const next = {};
    for (const record of page.items) next[record.id] = recordLabel(table, record);
    labels.value = next;
    truncated.value = page.totalCount > page.items.length;
    if (props.modelValue) {
      if (next[props.modelValue]) selectedLabel.value = next[props.modelValue];
      else {
        const one = await api(`/api/tables/${props.linkedTableId}/records/${props.modelValue}`).catch(() => null);
        selectedLabel.value = one ? recordLabel(table, one) : '（找不到這筆資料）';
      }
    }
  } finally {
    loading.value = false;
  }
}

function pick(record) {
  selectedLabel.value = labels.value[record.id] || record.id.slice(0, 8);
  menuOpen.value = false; listing.value = false;
  query.value = '';
  emit('update:modelValue', record.id);
}

function clear() {
  emit('update:modelValue', '');
  selectedLabel.value = '';
  query.value = '';
  menuOpen.value = true;
  loadChoices();
  nextTick(() => input.value?.focus());
}

watch(() => props.modelValue, (value) => {
  menuOpen.value = !value;
  if (!value) selectedLabel.value = '';
});
watch(query, () => {
  if (!menuOpen.value) return;
  window.clearTimeout(timer);
  timer = window.setTimeout(loadChoices, 250);
});
onMounted(loadChoices);
watch(() => store.linkedRevision, loadChoices);
</script>

<template>
  <div ref="root" @focusout="leave" @keydown.esc="listing && ($event.stopPropagation(), listing = false)">
    <div v-if="modelValue" class="d-flex align-items-center gap-2 mb-2">
      <button
        class="badge rounded-pill bg-primary-subtle text-primary border border-primary-subtle px-2 py-1 link-badge"
        type="button"
        @click="emit('open')">
        🔗 {{ selectedLabel || modelValue.slice(0, 8) }}
      </button>
      <button v-if="!disabled" class="btn btn-sm btn-link" type="button" @click="clear">清除</button>
    </div>
    <input
      v-if="!disabled && menuOpen"
      ref="input"
      v-model="query"
      class="form-control"
      :aria-expanded="listing"
      @focus="listing = true"
      @click="listing = true"
      :required="required && !modelValue"
      placeholder="搜尋要連結的資料">
    <div v-if="!disabled && menuOpen && listing" class="link-menu mt-2">
      <div v-if="loading" class="px-3 py-2 text-secondary small">載入中…</div>
      <button v-for="record in choices" :key="record.id" type="button" @click="pick(record)">
        {{ labels[record.id] || record.id.slice(0, 8) }}
      </button>
      <div v-if="!loading && !choices.length" class="px-3 py-2 text-secondary small">沒有符合的資料</div>
      <div v-if="truncated" class="px-3 py-2 text-secondary small">還有更多筆，請輸入關鍵字縮小範圍。</div>
    </div>
  </div>
</template>
