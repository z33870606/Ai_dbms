<script setup>
import AppIcon from './AppIcon.vue';
import { computed, reactive, ref, watch } from 'vue';
import { api, buildQuery } from '../api';
import { canInlineEdit, parseInlineValue } from '../inlineValue';
import {
  canEditRecords,
  canManageSchema,
  confirmAction,
  getTable,
  lookupDisplay,
  recordLabel,
  showToast,
  store,
} from '../store';
import { subtableColumns } from '../subtables';
import { cellText, summaryFields } from '../dataArea';
import { defaultValues, hiddenFieldIds, layoutItems } from '../formLayout';
import DataGrid from './DataGrid.vue';
import InlineCell from './InlineCell.vue';
import LinkPicker from './LinkPicker.vue';

const props = defineProps({
  title: { type: String, required: true },
  table: { type: Object, required: true },
  linkField: { type: Object, required: true },
  parentRecordId: { type: String, default: '' },
  readonly: { type: Boolean, default: false },
  // 一般連結的反向清單：只顯示、可開啟，不在這裡新增／修改／刪除。
  reference: { type: Boolean, default: false },
  // 上層資料表與目前值：顯示欄位下方的合計，以及一鍵在上層加「加總／筆數」欄。
  parentTable: { type: Object, default: null },
  parentValues: { type: Object, default: () => ({}) },
});
const emit = defineEmits(['open-link', 'changed']);
// 底部合計和主格線一樣：這一筆底下全部資料的數字欄合計（後端算），列首寫筆數。
// 要在上層加「加總／筆數」欄，到上層格線的「▤ 子表格」欄表頭（同一件事只留一個入口）。
const subTotals = ref(null); // { count, sums }
let totalsSeq = 0;
const numberColumns = computed(() => columns.value.filter(field => ['number', 'formula'].includes(field.type)));
const showFooter = computed(() => !props.reference && !!subTotals.value && serverItems.value.length > 0);
const totalText = field => {
  const value = subTotals.value?.sums?.[field.id];
  return value == null ? '' : Number(value).toLocaleString('zh-TW', { maximumFractionDigits: 10 });
};
async function loadTotals() {
  const seq = ++totalsSeq;
  if (!live.value || props.reference || !numberColumns.value.length) { subTotals.value = null; return; }
  try {
    const result = await api(`/api/tables/${props.table.id}/reports/totals`, { method: 'POST', body: {
      definition: { filters: [{ fieldId: props.linkField.id, operator: 'eq', value: props.parentRecordId }] },
      fieldIds: numberColumns.value.map(field => field.id),
    } });
    if (seq === totalsSeq) subTotals.value = result;
  } catch { if (seq === totalsSeq) subTotals.value = null; }
}
const editingKey = ref('');
const inlineIssues = reactive({});
const inlineBusy = ref(false);
const editorConflict = ref(false);
const editorBusy = ref(false);
let openTimer = 0;

// 「連到這筆的…」（2026-12-01）：小表格，新的在前，先只列 5 筆，「看全部」才分頁列出全部。
const REFERENCE_FIRST = 5;
const referenceAll = ref(false);
const referencePreview = computed(() => props.reference && !referenceAll.value);
const pageSize = 20;
const size = computed(() => referencePreview.value ? REFERENCE_FIRST : pageSize);
const page = ref(1);
// 小表格的欄：日期、狀態等摘要欄位（不含指回這筆的連結），最多 3 欄。
const referenceColumns = computed(() => summaryFields(props.table).filter(field => field.id !== props.linkField.id && field.type !== 'link').slice(0, 3));
const serverItems = ref([]);
const total = ref(0);
const drafts = ref([]);
const labels = ref({});
const loading = ref(false);
const error = ref('');
const editorOpen = ref(false);
const editing = ref(null);
const values = reactive({});
const lookupText = reactive({});

const live = computed(() => Boolean(props.parentRecordId));
// 上層已存檔：子表格和主表格同一套格線（點格子改、最下面一列新增、⤢ 開整筆）。
// 上層還沒存檔時沒有 Id 可連，先用下方的小表單暫存，儲存上層時一起建立。
const grid = ref(null);
const fixedData = computed(() => ({ [props.linkField.fieldKey]: props.parentRecordId }));
async function onGridSaved(saved) {
  const index = serverItems.value.findIndex(item => item.id === saved.id);
  if (index >= 0) serverItems.value.splice(index, 1, { ...serverItems.value[index], ...saved });
  await load();
  emit('changed');
}
async function onGridCreated() { await load(); emit('changed'); }
function openRow(record) { emit('open-link', { tableId: props.table.id, recordId: record.id }); }
const editable = computed(() => !props.readonly && canEditRecords());
const columns = computed(() => subtableColumns(props.table, props.linkField));
const rows = computed(() => (live.value ? serverItems.value : drafts.value));
const pageCount = computed(() => Math.max(1, Math.ceil(total.value / pageSize)));
const countLabel = computed(() => (live.value ? total.value : drafts.value.length));

function blankValues(source) {
  if (props.parentRecordId) values[props.linkField.fieldKey] = props.parentRecordId;
  // 新增明細時帶入明細表的表單預設值，與後端補值一致。
  const defaults = source ? {} : defaultValues(props.table, layoutItems(props.table));
  for (const field of columns.value) {
    if (field.type === 'lookup') {
      const current = source?.lookups?.[field.fieldKey];
      lookupText[field.fieldKey] = current == null ? '' : String(current);
      continue;
    }
    const current = source ? source.data?.[field.fieldKey] : defaults[field.fieldKey];
    values[field.fieldKey] = current == null ? '' : String(current);
  }
}

function openCreate() {
  if (editorBusy.value) return;
  editorConflict.value = false;
  editing.value = null;
  blankValues(null);
  editorOpen.value = true;
  refreshLookups();
}

function openEdit(row, index) {
  if (editorBusy.value) return;
  editorConflict.value = false;
  editing.value = live.value ? { kind: 'server', record: row } : { kind: 'draft', index };
  blankValues(row);
  editorOpen.value = true;
  refreshLookups();
}

function closeEditor() {
  editorConflict.value = false;
  editorOpen.value = false;
  editing.value = null;
}

function editorHasInput() {
  return columns.value.some(field =>
    field.type !== 'lookup' && field.type !== 'formula' && values[field.fieldKey] !== '' && values[field.fieldKey] != null);
}

function collect(clearEmpty) {
  const data = {};
  // 被明細表表單條件隱藏的必填欄位不檢查（後端同規則）。
  const hidden = hiddenFieldIds(props.table, layoutItems(props.table), { ...values, [props.linkField.fieldKey]: props.parentRecordId || values[props.linkField.fieldKey] });
  for (const field of columns.value) {
    if (field.type === 'lookup' || field.type === 'formula') continue;
    const raw = values[field.fieldKey];
    if (raw === '' || raw == null) {
      if (field.required && !hidden.has(field.id)) {
        showToast(`請填寫${field.label}`, 'error');
        return null;
      }
      if (clearEmpty) data[field.fieldKey] = null;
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

function draftFromEditor(previousId) {
  const data = collect(false);
  if (!data) return null;
  const lookups = {};
  for (const field of columns.value) {
    if (field.type === 'lookup') lookups[field.fieldKey] = lookupText[field.fieldKey] || '';
  }
  return {
    id: previousId || crypto.randomUUID(),
    data,
    lookups,
  };
}

async function commit(reapply = false) {
  if (editorBusy.value) return;
  editorBusy.value = true;
  try {
  await refreshLookups();
  if (live.value) {
    const data = collect(editing.value?.kind === 'server');
    if (!data) return;
    data[props.linkField.fieldKey] = props.parentRecordId;
    try {
      if (editing.value?.kind === 'server') {
        const record = editing.value.record;
        const patch = Object.fromEntries(Object.entries(data).filter(([key, value]) => JSON.stringify(value) !== JSON.stringify(record.data?.[key] ?? null)));
        const latest = reapply === true ? await api(`/api/tables/${props.table.id}/records/${record.id}`) : record;
        await api(`/api/tables/${props.table.id}/records/${record.id}`, {
          method: 'PATCH',
          body: { data: patch, expectedVersion: latest.version },
        });
        showToast('已更新');
      } else {
        await api(`/api/tables/${props.table.id}/records`, {
          method: 'POST',
          body: { data },
        });
        showToast('已新增');
      }
      closeEditor();
      editorConflict.value = false;
      await load();
      emit('changed');
    } catch (caught) {
      editorConflict.value = caught.body?.code === 'record_version_conflict';
      showToast(caught.message, 'error');
    }
    return;
  }

  const previousId = editing.value?.kind === 'draft'
    ? drafts.value[editing.value.index]?.id
    : null;
  const draft = draftFromEditor(previousId);
  if (!draft) return;
  if (editing.value?.kind === 'draft') drafts.value.splice(editing.value.index, 1, draft);
  else drafts.value.push(draft);
  closeEditor();
  await resolveLinks(drafts.value);
  } finally { editorBusy.value = false; }
}

async function remove(row, index) {
  if (live.value) {
    try { await api(`/api/tables/${props.table.id}/records/${row.id}/delete-check`); }
    catch (caught) { showToast(caught.message, 'error'); return; }
    if (!await confirmAction('刪除這一列？', `會移到「${props.table.name}」的回收區，之後可以還原。`)) return;
    try {
      await api(
        `/api/tables/${props.table.id}/records/${row.id}?expectedVersion=${row.version}`,
        { method: 'DELETE' },
      );
      showToast('已移到回收區');
      if (editing.value?.kind === 'server' && editing.value.record.id === row.id) closeEditor();
      await load();
      emit('changed');
    } catch (caught) {
      showToast(caught.message, 'error');
    }
    return;
  }
  drafts.value.splice(index, 1);
  if (editing.value?.kind === 'draft') closeEditor();
}

async function load() {
  if (!live.value) return;
  loading.value = true;
  error.value = '';
  try {
    const result = await api(`/api/tables/${props.table.id}/records?${buildQuery({
      page: page.value,
      pageSize: size.value,
      sortBy: 'createdAt',
      sortDirection: props.reference ? 'descending' : 'ascending',
      filterField: props.linkField.fieldKey,
      filterValue: props.parentRecordId,
    })}`);
    serverItems.value = result.items;
    total.value = result.totalCount;
    loadTotals();
    await resolveLinks(result.items);
  } catch (caught) {
    error.value = caught.message;
    serverItems.value = [];
    total.value = 0;
  } finally {
    loading.value = false;
  }
}

async function resolveLinks(records) {
  const next = {};
  for (const field of columns.value.filter(item => item.type === 'link' && item.linkedTableId)) {
    const ids = [...new Set(records.map(record => record.data?.[field.fieldKey]).filter(Boolean))];
    if (!ids.length) continue;
    const table = await getTable(field.linkedTableId);
    const pageResult = await api(`/api/tables/${field.linkedTableId}/records?${buildQuery({
      page: 1,
      pageSize: 100,
      ids: ids.slice(0, 100).join(','),
    })}`);
    for (const record of pageResult.items) {
      next[`${field.fieldKey}:${record.id}`] = recordLabel(table, record);
    }
  }
  labels.value = next;
}

let lookupGeneration = 0;
async function refreshLookups() {
  const generation = ++lookupGeneration;
  const cache = new Map();
  for (const field of columns.value.filter(item => item.type === 'lookup')) {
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

function display(row, field) {
  if (field.type === 'lookup') {
    const lookedUp = row.lookups?.[field.fieldKey];
    return lookedUp == null || lookedUp === '' ? '—' : String(lookedUp);
  }
  const value = row.data?.[field.fieldKey];
  if (value == null || value === '') return '—';
  if (field.type === 'singleSelect') {
    return field.options.find(option => option.value === value)?.label || value;
  }
  if (field.type === 'link') return labels.value[`${field.fieldKey}:${value}`] || String(value).slice(0, 8);
  return String(value);
}

function cancelRowOpen() {
  window.clearTimeout(openTimer);
}

function onRowClick(event, row, index) {
  if (!editable.value) return;
  if (event.target.closest('button, a, .link-badge, input, select, textarea, .inline-editor')) return;
  cancelRowOpen();
  openTimer = window.setTimeout(() => openEdit(row, index), 250);
}

function cellKey(row, field) {
  return `${row.id}:${field.fieldKey}`;
}

function startInline(row, field) {
  if (inlineBusy.value) return;
  if (!editable.value || !canInlineEdit(field)) return;
  cancelRowOpen();
  editingKey.value = cellKey(row, field);
}

async function commitInline(row, index, field, raw) {
  if (inlineBusy.value) return;
  const key = cellKey(row, field);
  editingKey.value = '';
  const parsed = parseInlineValue(field, raw);
  if (parsed.error) {
    inlineIssues[key] = { row, index, field, raw, message: parsed.error, conflict: false };
    showToast(parsed.error, 'error');
    return;
  }
  const current = row.data?.[field.fieldKey] ?? null;
  if (current === parsed.value || (current == null && parsed.value == null)) { delete inlineIssues[key]; return; }
  if (!live.value) {
    drafts.value[index] = {
      ...row,
      data: { ...row.data, [field.fieldKey]: parsed.value },
    };
    delete inlineIssues[key];
    return;
  }
  inlineBusy.value = true;
  try {
    await api(`/api/tables/${props.table.id}/records/${row.id}`, {
      method: 'PATCH',
      body: {
        data: { [field.fieldKey]: parsed.value },
        expectedVersion: row.version,
      },
    });
    showToast('已更新');
    delete inlineIssues[key];
    await load();
    emit('changed');
  } catch (caught) {
    inlineIssues[key] = { row, index, field, raw, message: caught.message, conflict: caught.body?.code === 'record_version_conflict' };
    showToast(caught.message, 'error');
  } finally {
    inlineBusy.value = false;
  }
}

async function reapplyInline(key) {
  const issue = inlineIssues[key];
  if (!issue || inlineBusy.value) return;
  inlineBusy.value = true;
  try {
    const fresh = await api(`/api/tables/${props.table.id}/records/${issue.row.id}`);
    inlineBusy.value = false;
    await commitInline(fresh, issue.index, issue.field, issue.raw);
    if (!inlineIssues[key]) { await load(); emit('changed'); }
  } catch (caught) { issue.message = caught.message; }
  finally { inlineBusy.value = false; }
}
async function discardInline(key) { delete inlineIssues[key]; editingKey.value = ''; if (live.value) await load(); }

function openCell(field, row) {
  const recordId = row.data?.[field.fieldKey];
  if (!field.linkedTableId || !recordId) return;
  emit('open-link', {
    tableId: field.linkedTableId,
    recordId,
    label: labels.value[`${field.fieldKey}:${recordId}`] || '',
  });
}

function openEditorLink(field) {
  const recordId = values[field.fieldKey];
  if (!field.linkedTableId || !recordId) return;
  emit('open-link', { tableId: field.linkedTableId, recordId });
}

function inputType(field) {
  if (field.type === 'date') return 'date';
  if (field.type === 'number') return 'number';
  if (field.textFormat === 'email') return 'email';
  return 'text';
}

async function pendingDrafts() {
  if (live.value) return [];
  if (editorOpen.value && (editing.value?.kind === 'draft' || editorHasInput())) {
    await refreshLookups();
  }
  const copy = drafts.value.map(draft => ({ ...draft, data: { ...draft.data } }));
  if (editorOpen.value && (editing.value?.kind === 'draft' || editorHasInput())) {
    const previousId = editing.value?.kind === 'draft'
      ? drafts.value[editing.value.index]?.id
      : null;
    const draft = draftFromEditor(previousId);
    if (!draft) return null;
    if (editing.value?.kind === 'draft') copy.splice(editing.value.index, 1, draft);
    else copy.push(draft);
  }
  return copy.map(draft => ({
    tableId: props.table.id,
    linkFieldKey: props.linkField.fieldKey,
    data: { ...draft.data },
  }));
}

async function saveOpenEditor() {
  if (live.value && grid.value) {
    if (grid.value.isBusy()) { showToast('子表格還在儲存，請稍候。', 'error'); return false; }
    if (grid.value.hasIssues()) { showToast(`請先處理「${props.title}」裡未儲存的格子。`, 'error'); return false; }
    // 最下面一列填了但還沒按 ✓：儲存上層時一起建立。
    if (grid.value.hasPendingRow() && !await grid.value.createDraft()) {
      showToast(`「${props.title}」最下面一列還沒填完。`, 'error');
      return false;
    }
    return true;
  }
  if (inlineBusy.value || Object.keys(inlineIssues).length) { showToast('請先處理子表格裡未儲存的輸入。', 'error'); return false; }
  if (!editorOpen.value || !live.value) return true;
  if (editing.value?.kind !== 'server' && !editorHasInput()) {
    closeEditor();
    return true;
  }
  await commit();
  return !editorOpen.value;
}

function hasDraft() {
  if (live.value && grid.value?.hasDraft()) return true;
  return (!live.value && drafts.value.length > 0) || !!editingKey.value || Object.keys(inlineIssues).length > 0 ||
    (editorOpen.value && columns.value.some(field => !['lookup', 'formula'].includes(field.type) &&
      String(values[field.fieldKey] ?? '') !== String((editing.value?.kind === 'server' ? editing.value.record : editing.value?.kind === 'draft' ? drafts.value[editing.value.index] : null)?.data?.[field.fieldKey] ?? '')));
}
defineExpose({ pendingDrafts, saveOpenEditor, hasDraft, isBusy: () => inlineBusy.value || editorBusy.value || !!grid.value?.isBusy() });

watch(() => props.parentRecordId, () => {
  page.value = 1;
  closeEditor();
  if (props.parentRecordId) load();
  else {
    serverItems.value = [];
    total.value = 0;
  }
}, { immediate: true });

watch(
  () => columns.value
    .filter(field => field.type === 'link')
    .map(field => values[field.fieldKey] || '')
    .join('\n'),
  () => { if (editorOpen.value) refreshLookups(); },
);
watch(() => store.linkedRevision, () => {
  if (live.value) load();
  else resolveLinks(drafts.value);
  if (editorOpen.value) refreshLookups();
});
</script>

<template>
  <section class="subtable" :class="{ 'subtable-reference': reference }">
    <div v-for="(issue,key) in inlineIssues" :key="key" class="alert alert-warning subtable-conflict" role="alert">
      {{ issue.field.label }}：{{ issue.message }}。保留的輸入：{{ issue.raw }}
      <button v-if="issue.conflict" type="button" class="btn btn-sm btn-outline-primary" :disabled="inlineBusy" @click="reapplyInline(key)">載入最新版本並重新套用此格</button>
      <button type="button" class="btn btn-sm btn-link" :disabled="inlineBusy" @click="startInline(issue.row,issue.field)">修改保留輸入</button>
      <button type="button" class="btn btn-sm btn-link" :disabled="inlineBusy" @click="discardInline(key)">放棄此格輸入</button>
    </div>
    <div v-if="editorConflict && editorOpen" class="alert alert-warning">這一列已被別人修改，你的輸入仍保留。
      <button type="button" class="btn btn-sm btn-outline-primary" :disabled="editorBusy" @click="commit(true)">載入最新版本並重新套用我的修改</button>
    </div>
    <header class="subtable-head">
      <div>
        <h3><span class="subtable-icon" aria-hidden="true"><AppIcon :name="reference ? 'link' : 'subtable'" /></span>{{ title }}<span v-if="countLabel" class="subtable-count">（{{ countLabel }}）</span>
        </h3>
        <p v-if="!live" class="subtable-note">儲存後一起建立</p>
      </div>
      <button v-if="editable && !live" class="btn btn-sm btn-mint" type="button" @click="openCreate">＋ 新增</button>
    </header>
    <div v-if="error" class="alert alert-danger">{{ error }} <button type="button" class="btn btn-link" @click="load">重試</button></div>
    <p v-else-if="loading && !rows.length" class="subtable-note">正在讀取…</p>
    <p v-else-if="!rows.length && !editorOpen && !(live && editable)" class="subtable-note">還沒有資料</p>
    <!-- 只是「連到這筆」的資料：名稱膠囊，點了打開；可編輯的格線只給子表格。 -->
    <table v-if="reference && live && !error && rows.length" class="reference-table">
      <thead><tr><th scope="col">{{ table.name }}</th><th v-for="field in referenceColumns" :key="field.id" scope="col">{{ field.label }}</th></tr></thead>
      <tbody>
        <tr v-for="item in serverItems" :key="item.id">
          <td><button type="button" class="btn btn-link btn-sm p-0" @click="openRow(item)">{{ recordLabel(table, item, labels) }}</button></td>
          <td v-for="field in referenceColumns" :key="field.id">{{ cellText(field, item, labels) }}</td>
        </tr>
      </tbody>
    </table>
    <button v-if="referencePreview && live && total > REFERENCE_FIRST" type="button" class="btn btn-sm btn-link px-0" @click="referenceAll = true; page = 1; load()">看全部（{{ total }} 筆）</button>
    <div v-if="!reference && live && !error && !(loading && !rows.length)" class="subtable-grid" @keydown.enter.prevent>
      <DataGrid
        ref="grid"
        :table="table"
        :fields="columns"
        :records="serverItems"
        :labels="labels"
        :can-edit="editable"
        :fixed-data="fixedData"
        @open="openRow"
        @delete="remove($event)"
        @record-saved="onGridSaved"
        @created="onGridCreated"
        @reload="load"
        @open-link="emit('open-link', $event)">
        <template v-if="showFooter" #footer-head><span class="grid-total-head">合計（{{ subTotals.count }} 筆）</span></template>
        <template v-if="showFooter" #footer-cell="{ field }">
          <span v-if="numberColumns.includes(field)" class="subtable-total">{{ totalText(field) }}</span>
        </template>
      </DataGrid>
    </div>
    <div v-if="!live && rows.length" class="table-responsive">
      <table class="table data-table mb-0">
        <thead>
          <tr>
            <th v-for="field in columns" :key="field.id">{{ field.type === 'link' ? '🔗 ' : '' }}{{ field.label }}</th>
            <th v-if="reference" class="cell-actions"></th>
            <th v-if="editable" class="cell-actions"></th>
          </tr>
        </thead>
        <tbody>
          <tr
            v-for="(row, index) in rows"
            :key="row.id"
            :class="{ 'data-row': editable }"
            @click="onRowClick($event, row, index)">
            <td v-for="field in columns" :key="field.id" @dblclick.stop="startInline(row, field)">
              <InlineCell
                v-if="editable && canInlineEdit(field)"
                :field="field"
                :text="display(row, field)"
                :raw="inlineIssues[cellKey(row, field)]?.raw ?? row.data?.[field.fieldKey]"
                :active="editingKey === cellKey(row, field)"
                @start="startInline(row, field)"
                @cancel="editingKey = ''"
                @commit="commitInline(row, index, field, $event)" />
              <button
                v-else-if="field.type === 'link' && row.data?.[field.fieldKey]"
                class="badge rounded-pill bg-primary-subtle text-primary border border-primary-subtle px-2 py-1 link-badge"
                type="button"
                @click="openCell(field, row)">
                🔗 {{ display(row, field) }}
              </button>
              <span v-else-if="field.type === 'singleSelect' && row.data?.[field.fieldKey]" class="pill">{{ display(row, field) }}</span>
              <span v-else-if="field.type === 'lookup' || field.type === 'formula'" class="lookup-inline">{{ display(row, field) }}</span>
              <span v-else>{{ display(row, field) }}</span>
            </td>
            <td v-if="reference" class="cell-actions">
              <button class="btn btn-sm btn-outline-secondary" type="button" :aria-label="`開啟第 ${index + 1} 筆`" @click="emit('open-link', { tableId: table.id, recordId: row.id })">開啟</button>
            </td>
            <td v-if="editable" class="cell-actions">
              <div class="d-flex justify-content-end gap-1 flex-nowrap">
                <button class="btn btn-sm btn-outline-secondary" type="button" @click="openEdit(row, index)">編輯</button>
                <button class="btn btn-sm btn-outline-danger" type="button" @click="remove(row, index)">刪除</button>
              </div>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
    <div v-if="live && !referencePreview && total > pageSize" class="d-flex justify-content-between align-items-center pt-2">
      <small class="text-secondary">共 {{ countLabel }} 筆</small>
      <div class="btn-group btn-group-sm">
        <button class="btn btn-outline-secondary" type="button" :disabled="page <= 1" @click="page--; load()">上一頁</button>
        <span class="btn btn-outline-secondary disabled">{{ page }} / {{ pageCount }}</span>
        <button class="btn btn-outline-secondary" type="button" :disabled="page >= pageCount" @click="page++; load()">下一頁</button>
      </div>
    </div>
    <div v-if="editorOpen" class="subtable-editor" @keydown.enter.prevent>
      <p class="wide subtable-editor-title">{{ editing ? '修改' : '新增' }}</p>
      <label v-for="field in columns" :key="field.id" class="form-field" :class="{ wide: field.type === 'link' || field.type === 'lookup' }">
        <span>{{ field.label }} <b v-if="field.required">*</b></span>
        <select
          v-if="field.type === 'singleSelect'"
          v-model="values[field.fieldKey]"
          class="form-select">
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
          @open="openEditorLink(field)" />
        <template v-else-if="field.type === 'lookup' || field.type === 'formula'">
          <input class="form-control lookup-value" :value="field.type === 'formula' ? (values[field.fieldKey] || '') : (lookupText[field.fieldKey] || '')" disabled readonly tabindex="-1" aria-readonly="true">
        </template>
        <input
          v-else
          v-model="values[field.fieldKey]"
          class="form-control"
          :type="inputType(field)"
          :step="field.type === 'number' ? (field.numberMode === 'integer' ? '1' : 'any') : undefined"
          :min="field.min ?? undefined"
          :max="field.max ?? undefined"
          :minlength="field.minLength ?? undefined"
          :maxlength="field.maxLength ?? undefined">
      </label>
      <div class="wide d-flex justify-content-end gap-2">
        <button class="btn btn-link" type="button" :disabled="editorBusy" @click="closeEditor">取消</button>
        <button class="btn btn-mint" type="button" :disabled="editorBusy" @click="commit">{{ editing ? '儲存這一列' : '加入這一列' }}</button>
      </div>
    </div>
  </section>
</template>
