<script setup>
import { computed, onUnmounted, ref, watch } from 'vue';
import { api, buildQuery } from '../api';
import { displayFieldOf } from '../store';
import { friendlyFormulaError, insertAt, sampleResult, substituted, toDisplay, toStored } from '../formulaText';

// 像 Excel：上面是算式，下面是用真實資料排的小試算表；點表頭把欄位放進算式，最右欄即時顯示代入過程與結果。
// 可用欄位與試算都由伺服器決定（/formulas/preview），前端只做名稱與符號轉換。
const props = defineProps({
  table: { type: Object, required: true },
  modelValue: { type: String, default: '' },
  fieldId: { type: String, default: null },
  name: { type: String, default: '' },
});
const emit = defineEmits(['update:modelValue', 'validity']);

const text = ref(toDisplay(props.modelValue, props.table.fields));
const input = ref(null);
const preview = ref(null);
const checking = ref(false);
const showMore = ref(false);
const columns = computed(() => (preview.value?.columns || [])
  .map(key => props.table.fields.find(field => field.fieldKey === key))
  .filter(Boolean));
const activeFields = computed(() => props.table.fields.filter(field => field.isActive && field.id !== props.fieldId));
const converted = computed(() => toStored(text.value, activeFields.value));
const resultName = computed(() => props.name.trim() || '結果');
const operators = [['+', '加'], ['-', '減'], ['×', '乘'], ['÷', '除'], ['(', '左括號'], [')', '右括號']];
const moreItems = [
  { snippet: 'IF(', label: '如果…否則', hint: 'IF(條件, 成立時, 不成立時)　例：IF([數量] > 10, 0.9, 1)' },
  { snippet: 'ROUND(', label: '四捨五入', hint: 'ROUND(數值, 小數位數)　例：ROUND([小計] × 1.05, 0)' },
  { snippet: 'IFBLANK(', label: '空白時改用', hint: 'IFBLANK(值, 空白時改用)　例：IFBLANK([期初庫存], 0)' },
  { snippet: 'BLANK()', label: '留空', hint: 'BLANK() 讓結果空白　例：IF([筆數] < 10, BLANK(), [合計] ÷ 90)' },
  { snippet: '>', label: '大於' },
  { snippet: '<', label: '小於' },
  { snippet: '=', label: '等於' },
  { snippet: ',', label: '逗號' },
];

function insert(snippet) {
  const node = input.value;
  const start = node?.selectionStart ?? text.value.length;
  const end = node?.selectionEnd ?? text.value.length;
  const next = insertAt(text.value, start, end, snippet);
  text.value = next.value;
  requestAnimationFrame(() => {
    node?.focus();
    node?.setSelectionRange(next.caret, next.caret);
  });
}

// 每列前面顯示這筆的名稱（顯示欄位，沒有時用第一個有文字的帶入欄），讓人知道試算的是哪一筆。
const rowNames = ref({});
const namedIds = new Set();
async function loadRowNames(samples) {
  const ids = samples.map(sample => sample.recordId).filter(id => !namedIds.has(id));
  if (!ids.length) return;
  ids.forEach(id => namedIds.add(id));
  try {
    const page = await api(`/api/tables/${props.table.id}/records?${buildQuery({ page: 1, pageSize: ids.length, ids: ids.join(',') })}`);
    const display = displayFieldOf(props.table);
    const next = { ...rowNames.value };
    for (const record of page.items || []) {
      const own = display ? record.data?.[display.fieldKey] : null;
      const looked = Object.values(record.lookups || {}).find(value => value && Number.isNaN(Number(value)));
      next[record.id] = own || looked || '';
    }
    rowNames.value = next;
  } catch { /* 名稱只是輔助，讀不到就留空 */ }
}

let timer = 0;
let seq = 0;
async function check() {
  const current = ++seq;
  const { stored, unknown } = converted.value;
  emit('update:modelValue', stored);
  emit('validity', false);
  checking.value = true;
  try {
    const result = await api(`/api/tables/${props.table.id}/formulas/preview`, {
      method: 'POST',
      body: { expression: stored, fieldId: props.fieldId, sampleSize: 5 },
    });
    if (current !== seq) return;
    let error = result.valid ? null : friendlyFormulaError(result.error);
    if (unknown.length) error = `找不到欄位：${unknown.join('、')}`;
    if (!text.value.trim()) error = null;
    preview.value = { ...result, valid: result.valid && !unknown.length, error };
    loadRowNames(result.samples || []);
    emit('validity', preview.value.valid && !!text.value.trim());
  } catch (error) {
    if (current !== seq) return;
    preview.value = { valid: false, error: error.message, samples: preview.value?.samples || [], columns: preview.value?.columns || [] };
  } finally {
    if (current === seq) checking.value = false;
  }
}

watch(text, () => {
  window.clearTimeout(timer);
  timer = window.setTimeout(check, 300);
}, { immediate: true });
onUnmounted(() => window.clearTimeout(timer));

function worked(sample) {
  const result = sampleResult(sample);
  if (!preview.value?.valid || !text.value.trim()) return { text: '—', bad: false };
  const steps = substituted(text.value, activeFields.value, sample.inputs);
  return { ...result, text: steps && steps !== result.text ? `${steps} = ${result.text}` : result.text };
}
function inputText(sample, field) {
  const value = sample.inputs?.[field.fieldKey];
  return value == null ? '' : String(value);
}
</script>

<template>
  <div class="formula-editor">
    <div class="calc-bar">
      <label class="calc-name" for="calc-expression">{{ resultName }} =</label>
      <textarea
        id="calc-expression"
        ref="input"
        v-model="text"
        class="form-control formula-input"
        rows="2"
        aria-label="算式"
        placeholder="點下方表頭放入欄位，例如 [數量] × [單價]"></textarea>
    </div>
    <div class="formula-palette">
      <button v-for="[symbol, label] in operators" :key="symbol" class="btn btn-sm btn-light calc-op" type="button" :title="label" :aria-label="label" @click="insert(symbol)">{{ symbol }}</button>
      <button class="btn btn-sm btn-link" type="button" :aria-expanded="showMore" @click="showMore = !showMore">更多 {{ showMore ? '▴' : '▾' }}</button>
    </div>
    <div v-if="showMore" class="calc-more">
      <div v-for="item in moreItems" :key="item.label" class="calc-more-item">
        <button class="btn btn-sm btn-light" type="button" @click="insert(item.snippet)">{{ item.label }}</button>
        <small v-if="item.hint" class="text-secondary">{{ item.hint }}</small>
      </div>
    </div>

    <p v-if="columns.length" class="small text-secondary mb-1 mt-2">點表頭放入欄位</p>
    <p v-else-if="preview" class="small text-secondary mb-1 mt-2">這張表還沒有數字欄位，先新增一個數字欄。</p>
    <div class="calc-sheet-wrap">
      <table class="calc-sheet">
        <thead>
          <tr>
            <th scope="col" class="calc-row-name"><span class="visually-hidden">資料</span></th>
            <th v-for="field in columns" :key="field.id" scope="col">
              <button type="button" class="calc-col" :title="`放入「${field.label}」`" @click="insert(`[${field.label}]`)">{{ field.label }}</button>
            </th>
            <th scope="col" class="calc-result">{{ resultName }}</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="(sample, index) in preview?.samples || []" :key="sample.recordId">
            <th scope="row" class="calc-row-name">{{ rowNames[sample.recordId] || `第 ${index + 1} 筆` }}</th>
            <td v-for="field in columns" :key="field.id" :class="{ 'calc-blank': inputText(sample, field) === '' }">{{ inputText(sample, field) || '空白' }}</td>
            <td class="calc-result" :class="{ bad: worked(sample).bad }">{{ worked(sample).text }}</td>
          </tr>
          <tr v-if="preview && !preview.samples?.length">
            <td :colspan="columns.length + 2" class="text-secondary">還沒有資料可試算</td>
          </tr>
        </tbody>
      </table>
    </div>
    <p class="formula-status" :class="{ invalid: preview?.error }" aria-live="polite">
      <template v-if="checking && !preview">讀取中…</template>
      <template v-else-if="preview?.error">⚠ {{ preview.error }}</template>
    </p>
  </div>
</template>
