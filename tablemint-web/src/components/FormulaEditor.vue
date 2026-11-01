<script setup>
import { computed, onUnmounted, ref, watch } from 'vue';
import { api } from '../api';
import { friendlyFormulaError, insertAt, toDisplay, toStored, usableFields } from '../formulaText';

const props = defineProps({
  table: { type: Object, required: true },
  modelValue: { type: String, default: '' },
  fieldId: { type: String, default: null },
});
const emit = defineEmits(['update:modelValue', 'validity']);

const text = ref(toDisplay(props.modelValue, props.table.fields));
const input = ref(null);
const preview = ref(null);
const checking = ref(false);
const fields = computed(() => usableFields(props.table.fields, props.fieldId));
const converted = computed(() => toStored(text.value, fields.value));
const operators = [
  ['+', '加'], ['-', '減'], ['*', '乘'], ['/', '除'], ['(', '左括號'], [')', '右括號'],
  ['>', '大於'], ['<', '小於'], ['=', '等於'], [',', '逗號'],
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

let timer = 0;
let seq = 0;
async function check() {
  const current = ++seq;
  const { stored, unknown } = converted.value;
  emit('update:modelValue', stored);
  if (!text.value.trim()) {
    preview.value = null;
    emit('validity', false);
    return;
  }
  if (unknown.length) {
    preview.value = { valid: false, error: `找不到欄位：${unknown.join('、')}` };
    emit('validity', false);
    return;
  }
  checking.value = true;
  try {
    const result = await api(`/api/tables/${props.table.id}/formulas/preview`, {
      method: 'POST',
      body: { expression: stored, fieldId: props.fieldId, sampleSize: 3 },
    });
    if (current !== seq) return;
    preview.value = result.valid ? result : { ...result, error: friendlyFormulaError(result.error) };
    emit('validity', result.valid);
  } catch (error) {
    if (current !== seq) return;
    preview.value = { valid: false, error: error.message };
    emit('validity', false);
  } finally {
    if (current === seq) checking.value = false;
  }
}

watch(text, () => {
  window.clearTimeout(timer);
  timer = window.setTimeout(check, 300);
}, { immediate: true });
onUnmounted(() => window.clearTimeout(timer));

function sampleText(sample) {
  if (sample.failure === 'DivideByZero') return '除以零，這筆存檔時會被擋下';
  if (sample.failure === 'Overflow') return '數字太大，無法計算';
  return sample.value == null ? '（空白：有用到的欄位沒填）' : String(sample.value);
}
</script>

<template>
  <div class="formula-editor">
    <textarea
      ref="input"
      v-model="text"
      class="form-control formula-input"
      rows="2"
      aria-label="公式"
      placeholder="點下方欄位與符號組合，例如：[數量] * [單價]"></textarea>
    <div class="formula-palette">
      <span class="formula-palette-title">欄位</span>
      <button v-for="field in fields" :key="field.id" class="btn btn-sm btn-outline-success" type="button" @click="insert(`[${field.label}]`)">{{ field.label }}</button>
      <span v-if="!fields.length" class="small text-secondary">這張表還沒有數字欄位</span>
    </div>
    <div class="formula-palette">
      <span class="formula-palette-title">符號</span>
      <button v-for="[symbol, name] in operators" :key="symbol" class="btn btn-sm btn-light" type="button" :title="name" @click="insert(symbol)">{{ symbol }}</button>
      <button class="btn btn-sm btn-light" type="button" title="條件判斷" @click="insert('IF(')">IF(條件, 是, 否)</button>
      <button class="btn btn-sm btn-light" type="button" title="四捨五入" @click="insert('ROUND(')">ROUND(數值, 位數)</button>
    </div>
    <div class="formula-preview" :class="{ invalid: preview && !preview.valid }" aria-live="polite">
      <template v-if="checking">檢查中…</template>
      <template v-else-if="!preview">輸入公式後，這裡會用現有資料試算。</template>
      <template v-else-if="!preview.valid">⚠ {{ preview.error }}</template>
      <template v-else-if="!preview.samples.length">公式正確。這張表還沒有資料可以試算。</template>
      <template v-else>
        公式正確，用前 {{ preview.samples.length }} 筆資料試算：
        <ul class="mb-0">
          <li v-for="(sample, index) in preview.samples" :key="sample.recordId">第 {{ index + 1 }} 筆 → {{ sampleText(sample) }}</li>
        </ul>
      </template>
    </div>
    <p class="small text-secondary mb-0 mt-1">
      規則：用到的欄位是空白時結果也是空白；除以零的資料不能存檔；不會自動四捨五入，需要時用 ROUND。
    </p>
  </div>
</template>
