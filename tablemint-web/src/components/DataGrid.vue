<script setup>
import { computed, nextTick, onBeforeUnmount, reactive, ref, watch } from 'vue';
import { api } from '../api';
import {
  buildPastePlan,
  createSaveQueue,
  isCellEditable,
  isComputed,
  missingRequired,
  moveSelection,
  parseCellInput,
  parseClipboard,
} from '../grid';
import { recordLabel, showToast } from '../store';
import GridEditor from './GridEditor.vue';
import PastePreview from './PastePreview.vue';
import { matchesFormat } from '../viewQuery';
import { defaultValues, hiddenFieldIds, layoutItems } from '../formLayout';

// 試算表式格線：單擊選取、雙擊／Enter 編輯、方向鍵移動、貼上預覽、底部草稿列。
// 寫入沿用單筆 PATCH（同一筆依序送出）與批次 API（貼上），不在前端假裝原子性。
const props = defineProps({
  table: { type: Object, required: true },
  fields: { type: Array, required: true },
  records: { type: Array, required: true },
  labels: { type: Object, default: () => ({}) },
  canEdit: { type: Boolean, default: false },
  canAddField: { type: Boolean, default: false },
  formats: { type: Array, default: () => [] },
  // 有自動帶入欄的連結欄 Id（可收放）與目前收起的連結欄 Id。
  linkToggles: { type: Array, default: () => [] },
  collapsedLinks: { type: Array, default: () => [] },
});
const emit = defineEmits(['open', 'delete', 'record-saved', 'created', 'reload', 'open-link', 'add-field', 'field-menu', 'toggle-link']);
const isCollapsed = field => props.collapsedLinks.includes(field.id);

const root = ref(null);
const selection = ref(null);
// 收起帶入欄後欄位變少，選取格不能停在已不存在的欄。
watch(() => props.fields.length, count => {
  if (selection.value && selection.value.col >= count) selection.value = count ? { ...selection.value, col: count - 1 } : null;
});
const editing = ref(null);
const editSeq = ref(0);
const cells = reactive({});
const draft = reactive({});
const draftLabels = reactive({});
const creating = ref(false);
const createError = ref('');
const pastePlan = ref(null);
const widths = reactive({});

const queue = createSaveQueue(async (recordId, patch, version) => api(
  `/api/tables/${props.table.id}/records/${recordId}`,
  { method: 'PATCH', body: { data: patch, expectedVersion: version } },
));

const rowCount = computed(() => props.records.length + (props.canEdit ? 1 : 0));
const draftIndex = computed(() => props.records.length);
// 新增列沿用表單設定：沒填的欄位由後端補預設值；被條件隱藏的必填欄位不算缺漏（與後端規則相同）。
const formItems = computed(() => layoutItems(props.table));
const formDefaults = computed(() => defaultValues(props.table, formItems.value));
const draftMissing = computed(() => {
  const effective = { ...formDefaults.value, ...draft };
  const hidden = hiddenFieldIds(props.table, formItems.value, effective);
  return missingRequired(props.table.fields, effective).filter(field => !hidden.has(field.id));
});
const draftTouched = computed(() => Object.keys(draft).length > 0);
const issues = computed(() => Object.entries(cells)
  .filter(([, state]) => state.status === 'error' || state.status === 'conflict')
  .map(([key, state]) => ({ key, ...state })));

watch(() => props.records, records => records.forEach(record => queue.remember(record)), { immediate: true });
watch(() => props.table.id, () => {
  selection.value = null;
  editing.value = null;
  Object.keys(cells).forEach(key => delete cells[key]);
  Object.keys(draft).forEach(key => delete draft[key]);
  loadWidths();
}, { immediate: true });

function widthKey() {
  return `tablemint.column-widths.${props.table.id}`;
}

function loadWidths() {
  Object.keys(widths).forEach(key => delete widths[key]);
  try {
    Object.assign(widths, JSON.parse(localStorage.getItem(widthKey()) || '{}'));
  } catch {
    // 讀不到就用預設寬度。
  }
}

let resizing = null;
function startResize(event, field) {
  event.preventDefault();
  event.stopPropagation();
  const th = event.target.closest('th');
  resizing = { key: field.fieldKey, x: event.clientX, width: th.getBoundingClientRect().width };
  window.addEventListener('mousemove', onResize);
  window.addEventListener('mouseup', stopResize);
}
function onResize(event) {
  if (!resizing) return;
  widths[resizing.key] = Math.max(80, Math.round(resizing.width + event.clientX - resizing.x));
}
function stopResize() {
  resizing = null;
  window.removeEventListener('mousemove', onResize);
  window.removeEventListener('mouseup', stopResize);
  localStorage.setItem(widthKey(), JSON.stringify({ ...widths }));
}
onBeforeUnmount(stopResize);

function columnStyle(field) {
  const width = widths[field.fieldKey];
  return width ? { width: `${width}px`, minWidth: `${width}px`, maxWidth: `${width}px` } : {};
}

function recordAt(row) {
  return row < props.records.length ? props.records[row] : null;
}

function cellKeyOf(row, col) {
  const record = recordAt(row);
  const field = props.fields[col];
  return record && field ? `${record.id}:${field.fieldKey}` : '';
}

function stateOf(row, col) {
  return cells[cellKeyOf(row, col)] ?? null;
}

function isSelected(row, col) {
  return selection.value?.row === row && selection.value?.col === col;
}

function isEditing(row, col) {
  return editing.value?.row === row && editing.value?.col === col;
}

function labelOfOption(field, value) {
  return field.options?.find(option => option.value === value)?.label ?? value;
}

function display(record, field) {
  if (field.type === 'lookup') {
    const value = record.lookups?.[field.fieldKey];
    return value == null || value === '' ? '' : String(value);
  }
  const value = record.data?.[field.fieldKey];
  if (value == null || value === '') return '';
  if (field.type === 'singleSelect') return labelOfOption(field, value);
  if (field.type === 'link') return props.labels[`${field.fieldKey}:${value}`] || '（連結資料）';
  return String(value);
}

function shownValue(row, col) {
  const field = props.fields[col];
  const state = stateOf(row, col);
  if (state && state.status !== 'saved') {
    if (field.type === 'link') return state.label || '';
    if (field.type === 'singleSelect') return state.value == null ? state.raw : labelOfOption(field, state.value);
    return state.raw ?? '';
  }
  if (row === draftIndex.value) {
    const value = draft[field.fieldKey];
    if (value == null) return '';
    if (field.type === 'link') return draftLabels[field.fieldKey] || '（連結資料）';
    if (field.type === 'singleSelect') return labelOfOption(field, value);
    return String(value);
  }
  return display(recordAt(row), field);
}

function rawForEdit(row, col) {
  const field = props.fields[col];
  const state = stateOf(row, col);
  if (state && state.status !== 'saved') return state.raw ?? '';
  const value = row === draftIndex.value ? draft[field.fieldKey] : recordAt(row)?.data?.[field.fieldKey];
  return value == null ? '' : String(value);
}

function focusGrid() {
  nextTick(() => root.value?.focus({ preventScroll: true }));
}

function scrollToSelection() {
  nextTick(() => {
    root.value?.querySelector('td.is-selected')?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
  });
}

function select(row, col) {
  if (editing.value && !isEditing(row, col)) editing.value = null;
  selection.value = { row, col };
  focusGrid();
  scrollToSelection();
}

function startEdit(row, col, initial) {
  const field = props.fields[col];
  if (['pending','approved'].includes(recordAt(row)?.approval?.state)) {
    showToast('資料待審或已核准，不能修改。', 'error');
    return;
  }
  if (!props.canEdit) {
    showToast('你的角色只能檢視資料', 'error');
    return;
  }
  if (isComputed(field)) {
    showToast(`「${field.label}」自動計算，無法修改`, 'error');
    return;
  }
  if (!isCellEditable(field)) return;
  selection.value = { row, col };
  editSeq.value++;
  editing.value = { row, col, initial: initial ?? rawForEdit(row, col), error: '' };
}

function afterMove(row, col, move) {
  if (!move) {
    focusGrid();
    return;
  }
  const direction = move === 'down' ? 'down' : move;
  select(...Object.values(moveSelection({ row, col }, direction, rowCount.value, props.fields.length)));
}

function onCommit(payload) {
  const { row, col } = editing.value;
  const field = props.fields[col];
  const parsed = field.type === 'link'
    ? { value: payload.raw || null }
    : parseCellInput(field, payload.raw);
  if (parsed.error && !(row === draftIndex.value && payload.raw === '')) {
    editSeq.value++;
    editing.value = { row, col, initial: payload.raw, error: parsed.error };
    return;
  }
  editing.value = null;

  if (row === draftIndex.value) {
    if (parsed.value == null) delete draft[field.fieldKey];
    else draft[field.fieldKey] = parsed.value;
    if (field.type === 'link') draftLabels[field.fieldKey] = payload.label;
    createError.value = '';
    afterMove(row, col, payload.move);
    return;
  }

  const record = recordAt(row);
  const current = record.data?.[field.fieldKey] ?? null;
  const key = cellKeyOf(row, col);
  if (current === parsed.value && cells[key]?.status !== 'error' && cells[key]?.status !== 'conflict') {
    afterMove(row, col, payload.move);
    return;
  }
  saveCell(record.id, field, key, { raw: payload.raw, label: payload.label, value: parsed.value }, row, col, payload.move);
}

async function saveCell(recordId, field, key, value, row, col, move) {
  cells[key] = { field, recordId, ...value, status: 'saving', message: '' };
  if (move === 'down') afterMove(row, col, move);
  else focusGrid();
  try {
    const saved = await queue.save(recordId, { [field.fieldKey]: value.value });
    cells[key] = { status: 'saved', field, recordId };
    window.setTimeout(() => { if (cells[key]?.status === 'saved') delete cells[key]; }, 1500);
    emit('record-saved', saved);
    if (move && move !== 'down' && isSelected(row, col)) afterMove(row, col, move);
  } catch (caught) {
    const conflict = caught.status === 409;
    const message = conflict
      ? '這筆資料已被其他人修改，你的輸入還保留著。'
      : caught.body?.errors?.find(error => error.fieldKey === field.fieldKey)?.message || caught.message;
    cells[key] = { field, recordId, ...value, status: conflict ? 'conflict' : 'error', message };
  }
}

async function refreshRecord(recordId) {
  const fresh = await api(`/api/tables/${props.table.id}/records/${recordId}`);
  queue.forget(recordId);
  queue.remember(fresh);
  emit('record-saved', fresh);
  return fresh;
}

async function reapply(issue) {
  try {
    await refreshRecord(issue.recordId);
    const row = props.records.findIndex(record => record.id === issue.recordId);
    const col = props.fields.findIndex(field => field.fieldKey === issue.field.fieldKey);
    const { raw, label, value } = issue;
    await saveCell(issue.recordId, issue.field, issue.key, { raw, label, value }, row, col, null);
  } catch (caught) {
    showToast(caught.message, 'error');
  }
}

async function discard(issue) {
  delete cells[issue.key];
  try {
    await refreshRecord(issue.recordId);
  } catch (caught) {
    showToast(caught.message, 'error');
  }
}

async function createDraft() {
  if (draftMissing.value.length) {
    createError.value = `還沒填：${draftMissing.value.map(field => field.label).join('、')}`;
    return;
  }
  creating.value = true;
  createError.value = '';
  try {
    await api(`/api/tables/${props.table.id}/records`, { method: 'POST', body: { data: { ...draft } } });
    Object.keys(draft).forEach(key => delete draft[key]);
    Object.keys(draftLabels).forEach(key => delete draftLabels[key]);
    showToast('已新增');
    emit('created');
  } catch (caught) {
    createError.value = caught.body?.errors?.map(error => error.message).join('、') || caught.message;
  } finally {
    creating.value = false;
  }
}

function clearDraft() {
  Object.keys(draft).forEach(key => delete draft[key]);
  createError.value = '';
}

function onKeydown(event) {
  if (editing.value || !selection.value || pastePlan.value) return;
  const { row, col } = selection.value;
  const arrows = { ArrowUp: 'up', ArrowDown: 'down', ArrowLeft: 'left', ArrowRight: 'right' };
  if (arrows[event.key]) {
    event.preventDefault();
    afterMove(row, col, arrows[event.key]);
  } else if (event.key === 'Tab') {
    event.preventDefault();
    afterMove(row, col, event.shiftKey ? 'previous' : 'next');
  } else if (event.key === 'Enter' && (event.ctrlKey || event.metaKey) && row === draftIndex.value) {
    event.preventDefault();
    createDraft();
  } else if (event.key === 'Enter' || event.key === 'F2') {
    event.preventDefault();
    startEdit(row, col);
  } else if (event.key === 'Escape') {
    selection.value = null;
  } else if ((event.key === 'Delete' || event.key === 'Backspace') && props.canEdit) {
    const field = props.fields[col];
    if (!isCellEditable(field)) return;
    event.preventDefault();
    startEdit(row, col, '');
    nextTick(() => onCommit({ raw: '', move: null }));
  } else if (event.key.length === 1 && !event.ctrlKey && !event.metaKey && !event.altKey) {
    const field = props.fields[col];
    if (['text', 'number'].includes(field?.type)) {
      event.preventDefault();
      startEdit(row, col, event.key);
    }
  } else if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'c') {
    navigator.clipboard?.writeText(shownValue(row, col)).catch(() => {});
  }
}

function onPaste(event) {
  if (editing.value || !selection.value) return;
  event.preventDefault();
  if (!props.canEdit) {
    showToast('你的角色只能檢視資料', 'error');
    return;
  }
  const matrix = parseClipboard(event.clipboardData?.getData('text/plain'));
  if (!matrix.length) return;
  pastePlan.value = buildPastePlan({
    fields: props.fields,
    records: props.records.map(record => queue.latest(record.id) ?? record),
    startRow: selection.value.row,
    startCol: selection.value.col,
    matrix,
  });
}

function onPasteApplied() {
  pastePlan.value = null;
  emit('created');
  focusGrid();
}

function onPasteReload() {
  pastePlan.value = null;
  emit('reload');
}

function openLink(record, field) {
  const recordId = record.data?.[field.fieldKey];
  if (!recordId) return;
  emit('open-link', { tableId: field.linkedTableId, recordId, label: props.labels[`${field.fieldKey}:${recordId}`] || '' });
}

function cellClass(row, col) {
  const field = props.fields[col];
  const state = stateOf(row, col);
  return {
    'is-selected': isSelected(row, col),
    'is-editing': isEditing(row, col),
    'is-computed': isComputed(field),
    'is-number': ['number', 'formula'].includes(field.type),
    'condition-highlight': matchesFormat(field, props.records[row]?.data?.[field.fieldKey], props.formats),
    [`is-${state?.status}`]: Boolean(state),
  };
}
</script>

<template>
  <div class="data-grid">
    <div v-if="issues.length" class="grid-issues">
      <div v-for="issue in issues" :key="issue.key" class="grid-issue" :class="issue.status">
        <span><b>{{ issue.field.label }}</b>：{{ issue.message }}</span>
        <span class="d-flex gap-2">
          <button v-if="issue.status === 'conflict'" class="btn btn-sm btn-outline-danger" type="button" @click="reapply(issue)">載入最新版本並重新套用我的輸入</button>
          <button class="btn btn-sm btn-outline-secondary" type="button" @click="discard(issue)">放棄我的輸入</button>
        </span>
      </div>
    </div>
    <div
      ref="root"
      class="grid-scroll"
      tabindex="0"
      role="grid"
      :aria-rowcount="rowCount"
      @keydown="onKeydown"
      @paste="onPaste">
      <table class="grid-table">
        <thead>
          <tr>
            <th class="grid-rowhead" scope="col">#</th>
            <th v-for="field in fields" :key="field.id" :style="columnStyle(field)" :class="{ 'is-computed': isComputed(field) }" scope="col"
              :title="isComputed(field) ? (field.type === 'formula' ? '自動計算' : '自動帶入') : undefined">
              <span class="grid-th">
                <button v-if="linkToggles.includes(field.id)" class="grid-th-toggle" type="button"
                  :aria-expanded="String(!isCollapsed(field))"
                  :aria-label="`${isCollapsed(field) ? '展開' : '收起'}「${field.label}」的帶入欄位`"
                  :title="isCollapsed(field) ? '展開帶入欄位' : '收起帶入欄位'"
                  @click.stop="emit('toggle-link', field.id)">{{ isCollapsed(field) ? '▸' : '▾' }}</button>
                <span class="grid-th-label" :title="field.label">{{ field.label }}</span>
                <span v-if="!isComputed(field) && field.required" class="grid-th-required" title="必填">*</span>
                <button v-if="canAddField" class="grid-th-menu" type="button" title="欄位設定" @click.stop="emit('field-menu', field)">⋯</button>
              </span>
              <span class="grid-resize" title="拖曳調整欄寬" @mousedown="startResize($event, field)"></span>
            </th>
            <th v-if="canAddField" class="grid-addcol" scope="col">
              <button type="button" title="新增欄位" @click="emit('add-field')">＋</button>
            </th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="(record, row) in records" :key="record.id">
            <th class="grid-rowhead" scope="row">
              <button class="grid-open" type="button" title="查看詳情／整筆編輯" :aria-label="`查看「${recordLabel(table, record)}」詳情`" @click="emit('open', record)">⤢</button>
              <button v-if="canEdit && !['pending','approved'].includes(record.approval?.state)" class="grid-delete" type="button" title="刪除這筆資料" :aria-label="`刪除「${recordLabel(table, record)}」`" @click="emit('delete', record)">×</button>
            </th>
            <td
              v-for="(field, col) in fields"
              :key="field.id"
              :class="cellClass(row, col)"
              :style="columnStyle(field)"
              :title="stateOf(row, col)?.message || ''"
              @click="select(row, col)"
              @dblclick="startEdit(row, col)">
              <GridEditor
                v-if="isEditing(row, col)"
                :key="editSeq"
                :field="field"
                :initial="editing.initial"
                :error="editing.error"
                @commit="onCommit"
                @cancel="editing = null; focusGrid()" />
              <template v-else>
                <span v-if="field.type === 'link' && record.data?.[field.fieldKey] && !stateOf(row, col)" class="grid-link">
                  {{ shownValue(row, col) }}
                  <button class="grid-link-open" type="button" title="開啟連結的資料" @click.stop="openLink(record, field)">↗</button>
                </span>
                <span v-else-if="field.type === 'singleSelect' && shownValue(row, col)" class="pill">{{ shownValue(row, col) }}</span>
                <span v-else class="grid-value">{{ shownValue(row, col) }}</span>
                <span v-if="stateOf(row, col)?.status === 'saving'" class="grid-status">儲存中…</span>
                <span v-else-if="stateOf(row, col)?.status === 'saved'" class="grid-status ok">✓</span>
                <span v-else-if="stateOf(row, col)?.status" class="grid-status bad">!</span>
              </template>
            </td>
            <td v-if="canAddField" class="grid-addcol"></td>
          </tr>
          <tr v-if="canEdit" class="grid-draft">
            <th class="grid-rowhead" scope="row">
              <button
                class="grid-create"
                type="button"
                :disabled="creating || !draftTouched"
                title="建立這一列（Ctrl+Enter）"
                @click="createDraft">{{ creating ? '…' : '✓' }}</button>
            </th>
            <td
              v-for="(field, col) in fields"
              :key="field.id"
              :class="cellClass(draftIndex, col)"
              :style="columnStyle(field)"
              @click="select(draftIndex, col)"
              @dblclick="startEdit(draftIndex, col)">
              <GridEditor
                v-if="isEditing(draftIndex, col)"
                :key="editSeq"
                :field="field"
                :initial="editing.initial"
                :error="editing.error"
                @commit="onCommit"
                @cancel="editing = null; focusGrid()" />
              <span v-else-if="isComputed(field)" class="grid-placeholder">建立後計算</span>
              <span v-else-if="shownValue(draftIndex, col)" class="grid-value">{{ shownValue(draftIndex, col) }}</span>
              <span v-else class="grid-placeholder">{{ col === 0 && !draftTouched ? '＋ 在這裡輸入新資料' : '' }}</span>
            </td>
            <td v-if="canAddField" class="grid-addcol"></td>
          </tr>
        </tbody>
      </table>
    </div>
    <div v-if="canEdit && (draftTouched || createError)" class="grid-draft-bar">
      <span v-if="createError" class="text-danger">{{ createError }}</span>
      <span v-else-if="draftMissing.length">還沒填：{{ draftMissing.map(field => field.label).join('、') }}</span>
      <span v-else>按 ✓ 或 Ctrl+Enter 建立</span>
      <span class="d-flex gap-2">
        <button class="btn btn-sm btn-outline-secondary" type="button" @click="clearDraft">清除草稿</button>
        <button class="btn btn-sm btn-mint" type="button" :disabled="creating" @click="createDraft">建立這一列</button>
      </span>
    </div>
    <PastePreview
      v-if="pastePlan"
      :table="table"
      :plan="pastePlan"
      @close="pastePlan = null; focusGrid()"
      @applied="onPasteApplied"
      @reload="onPasteReload" />
  </div>
</template>
