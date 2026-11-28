<script setup>
import AppIcon from './AppIcon.vue';
import { computed, nextTick, ref, watch } from 'vue';
import { lookupPayloads, lookupReadableTypes } from '../fieldBatch';
import { api } from '../api';
import { conversionSummary, convertibleTypes, fieldTypeNames, usageText } from '../fieldTypes';
import { fieldTypeLabel, getTable, store } from '../store';
import FormulaEditor from './FormulaEditor.vue';
import FieldRules from './FieldRules.vue';

const props = defineProps({
  table: { type: Object, required: true },
  field: { type: Object, required: true },
  busy: { type: Boolean, default: false },
});
const emit = defineEmits(['rename', 'remove', 'change-formula', 'change-decimals', 'convert', 'update-rules', 'save-preset', 'add-lookups', 'open-table', 'open-field', 'close']);
const label = ref(props.field.label);
const expression = ref(props.field.expression || '');
const formulaValid = ref(false);
const picked = ref([]);
const baseline = JSON.stringify({ label:label.value, expression:expression.value });
const rules = ref(null);
const hasRules = computed(() => !['formula', 'lookup'].includes(props.field.type));
const hasDraft = () => baseline !== JSON.stringify({ label:label.value, expression:expression.value }) || picked.value.length > 0 || newType.value !== props.field.type || !!rules.value?.hasDraft();
const pending = ref(null), warning = ref(null);
async function request(action, value) {
  const otherDraft = picked.value.length > 0 ||
    (action === 'rename' ? expression.value !== (props.field.expression || '') :
      action === 'change-formula' ? label.value !== props.field.label :
        baseline !== JSON.stringify({ label:label.value, expression:expression.value }));
  if (otherDraft) { pending.value = { action, value }; await nextTick(); warning.value?.querySelector('button')?.focus(); }
  else emit(action, value);
}
function confirmAction() { const action = pending.value; pending.value = null; emit(action.action, action.value); }
defineExpose({ hasDraft });
// 改類型：選了新類型先由後端試算（不寫入），寫出會轉幾筆、清空幾筆，按「改成…」才真的轉。
const canConvert = computed(() => convertibleTypes.includes(props.field.type));
const newType = ref(props.field.type);
const preview = ref(null), previewError = ref(''), previewing = ref(false);
let previewSeq = 0;
async function runPreview(type) {
  preview.value = null; previewError.value = '';
  if (type === props.field.type) return;
  const seq = ++previewSeq;
  previewing.value = true;
  try {
    const result = await api(`/api/tables/${props.table.id}/fields/${props.field.id}/convert`, {
      method: 'POST', body: { type, expectedVersion: props.table.version, dryRun: true },
    });
    if (seq === previewSeq) preview.value = result;
  } catch (error) {
    if (seq === previewSeq) previewError.value = error.body?.code === 'field_in_use' ? usageText(error.body.usages) : error.message;
  } finally {
    if (seq === previewSeq) previewing.value = false;
  }
}
watch(newType, runPreview);
// 載入最新結構後（例如 409）重新試算，避免照舊的筆數清空資料。
watch(() => props.table.version, () => { if (newType.value !== props.field.type) runPreview(newType.value); });
const previewText = computed(() => conversionSummary(preview.value, newType.value));
function convert() {
  if (!preview.value) return;
  emit('convert', { type: newType.value, clearInvalid: preview.value.failed > 0 });
}
// 小數位數：選了就套用並重算（後端存四捨五入後的值）。
const decimalChoices = [0, 1, 2, 3, 4, 6];
function changeDecimals(event) {
  const value = event.target.value === '' ? null : Number(event.target.value);
  if (value !== (props.field.decimals ?? null)) emit('change-decimals', value);
}

// 帶入欄：寫出從哪個連結欄帶入，點了打開那個連結欄的設定（要多帶或取消帶入都在那裡）。
const lookupLink = computed(() => props.field.type === 'lookup' ? props.table.fields.find(item => item.id === props.field.lookupSourceFieldId) || null : null);
function keepEditing() { pending.value = null; }
const typeName = computed(() => fieldTypeLabel(props.field).replace(/\s*\(.*\)$/, ''));
// 加總／筆數欄：說清楚統計哪張表的哪一欄。
const rollupText = computed(() => {
  if (props.field.type !== 'formula' || !props.field.rollupLinkFieldId) return '';
  const child = store.tables.find(item => item.fields?.some(field => field.id === props.field.rollupLinkFieldId));
  if (!child) return '統計的資料表已不存在';
  if (props.field.rollupSourceFieldId === props.field.rollupLinkFieldId) return `算底下有幾筆「${child.name}」`;
  const source = child.fields.find(field => field.id === props.field.rollupSourceFieldId);
  return `加總底下「${child.name}」的「${source?.label || '已刪除的欄位'}」`;
});

// 連結欄：寫出連到哪張表（可直接開啟），並在這裡勾選要自動帶入的欄位。
const isLink = computed(() => props.field.type === 'link' && !!props.field.linkedTableId);
const target = ref(null), targetError = ref('');
const linkedName = computed(() => target.value?.name || store.tables.find(item => item.id === props.field.linkedTableId)?.name || '');
const existingTargets = computed(() => new Set(props.table.fields
  .filter(item => item.isActive && item.type === 'lookup' && item.lookupSourceFieldId === props.field.id)
  .map(item => item.lookupTargetFieldId)));
const lookupChoices = computed(() => (target.value?.fields || []).filter(item =>
  item.isActive && lookupReadableTypes.includes(item.type)));
async function loadTarget() {
  targetError.value = '';
  try { target.value = await getTable(props.field.linkedTableId); }
  catch (caught) { targetError.value = caught.message; }
}
watch(() => props.field.id, () => { picked.value = []; if (isLink.value) loadTarget(); }, { immediate: true });
function addLookups() {
  if (!picked.value.length || !target.value) return;
  emit('add-lookups', lookupPayloads({
    linkField: props.field,
    targetTable: target.value,
    fieldIds: picked.value,
    takenKeys: props.table.fields.map(item => item.fieldKey),
  }));
}
</script>

<template>
  <div class="field-settings"><fieldset :disabled="busy">
    <section v-if="pending" ref="warning" class="alert alert-warning" role="alert">
      <p>{{ picked.length ? '勾選的帶入欄位還沒加入，會被放棄。' : '名稱或算式還沒儲存，會被放棄。' }}</p>
      <button type="button" class="btn btn-outline-secondary me-2" @click="keepEditing">繼續編輯</button>
      <button type="button" class="btn btn-danger" @click="confirmAction">放棄其他草稿並繼續</button>
    </section>
    <p v-if="isLink" class="field-relation">
      <span class="text-secondary">{{ field.isDetail ? '上層' : '連到' }}</span>
      <button class="btn btn-link" type="button" @click="$emit('open-table', field.linkedTableId)">{{ linkedName || '已刪除的資料表' }} <AppIcon name="link" :size="12" /></button>
      <span v-if="field.isDetail" class="text-secondary">（這張表是它的子表格）</span>
    </p>
    <p v-else-if="lookupLink" class="field-relation">
      <span class="text-secondary">從連結欄</span>
      <button class="btn btn-link" type="button" @click="$emit('open-field', lookupLink)">{{ lookupLink.label }}</button>
      <span class="text-secondary">帶入</span>
    </p>
    <div v-else-if="canConvert" class="field-type-change">
      <label class="field-inline-row">
        <span class="small text-secondary">類型</span>
        <select v-model="newType" class="form-select form-select-sm" aria-label="欄位類型">
          <option v-for="type in convertibleTypes" :key="type" :value="type">{{ fieldTypeNames[type] }}</option>
        </select>
      </label>
      <template v-if="newType !== field.type">
        <p v-if="previewing" class="small text-secondary mb-1" role="status">檢查資料中…</p>
        <p v-else-if="previewError" class="small text-danger mb-1" role="alert">{{ previewError }}</p>
        <p v-else-if="preview" class="small mb-1" role="status">{{ previewText }}</p>
        <div class="d-flex gap-2">
          <button class="btn btn-mint btn-sm" type="button" :disabled="busy || !preview" @click="convert">改成{{ fieldTypeNames[newType] }}</button>
          <button class="btn btn-outline-secondary btn-sm" type="button" @click="newType = field.type">取消</button>
        </div>
      </template>
    </div>
    <p v-else class="small text-secondary">類型：{{ typeName }}</p>
    <p v-if="rollupText" class="field-rollup-summary">{{ rollupText }}</p>
    <form class="field-rename" @submit.prevent="label.trim() && request('rename', label.trim())">
      <input v-model="label" class="form-control" required maxlength="200" aria-label="欄位名稱">
      <button class="btn btn-mint" type="submit" :disabled="busy || !label.trim() || label.trim() === field.label">改名稱</button>
    </form>

    <FieldRules v-if="hasRules" ref="rules" :key="`${field.id}-${table.version}`" class="mt-3" :field="field" :busy="busy" @save="$emit('update-rules', $event)" />

    <form v-if="field.type === 'formula' && field.expression" class="mt-3" @submit.prevent="formulaValid && expression !== field.expression && request('change-formula', expression)">
      <span class="small fw-semibold">算式</span>
      <FormulaEditor v-model="expression" :table="table" :field-id="field.id" :name="label" @validity="formulaValid = $event" />
      <div class="d-flex justify-content-end align-items-center gap-2 mt-2">
        <button class="btn btn-mint btn-sm" type="submit" :disabled="busy || !formulaValid || expression === field.expression">儲存並重算</button>
      </div>
    </form>

    <label v-if="field.type === 'formula'" class="field-inline-row mt-3">
      <span class="small fw-semibold">小數位數</span>
      <select class="form-select form-select-sm" aria-label="小數位數" :disabled="busy" @change="changeDecimals">
        <option value="" :selected="field.decimals == null">不限</option>
        <option v-for="n in decimalChoices" :key="n" :value="n" :selected="field.decimals === n">{{ n === 0 ? '整數' : `${n} 位` }}</option>
      </select>
    </label>

    <fieldset v-if="isLink && !field.isDetail" class="field-lookups">
      <legend class="form-legend">從「{{ linkedName }}」帶過來顯示</legend>
      <div v-if="targetError" class="alert alert-danger" role="alert">{{ targetError }} <button type="button" class="btn btn-link" @click="loadTarget">重試</button></div>
      <p v-else-if="!target" class="small text-secondary" role="status">讀取中…</p>
      <p v-else-if="!lookupChoices.length" class="small text-secondary">「{{ linkedName }}」沒有可帶入的欄位</p>
      <template v-else>
        <div class="choice-list choice-inline">
          <label v-for="item in lookupChoices" :key="item.id" class="choice" :class="{ 'is-existing': existingTargets.has(item.id) }">
            <input v-if="existingTargets.has(item.id)" type="checkbox" checked disabled>
            <input v-else v-model="picked" type="checkbox" :value="item.id">
            <span>{{ item.label }}</span>
          </label>
        </div>
        <div class="d-flex justify-content-end mt-2">
          <button class="btn btn-mint btn-sm" type="button" :disabled="busy || !picked.length" @click="addLookups">{{ picked.length ? `加入 ${picked.length} 個帶入欄位` : '加入帶入欄位' }}</button>
        </div>
      </template>
    </fieldset>

    <div class="field-settings-actions mt-3">
      <button v-if="canConvert" class="btn btn-outline-secondary btn-sm" type="button" :disabled="busy" @click="$emit('save-preset')">存成常用欄位</button>
      <button class="btn btn-outline-danger btn-sm ms-auto" type="button" :disabled="busy" @click="request('remove')">刪除欄位</button>
    </div>
  </fieldset></div>
</template>
