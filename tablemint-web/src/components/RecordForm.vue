<script setup>
import { computed, nextTick, onBeforeUnmount, reactive, ref, watch } from 'vue';
import { api } from '../api';
import { canManageSchema, getTable, lookupDisplay, showToast, store } from '../store';
import { fixedNumber } from '../fieldTypes';
import { explainField } from '../fieldSource';
import { listWorkspaceTables, subtableTitle, subtablesOf } from '../subtables';
import LinkPicker from './LinkPicker.vue';
import SubtablePanel from './SubtablePanel.vue';
import { defaultValues, groupIndexes, hiddenFieldIds, layoutItems } from '../formLayout';
import ApprovalPanel from './ApprovalPanel.vue';

const props = defineProps({
  table: { type: Object, required: true },
  record: { type: Object, default: null },
  readonly: { type: Boolean, default: false },
  busy: Boolean,
  preview: { type: Boolean, default: false },
  // 頁面上使用時的精簡版：算式點數字才出現，不列「連到這筆的…」清單（只留子表格）。
  simple: { type: Boolean, default: false },
  // 計算欄縮成表單上方一行摘要（資料區與整頁的單筆，2026-12-01），點一個才出現怎麼算。
  compactCalc: { type: Boolean, default: false },
});
const emit = defineEmits(['save', 'close', 'open-source', 'synced', 'schema-changed']);
const subtableRefs = ref([]);
const approvalRef = ref(null);
const preparing = ref(false);
const formRef = ref(null);
const children = computed(() => {
  if (props.preview) return [];
  const tables = listWorkspaceTables(store.tables, store.tableCache);
  // 新資料還沒存時，只顯示明細（可先填草稿）；「連到這筆的資料」存檔後才可能有。
  return subtablesOf(props.table, tables).filter(child => child.linkField.isDetail || (props.record?.id && !props.simple));
});
const shownSource = reactive({});
const sourceVisible = field => !!explanations.value[field.id] && (!props.simple || shownSource[field.id]);

const fields = computed(() => props.table.fields.filter(field => field.isActive));
const layout = computed(() => layoutItems(props.table));
const locked = computed(() => ['pending', 'approved'].includes(props.record?.approval?.state));
const values = reactive({});
// 新增時先填入表單預設值（後端也會對沒送的欄位補上同樣的值）；未修改的預設值不算草稿。
const defaults = props.record ? {} : defaultValues(props.table, layout.value);
const baseline = reactive({ ...(props.record?.data || defaults) });
const dirty = computed(() => fields.value.some(f => !['lookup','formula'].includes(f.type) && String(values[f.fieldKey] ?? '') !== String(baseline[f.fieldKey] ?? '')));
const lookupText = reactive({});
for (const field of fields.value) {
  if (field.type === 'lookup') {
    const current = props.record?.lookups?.[field.fieldKey];
    lookupText[field.fieldKey] = current == null ? '' : String(current);
    continue;
  }
  const current = props.record ? props.record.data?.[field.fieldKey] : defaults[field.fieldKey];
  values[field.fieldKey] = current == null ? '' : String(current);
}

// 計算欄下方寫出怎麼算（算式與這一筆代入的數字，或統計的對象與條件），看得懂數字從哪來。
const workspaceTables = computed(() => listWorkspaceTables(store.tables, store.tableCache));
const explanations = computed(() => {
  const inputs = {};
  for (const [key, value] of Object.entries({ ...values, ...lookupText })) inputs[key] = value === '' ? null : value;
  const result = {};
  for (const field of fields.value) {
    if (field.type === 'formula') result[field.id] = explainField(field, props.table, workspaceTables.value, inputs);
  }
  return result;
});

// 條件顯示：隱藏的欄位不顯示、不檢查必填，但值保留（與後端規則相同）。
const hidden = computed(() => hiddenFieldIds(props.table, layout.value, values));
const groups = computed(() => groupIndexes(layout.value));
const collapsed = reactive({});
layout.value.forEach((item, index) => { if (!item.fieldId && item.collapsed) collapsed[index] = true; });
function fieldsOfGroup(index) {
  return layout.value.filter((item, i) => item.fieldId && groups.value[i] === index);
}
const inStrip = item => props.compactCalc && item.field?.type === 'formula';
function headingVisible(index) {
  const members = fieldsOfGroup(index);
  return members.length === 0 ? !layout.value[index].visibleWhen : members.some(item => !hidden.value.has(item.fieldId) && !inStrip(item));
}
function fieldVisible(item, index) {
  return !hidden.value.has(item.fieldId) && !collapsed[groups.value[index]] && !inStrip(item);
}
// 一行摘要：版面上看得到的計算欄（依版面順序）；點一個展開它的算式，再點一次收起。
const calcFields = computed(() => props.compactCalc ? layout.value.filter(item => item.field?.type === 'formula' && !hidden.value.has(item.fieldId)).map(item => item.field) : []);
const openCalc = ref('');
function toggleGroup(index) { collapsed[index] = !collapsed[index]; }
/** 收合的群組裡有沒填的必填欄位時先展開並提示，否則瀏覽器無法檢查看不到的欄位。 */
function expandMissingRequired() {
  const missing = [];
  layout.value.forEach((item, index) => {
    const group = groups.value[index];
    if (!item.fieldId || group < 0 || !collapsed[group] || hidden.value.has(item.fieldId)) return;
    const field = item.field;
    if (field.required && !['lookup', 'formula'].includes(field.type) && String(values[field.fieldKey] ?? '').trim() === '') {
      collapsed[group] = false;
      missing.push(field);
    }
  });
  if (missing.length) {
    showToast(`請填寫：${missing.map(item => item.label).join('、')}`, 'error');
    focusField(missing[0].fieldKey);
  }
  return missing.length > 0;
}
/** 展開後把焦點移到第一個沒填的欄位，並讓瀏覽器在欄位旁顯示必填提示。 */
async function focusField(fieldKey) {
  await nextTick();
  const control = formRef.value?.querySelector(`[data-field-key="${CSS.escape(fieldKey)}"] :is(input, select, textarea):not([disabled])`);
  if (!control) return;
  control.focus();
  control.reportValidity?.();
}

function inputType(field) {
  if (field.type === 'date') return 'date';
  if (field.type === 'number') return 'number';
  if (field.textFormat === 'email') return 'email';
  return 'text';
}

let lookupGeneration = 0;
async function refreshLookups() {
  if (props.preview) return;
  const generation = ++lookupGeneration;
  const cache = new Map();
  for (const field of fields.value.filter(item => item.type === 'lookup')) {
    const source = props.table.fields.find(item => item.id === field.lookupSourceFieldId);
    const recordId = source ? values[source.fieldKey] : '';
    if (!source?.linkedTableId || !recordId) {
      lookupText[field.fieldKey] = '';
      continue;
    }
    const cacheKey = `${source.linkedTableId}:${recordId}`;
    if (!cache.has(cacheKey)) {
      cache.set(cacheKey, Promise.all([
        getTable(source.linkedTableId),
        api(`/api/tables/${source.linkedTableId}/records/${recordId}`).catch(() => null),
      ]));
    }
    const [linked, record] = await cache.get(cacheKey);
    if (generation !== lookupGeneration) return;
    lookupText[field.fieldKey] = lookupDisplay(linked, field.lookupTargetFieldId, record);
  }
}

watch(
  () => fields.value
    .filter(field => field.type === 'link')
    .map(field => values[field.fieldKey] || '')
    .join('\n'),
  () => { refreshLookups(); },
  { immediate: true },
);
watch(() => store.linkedRevision, () => { refreshLookups(); });

// 公式預覽交給伺服器，與存檔時是同一段計算程式；這裡只負責把目前輸入送過去。
const formulaError = ref('');
let previewTimer = 0;
let previewSeq = 0;
const hasExpressions = computed(() => fields.value.some(field => field.type === 'formula' && field.expression));

function previewData() {
  const data = {};
  for (const field of fields.value) {
    if (field.type === 'formula' || field.type === 'lookup') continue;
    const raw = values[field.fieldKey];
    if (raw === '' || raw == null) {
      if (props.record) data[field.fieldKey] = null;
      continue;
    }
    if (field.type === 'number') {
      const number = Number(raw);
      if (Number.isFinite(number)) data[field.fieldKey] = number;
    } else {
      data[field.fieldKey] = raw;
    }
  }
  return data;
}

async function applyFormulaPreview() {
  if (!hasExpressions.value || props.readonly || props.preview) return;
  const seq = ++previewSeq;
  try {
    const result = await api(`/api/tables/${props.table.id}/records/preview`, {
      method: 'POST',
      body: { recordId: props.record?.id ?? null, data: previewData() },
    });
    if (seq !== previewSeq) return;
    formulaError.value = result.errors.length ? result.errors.map(error => `${error.label}：無法計算（${error.code === 'formula_divide_by_zero' ? '除以零' : '數字太大'}）`).join('；') : '';
    for (const field of fields.value) {
      if (field.type !== 'formula' || field.rollupLinkFieldId || !field.expression) continue;
      if (!(field.fieldKey in result.values)) continue;
      const next = result.values[field.fieldKey];
      values[field.fieldKey] = next == null ? '' : String(next);
    }
  } catch {
    // 預覽失敗不影響輸入；存檔時伺服器仍會完整驗證。
  }
}

watch(
  () => fields.value
    .filter(field => field.type !== 'formula' && field.type !== 'lookup')
    .map(field => values[field.fieldKey] || '')
    .join('\n'),
  () => {
    window.clearTimeout(previewTimer);
    previewTimer = window.setTimeout(applyFormulaPreview, 250);
  },
  { immediate: true },
);


async function onChildChanged() {
  if (!props.record?.id) return;
  try {
    const fresh = await api(`/api/tables/${props.table.id}/records/${props.record.id}`);
    for (const field of fields.value) {
      if (field.type !== 'formula') continue;
      const current = fresh.data?.[field.fieldKey];
      values[field.fieldKey] = current == null ? '' : String(current);
    }
    syncRecord(fresh);
  } catch (caught) {
    showToast(caught.message, 'error');
  }
}

function collect() {
  const data = {};
  for (const field of fields.value) {
    if (field.type === 'lookup' || field.type === 'formula') continue;
    const raw = values[field.fieldKey];
    if (props.record && String(raw ?? '') === String(baseline[field.fieldKey] ?? '')) continue;
    if (raw === '' || raw == null) {
      if (props.record) data[field.fieldKey] = null;
      continue;
    }
    if (field.type === 'number') {
      const number = Number(raw);
      if (!Number.isFinite(number)) {
        showToast(`${field.label}必須是數字`, 'error');
        return null;
      }
      if (Math.abs(number) > Number.MAX_SAFE_INTEGER) {
        showToast(`${field.label}的數字太大，無法精確保存。`, 'error');
        return null;
      }
      data[field.fieldKey] = number;
    } else {
      data[field.fieldKey] = raw;
    }
  }
  return data;
}

function panels() {
  const value = subtableRefs.value;
  if (Array.isArray(value)) return value.filter(Boolean);
  return value ? [value] : [];
}

async function submit() {
  if (props.readonly || locked.value || props.busy || preparing.value) return;
  if (expandMissingRequired()) return;
  preparing.value = true;
  try {
    const data = collect();
    if (!data) return;
    const openPanels = panels();
    for (const panel of openPanels) {
      if (panel.saveOpenEditor && !await panel.saveOpenEditor()) return;
    }
    const childDrafts = [];
    for (const panel of openPanels) {
      if (!panel.pendingDrafts) continue;
      const drafts = await panel.pendingDrafts();
      if (drafts == null) return;
      childDrafts.push(...drafts);
    }
    emit('save', { data, childDrafts });
  } finally { preparing.value = false; }
}

function openLink(field) {
  const recordId = values[field.fieldKey];
  if (!field.linkedTableId || !recordId) return;
  emit('open-source', { tableId: field.linkedTableId, recordId });
}

function acceptSaved(record) {
  for (const field of fields.value) {
    baseline[field.fieldKey] = record.data?.[field.fieldKey];
    values[field.fieldKey] = record.data?.[field.fieldKey] == null ? '' : String(record.data[field.fieldKey]);
  }
  refreshLookups();
}
function syncRecord(record) {
  for (const field of fields.value) {
    const key = field.fieldKey;
    if (['formula', 'lookup'].includes(field.type) || String(values[key] ?? '') === String(baseline[key] ?? '')) {
      values[key] = record.data?.[key] == null ? '' : String(record.data[key]);
      baseline[key] = record.data?.[key];
    }
  }
  emit('synced', record);
}
function hasDataDraft() { return dirty.value || panels().some(panel => panel.hasDraft?.()); }
function hasDraft() { return hasDataDraft() || approvalRef.value?.hasDraft(); }
function isBusy() { return props.busy || preparing.value || approvalRef.value?.isBusy() || panels().some(panel => panel.isBusy?.()); }
defineExpose({ hasDraft, isBusy, acceptSaved, syncRecord });
onBeforeUnmount(() => { clearTimeout(previewTimer); previewSeq++; lookupGeneration++; });
</script>

<template>
  <form ref="formRef" class="record-fields" @submit.prevent="submit">
    <fieldset class="record-form-controls" :disabled="busy || preparing">
    <ApprovalPanel ref="approvalRef" v-if="record && !preview && (table.approvalEnabled || (record.approval?.state || 'draft') !== 'draft')" :table="table" :record="record" :dirty="hasDataDraft() || busy" @changed="syncRecord" />
    <div v-if="calcFields.length" class="form-calc-strip wide" aria-label="計算結果">
      <button v-for="field in calcFields" :key="field.id" type="button" class="form-calc" :class="{ open: openCalc === field.id }"
        :aria-expanded="String(openCalc === field.id)" title="點一下看怎麼算" @click.prevent="openCalc = openCalc === field.id ? '' : field.id">
        <span>{{ field.label }}</span><b>{{ fixedNumber(field, values[field.fieldKey]) || '—' }}</b>
      </button>
      <small v-if="openCalc && explanations[openCalc]" class="form-source form-calc-source">＝ {{ explanations[openCalc].text }}<template v-if="explanations[openCalc].steps"><br>{{ explanations[openCalc].steps }}</template></small>
    </div>
    <template v-for="(item, index) in layout" :key="item.fieldId || `heading-${index}`">
    <h3 v-if="!item.fieldId && headingVisible(index)" class="wide h5 form-section-title">
      <button type="button" class="section-toggle" :class="{ closed: collapsed[index] }" :aria-expanded="String(!collapsed[index])" @click="toggleGroup(index)">{{ item.title }}</button>
    </h3>
    <label v-for="field in item.field && fieldVisible(item, index) ? [item.field] : []" :key="field.id" class="form-field" :class="{ wide: item.width === 2 }" :data-field-key="field.fieldKey">
      <span>{{ field.label }} <b v-if="field.required">*</b></span>
      <select
        v-if="field.type === 'singleSelect'"
        v-model="values[field.fieldKey]"
        class="form-select"
        :required="field.required && !readonly"
        :disabled="readonly || locked || busy">
        <option value="">請選擇</option>
        <option
          v-for="option in field.options.filter(item => item.isActive || item.value === values[field.fieldKey])"
          :key="option.value"
          :value="option.value">{{ option.label }}</option>
      </select>
      <LinkPicker
        v-else-if="field.type === 'link' && field.linkedTableId"
        v-model="values[field.fieldKey]"
        :linked-table-id="field.linkedTableId"
        :required="field.required && !readonly"
        :disabled="readonly || locked || busy"
        @open="openLink(field)" />
      <template v-else-if="field.type === 'lookup' || field.type === 'formula'">
        <button v-if="simple && explanations[field.id]" type="button" class="form-control lookup-value text-start" :aria-expanded="String(!!shownSource[field.id])"
          title="點一下看怎麼算" @click.prevent="shownSource[field.id] = !shownSource[field.id]">{{ fixedNumber(field, values[field.fieldKey]) || '—' }}</button>
        <input
          v-else
          class="form-control lookup-value"
          :value="field.type === 'formula' ? fixedNumber(field, values[field.fieldKey]) : (lookupText[field.fieldKey] || '')"
          disabled
          readonly
          tabindex="-1"
          aria-readonly="true">
        <small v-if="sourceVisible(field)" class="form-source">＝ {{ explanations[field.id].text }}<template v-if="explanations[field.id].steps"><br>{{ explanations[field.id].steps }}</template></small>

      </template>
      <input
        v-else
        v-model="values[field.fieldKey]"
        class="form-control"
        :type="inputType(field)"
        :required="field.required && !readonly"
        :disabled="readonly || locked || busy"
        :step="field.type === 'number' ? (field.numberMode === 'integer' ? '1' : 'any') : undefined"
        :min="field.min"
        :max="field.max"
        :minlength="field.minLength"
        :maxlength="field.maxLength">
    </label>
    </template>
    <p v-if="formulaError" class="text-danger small wide mb-0">⚠ {{ formulaError }}，這樣的內容無法存檔。</p>
    <SubtablePanel
      v-for="child in children"
      :key="`${child.table.id}:${child.linkField.id}`"
      ref="subtableRefs"
      class="wide"
      :title="subtableTitle(child, children)"
      :table="child.table"
      :link-field="child.linkField"
      :parent-record-id="record?.id || ''"
      :readonly="readonly || locked || busy || !child.linkField.isDetail"
      :reference="!child.linkField.isDetail"
      :parent-table="table"
      :parent-values="values"
      @open-link="emit('open-source', $event)"
      @changed="onChildChanged" />
    <div v-if="!preview" class="wide d-flex justify-content-end gap-2 mt-2">
      <button class="btn btn-link" type="button" @click="$emit('close')">{{ readonly ? '關閉' : '取消' }}</button>
      <button v-if="!readonly && !locked" class="btn btn-mint" :disabled="busy || preparing || (record && !hasDataDraft())" type="submit">{{ record ? '儲存變更' : '儲存資料' }}</button>
    </div>
    </fieldset>
  </form>
</template>

<style scoped>
.section-toggle { all: unset; cursor: pointer; display: inline-flex; align-items: center; gap: 8px; }
.section-toggle::before { content: '▾'; font-size: .8em; color: var(--muted); }
.section-toggle.closed::before { content: '▸'; }
.section-toggle:focus-visible { outline: 2px solid var(--mint-dark); outline-offset: 2px; border-radius: 4px; }
.form-source { display: block; margin-top: 2px; color: var(--muted); font-size: .8rem; line-height: 1.35; overflow-wrap: anywhere; }
</style>
