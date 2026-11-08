<script setup>
import { computed, nextTick, onMounted, onUnmounted, ref, watch } from 'vue';
import { api } from '../api';
import { friendlyFormulaError, insertAt, substituted, toDisplay, toStored } from '../formulaText';

// 格線上方的計算列（像 Excel 的資料編輯列）：「名稱 = 算式」。
// 點格線表頭放入欄位；每列結果由伺服器用目前頁面的資料試算（/formulas/preview 帶 recordIds），前端只轉換名稱與符號。
const props = defineProps({
  table: { type: Object, required: true },
  recordIds: { type: Array, default: () => [] },
  field: { type: Object, default: null }, // 修改既有計算欄時帶入
  busy: { type: Boolean, default: false },
});
const emit = defineEmits(['preview', 'apply', 'cancel', 'settings']);

const name = ref(props.field?.label || '');
const text = ref(props.field ? toDisplay(props.field.expression, props.table.fields) : '');
const input = ref(null);
const nameInput = ref(null);
const error = ref('');
const valid = ref(false);
const checking = ref(false);
const showMore = ref(false);
const activeFields = computed(() => props.table.fields.filter(item => item.isActive && item.id !== props.field?.id));
const operators = [['+', '加'], ['-', '減'], ['×', '乘'], ['÷', '除'], ['(', '左括號'], [')', '右括號']];
const moreItems = [
  { snippet: 'IF(', label: '如果…否則', hint: 'IF(條件, 成立時, 不成立時)，例：IF([數量] > 10, 0.9, 1)' },
  { snippet: 'ROUND(', label: '四捨五入', hint: 'ROUND(數值, 小數位數)，例：ROUND([小計] × 1.05, 0)' },
  { snippet: ' > ', label: '大於 >' },
  { snippet: ' < ', label: '小於 <' },
  { snippet: ' = ', label: '等於 =' },
  { snippet: ', ', label: '逗號 ,' },
];
const changed = computed(() => !props.field || toStored(text.value, activeFields.value).stored !== props.field.expression);
const canApply = computed(() => valid.value && !checking.value && !!name.value.trim() && !!text.value.trim() && changed.value && !props.busy);

let lastCaret = null;
function remember() {
  const node = input.value;
  if (node) lastCaret = { start: node.selectionStart, end: node.selectionEnd };
}
function insert(snippet) {
  const start = lastCaret?.start ?? text.value.length;
  const end = lastCaret?.end ?? text.value.length;
  const next = insertAt(text.value, start, end, snippet);
  text.value = next.value;
  lastCaret = { start: next.caret, end: next.caret };
  nextTick(() => {
    input.value?.focus();
    input.value?.setSelectionRange(next.caret, next.caret);
  });
}
defineExpose({ insert, hasDraft: () => !!text.value.trim() || (!props.field && !!name.value.trim()) });

let timer = 0;
let seq = 0;
async function check() {
  const current = ++seq;
  const { stored, unknown } = toStored(text.value, activeFields.value);
  checking.value = true;
  try {
    const result = await api(`/api/tables/${props.table.id}/formulas/preview`, {
      method: 'POST',
      body: { expression: stored, fieldId: props.field?.id || null, recordIds: props.recordIds.slice(0, 100) },
    });
    if (current !== seq) return;
    const empty = !text.value.trim();
    error.value = empty ? '' : unknown.length ? `找不到欄位：${unknown.join('、')}` : result.valid ? '' : friendlyFormulaError(result.error);
    valid.value = result.valid && !unknown.length && !empty;
    const results = {};
    for (const sample of result.samples || []) {
      results[sample.recordId] = valid.value
        ? { ...sample, steps: substituted(text.value, activeFields.value, sample.inputs) }
        : null;
    }
    emit('preview', { columns: result.columns || [], results, name: name.value.trim(), stored });
  } catch (failure) {
    if (current !== seq) return;
    error.value = failure.message;
    valid.value = false;
  } finally {
    if (current === seq) checking.value = false;
  }
}
function schedule() {
  window.clearTimeout(timer);
  timer = window.setTimeout(check, 250);
}
watch(text, schedule);
watch(() => props.recordIds.join(','), schedule);
watch(name, () => emit('preview', { name: name.value.trim() }));
onMounted(() => {
  check();
  nextTick(() => (props.field ? input.value : nameInput.value)?.focus());
});
onUnmounted(() => window.clearTimeout(timer));

function apply() {
  if (!canApply.value) return;
  emit('apply', { label: name.value.trim(), expression: toStored(text.value, activeFields.value).stored });
}
function onKeydown(event) {
  if (event.key === 'Escape') { event.preventDefault(); emit('cancel'); }
  else if (event.key === 'Enter' && !event.shiftKey) { event.preventDefault(); apply(); }
}
</script>

<template>
  <section class="grid-formula-bar" aria-label="計算欄" @keydown="onKeydown">
    <div class="gfb-row">
      <span class="gfb-fx" aria-hidden="true">ƒx</span>
      <input
        v-if="!field"
        ref="nameInput"
        v-model="name"
        class="form-control gfb-name"
        maxlength="200"
        aria-label="計算欄名稱"
        placeholder="欄位名稱">
      <b v-else class="gfb-name-fixed">{{ field.label }}</b>
      <span class="gfb-eq">=</span>
      <input
        ref="input"
        v-model="text"
        class="form-control gfb-input"
        aria-label="算式"
        placeholder="點或拖下面的表頭，放入欄位"
        @blur="remember"
        @keyup="remember"
        @click="remember">
      <button class="btn btn-mint btn-sm" type="button" :disabled="!canApply" @click="apply">{{ field ? '套用' : '建立' }}</button>
      <button class="btn btn-link btn-sm" type="button" @click="$emit('cancel')">取消</button>
    </div>
    <div class="gfb-row gfb-tools">
      <button v-for="[symbol, label] in operators" :key="symbol" class="btn btn-sm btn-light calc-op" type="button" :aria-label="label" :title="label" @mousedown.prevent @click="insert(symbol)">{{ symbol }}</button>
      <button class="btn btn-sm btn-link" type="button" :aria-expanded="String(showMore)" @mousedown.prevent @click="showMore = !showMore">更多 {{ showMore ? '▴' : '▾' }}</button>
      <span class="gfb-status" :class="{ invalid: error }" aria-live="polite">
        <template v-if="error">⚠ {{ error }}</template>
        <template v-else-if="!text.trim()">點或拖表頭放入欄位，按 Enter {{ field ? '套用' : '建立' }}</template>
        <template v-else-if="field && !changed">算式沒有改變</template>
      </span>
      <button v-if="field" class="btn btn-sm btn-link ms-auto" type="button" @click="$emit('settings', field)">改名稱、刪除…</button>
    </div>
    <div v-if="showMore" class="calc-more">
      <div v-for="item in moreItems" :key="item.label" class="calc-more-item">
        <button class="btn btn-sm btn-light" type="button" @mousedown.prevent @click="insert(item.snippet)">{{ item.label }}</button>
        <small v-if="item.hint" class="text-secondary">{{ item.hint }}</small>
      </div>
    </div>
  </section>
</template>
