<script setup>
import { computed, nextTick, onMounted, onUnmounted, ref, watch } from 'vue';
import { api } from '../api';
import { friendlyFormulaError, insertAt, substituted, toDisplay, toStored } from '../formulaText';
import { store } from '../store';
import { listWorkspaceTables, subtablesOf } from '../subtables';

// 格線上方的計算列（像 Excel 的資料編輯列）：「名稱 = 算式」。
// 點格線表頭放入欄位；每列結果由伺服器用目前頁面的資料試算（/formulas/preview 帶 recordIds），前端只轉換名稱與符號。
const props = defineProps({
  table: { type: Object, required: true },
  recordIds: { type: Array, default: () => [] },
  field: { type: Object, default: null }, // 修改既有計算欄時帶入
  busy: { type: Boolean, default: false },
});
const emit = defineEmits(['preview', 'apply', 'cancel', 'settings', 'add-rollup']);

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
  { snippet: 'IFBLANK(', label: '空白時改用', hint: 'IFBLANK(值, 空白時改用)，例：IFBLANK([期初庫存], 0)' },
  { snippet: 'BLANK()', label: '留空', hint: 'BLANK() 讓結果空白，例：IF([筆數] < 10, BLANK(), [合計] ÷ 90)' },
  { snippet: ' > ', label: '大於 >' },
  { snippet: ' < ', label: '小於 <' },
  { snippet: ' = ', label: '等於 =' },
  { snippet: ', ', label: '逗號 ,' },
];
// 子表格的數字欄：點了就加總進來。已有同樣的加總欄就直接放入；新計算欄的算式還空著時，這欄本身就是加總；
// 否則先在這張表加一欄「小計加總」再放入算式（加總先算，算式可以再用它）。
// 一般連結也算：例如供應商可以加「連到這裡的商品」筆數。子表格排前面。
const sums = computed(() => subtablesOf(props.table, listWorkspaceTables(store.tables, store.tableCache))
  .map(child => ({
    ...child,
    sources: [
      ...child.table.fields.filter(item => item.isActive && ['number', 'formula'].includes(item.type)),
      { ...child.linkField, label: '筆數', count: true },
    ],
  })));
const rollup = ref(null); // { child, source }：這個新計算欄就是加總
const shortLabel = value => String(value || '').replace(/\s*\([^)]*\)\s*$/, '');
const sumText = item => `${item.source.count ? '' : 'Σ '}${item.child.table.name}的${item.source.count ? '筆數' : shortLabel(item.source.label)}`;
function pickSum(child, source) {
  const existing = props.table.fields.find(item => item.isActive && item.type === 'formula' &&
    item.rollupLinkFieldId === child.linkField.id && item.rollupSourceFieldId === source.id && item.id !== props.field?.id);
  if (existing) { rollup.value = null; insert(`[${existing.label}]`); return; }
  if (!props.field && !text.value.trim()) {
    rollup.value = { child, source };
    if (!name.value.trim()) {
      const base = source.count ? `${child.table.name}筆數` : `${shortLabel(source.label)}加總`;
      const taken = new Set(props.table.fields.map(item => item.label));
      let next = base;
      for (let index = 2; taken.has(next); index++) next = `${base} ${index}`;
      name.value = next;
    }
    nextTick(() => nameInput.value?.focus());
    return;
  }
  emit('add-rollup', {
    linkField: child.linkField,
    sourceFieldId: source.id,
    label: source.count ? `${child.table.name}筆數` : `${shortLabel(source.label)}加總`,
  });
}
// 小數位數跟算式一起按「套用／建立」才生效（後端存四捨五入後的值）。
const decimals = ref(props.field?.decimals ?? '');
const decimalChoices = [0, 1, 2, 3, 4, 6];
const decimalsChanged = computed(() => String(decimals.value) !== String(props.field?.decimals ?? ''));
const exprChanged = computed(() => !props.field || toStored(text.value, activeFields.value).stored !== props.field.expression);
const changed = computed(() => exprChanged.value || decimalsChanged.value);
const canApply = computed(() => !props.busy && !!name.value.trim() && (rollup.value
  ? true
  : valid.value && !checking.value && !!text.value.trim() && changed.value));
const decimalsValue = () => decimals.value === '' ? null : Number(decimals.value);
watch(decimals, () => emit('preview', { decimals: decimalsValue() }), { immediate: true });

let lastCaret = null;
function remember() {
  const node = input.value;
  if (node) lastCaret = { start: node.selectionStart, end: node.selectionEnd };
}
function insert(snippet) {
  rollup.value = null;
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
defineExpose({ insert, hasDraft: () => !!text.value.trim() || !!rollup.value || (!props.field && !!name.value.trim()) });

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
  if (rollup.value) {
    emit('apply', { label: name.value.trim(), rollupLinkFieldId: rollup.value.child.linkField.id, rollupSourceFieldId: rollup.value.source.id, decimals: decimalsValue() });
    return;
  }
  emit('apply', {
    label: name.value.trim(),
    expression: exprChanged.value ? toStored(text.value, activeFields.value).stored : null,
    decimals: decimalsChanged.value || !props.field ? decimalsValue() : undefined,
  });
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
      <span v-if="rollup" class="gfb-rollup">
        <span>{{ sumText(rollup) }}</span>
        <button class="btn btn-link btn-sm" type="button" aria-label="改用算式" title="改用算式" @click="rollup = null; nextTick(() => input?.focus())">✕</button>
      </span>
      <input
        v-else
        ref="input"
        v-model="text"
        class="form-control gfb-input"
        aria-label="算式"
        placeholder="點或拖下面的表頭，放入欄位"
        @blur="remember"
        @keyup="remember"
        @click="remember">
      <button class="btn btn-mint btn-sm" type="button" :disabled="!canApply" @click="apply">{{ field ? '套用' : '建立' }}</button>
      <button class="btn btn-outline-secondary btn-sm" type="button" title="不建立，關閉（Esc）" @click="$emit('cancel')">取消</button>
    </div>
    <div class="gfb-row gfb-tools">
      <button v-for="[symbol, label] in operators" :key="symbol" class="btn btn-sm btn-light calc-op" type="button" :aria-label="label" :title="label" @mousedown.prevent @click="insert(symbol)">{{ symbol }}</button>
      <button class="btn btn-sm btn-link" type="button" :aria-expanded="String(showMore)" @mousedown.prevent @click="showMore = !showMore">更多 {{ showMore ? '▴' : '▾' }}</button>
      <span class="gfb-status" :class="{ invalid: error }" aria-live="polite">
        <template v-if="rollup">按 Enter 建立</template>
        <template v-else-if="error">⚠ {{ error }}</template>
        <template v-else-if="!text.trim()">點或拖表頭放入欄位，按 Enter {{ field ? '套用' : '建立' }}</template>
        <template v-else-if="field && !changed">算式沒有改變</template>
      </span>
      <label class="gfb-decimals ms-auto"><span>小數</span>
        <select v-model="decimals" class="form-select form-select-sm" aria-label="小數位數">
          <option value="">不限</option>
          <option v-for="n in decimalChoices" :key="n" :value="n">{{ n === 0 ? '整數' : `${n} 位` }}</option>
        </select>
      </label>
      <button v-if="field" class="btn btn-sm btn-link" type="button" @click="$emit('settings', field)">改名稱、刪除…</button>
    </div>
    <div v-for="child in sums" :key="child.linkField.id" class="gfb-row gfb-sums">
      <span class="gfb-sums-label">{{ child.linkField.isDetail ? '子表格' : '連到這裡的' }}「{{ child.table.name }}」</span>
      <button v-for="source in child.sources" :key="source.id" class="btn btn-sm btn-light" type="button" :disabled="busy"
        :title="source.count ? `算每筆底下有幾列「${child.table.name}」` : `加總每筆底下「${child.table.name}」的「${source.label}」`"
        @mousedown.prevent @click="pickSum(child, source)">{{ source.count ? '筆數' : `Σ ${shortLabel(source.label)}` }}</button>
    </div>
    <div v-if="showMore" class="calc-more">
      <div v-for="item in moreItems" :key="item.label" class="calc-more-item">
        <button class="btn btn-sm btn-light" type="button" @mousedown.prevent @click="insert(item.snippet)">{{ item.label }}</button>
        <small v-if="item.hint" class="text-secondary">{{ item.hint }}</small>
      </div>
    </div>
  </section>
</template>
