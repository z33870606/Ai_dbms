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
import { fixedNumber } from '../fieldTypes';
import GridEditor from './GridEditor.vue';
import PastePreview from './PastePreview.vue';
import { matchesFormat } from '../viewQuery';
import { defaultValues, hiddenFieldIds, layoutItems } from '../formLayout';
import { canDeleteRecord } from '../recordSelection';
import { displayFieldTypes } from '../fieldBatch';
import AppIcon from './AppIcon.vue';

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
  // 計算欄模式（格線上方計算列開著時）：{ fieldId, name, columns: 可點的 fieldKey, results: recordId → 試算 }。
  calc: { type: Object, default: null },
  // 子表格：新增列固定帶入的值（指回上層的連結），不顯示成欄位。
  fixedData: { type: Object, default: null },
  // 上方顯示數字來源時：要標亮的欄位（算式用到的欄、帶入欄的連結欄）與被查看的欄。
  sourceRefs: { type: Array, default: () => [] },
  sourceTarget: { type: String, default: '' },
  // 表頭選單：可排序／篩選（主格線才有）與目前的排序（表頭顯示 ▲▼）。
  canSortFilter: { type: Boolean, default: false },
  sortState: { type: Object, default: null },
  // 底部不顯示合計的欄位（資料表設定，管理者可在表頭選單切換）。
  hiddenTotals: { type: Array, default: () => [] },
  // 資料區清單（清單＋表單左欄）顯示的摘要欄位；管理者在欄名選單切換。
  summaryIds: { type: Array, default: () => [] },
  // 主格線最後的「▤ 子表格」欄：[{ table, linkField, sources: [{ id, label, count?, existing? }] }]。
  detailColumns: { type: Array, default: () => [] },
  // 主格線可以拖拉表頭調整欄位順序。
  canReorder: { type: Boolean, default: false },
  // 列首的勾選框（主格線、可編輯時）：勾了才出現「刪除所選」。
  selectable: { type: Boolean, default: false },
  selectedIds: { type: Array, default: () => [] },
  // 名稱欄（別的表連過來時顯示這欄）：表頭標 ★，不能隱藏。
  nameFieldId: { type: String, default: '' },
});
const emit = defineEmits(['open', 'delete', 'record-saved', 'created', 'reload', 'open-link', 'add-field', 'field-menu', 'toggle-link', 'add-calc', 'add-detail', 'add-link', 'toggle-total', 'add-rollup', 'reorder', 'calc-pick', 'calc-edit', 'inspect', 'sort', 'filter', 'group', 'toggle-select', 'toggle-select-all', 'hide-field', 'set-name', 'delete-field', 'toggle-summary']);
const selectableIds = computed(() => props.records.filter(canDeleteRecord).map(record => record.id));
const allSelected = computed(() => selectableIds.value.length > 0 && selectableIds.value.every(id => props.selectedIds.includes(id)));
const addMenu = ref(false);
const addMenuStyle = ref({});
const addButton = ref(null);
// 選完先把焦點放回「＋」，面板關閉後焦點才回得來。
function chooseAdd(event) { addMenu.value = false; addButton.value?.focus(); emit(event); }
// 選單用 fixed 定位，避免被格線的捲動區裁掉。
function toggleAddMenu(event) {
  if (addMenu.value) { addMenu.value = false; return; }
  const rect = event.currentTarget.getBoundingClientRect();
  addMenuStyle.value = { top: `${rect.bottom + 4}px`, right: `${Math.max(8, window.innerWidth - rect.right)}px` };
  addMenu.value = true;
}
function closeAddMenu(event) { if (!event.target.closest?.('.grid-addcol')) addMenu.value = false; }
watch(addMenu, open => {
  if (open) window.addEventListener('mousedown', closeAddMenu);
  else window.removeEventListener('mousedown', closeAddMenu);
});
onBeforeUnmount(() => window.removeEventListener('mousedown', closeAddMenu));
const canPick = field => !!props.calc && (props.calc.columns || []).includes(field.fieldKey);
const isCalcTarget = field => !!props.calc?.fieldId && props.calc.fieldId === field.id;
// 點表頭：計算列開著時放入欄位；平常點計算欄寫出算式，主格線也打開這欄的選單（同「⋯」，不必瞄準小按鈕）。
function onHeaderClick(field, event) {
  if (canPick(field)) { emit('calc-pick', field); return; }
  if (props.calc || event?.target?.closest?.('.grid-resize, .grid-th-toggle, .grid-th-menu')) return;
  if (isComputed(field)) emit('inspect', { field, record: null });
  if (hasMenu(field) && event) {
    const anchor = event.currentTarget.querySelector('.grid-th-menu') || event.currentTarget;
    headerMenu(field, { currentTarget: anchor }); // 同一欄再點一次就關閉
  }
}
// 表頭選單：這一欄的事都在這裡——排序、篩選、分組、隱藏；管理者另有欄位設定、名稱欄、刪除。
// 沒有選單可開時（子表格）直接開設定。
const columnMenu = ref(null); // { field, style }
const canQuery = field => props.canSortFilter && field.type !== 'lookup';
function openSettings(field) {
  if (field.type === 'formula' && field.expression) emit('calc-edit', field);
  else emit('field-menu', field);
}
const hasMenu = field => canQuery(field) || (props.canAddField && props.canSortFilter);
const canBeName = field => props.canAddField && displayFieldTypes.includes(field.type) && field.id !== props.nameFieldId;
function headerMenu(field, event) {
  if (!hasMenu(field)) { openSettings(field); return; }
  if (columnMenu.value?.field.id === field.id) { columnMenu.value = null; return; }
  const rect = event.currentTarget.getBoundingClientRect();
  columnMenu.value = { field, style: { top: `${rect.bottom + 4}px`, left: `${Math.max(8, Math.min(rect.left, window.innerWidth - 220))}px` } };
  nextTick(() => document.querySelector('.grid-column-menu button')?.focus());
}
function chooseColumn(action) {
  const field = columnMenu.value?.field;
  columnMenu.value = null;
  if (!field) return;
  if (action === 'asc' || action === 'desc') emit('sort', { field, direction: action });
  else if (action === 'filter') emit('filter', field);
  else if (action === 'group') emit('group', field);
  else if (action === 'total') emit('toggle-total', field);
  else if (action === 'summary') emit('toggle-summary', field);
  else if (action === 'hide') emit('hide-field', field);
  else if (action === 'name') emit('set-name', field);
  else if (action === 'delete') emit('delete-field', field);
  else openSettings(field);
}
function closeColumnMenu(event) { if (!event.target.closest?.('.grid-column-menu, .grid-th-menu, th.can-menu')) columnMenu.value = null; }
watch(columnMenu, open => {
  if (open) window.addEventListener('mousedown', closeColumnMenu);
  else window.removeEventListener('mousedown', closeColumnMenu);
});
onBeforeUnmount(() => window.removeEventListener('mousedown', closeColumnMenu));
const showMenuButton = field => !props.calc && (props.canAddField || canQuery(field));
// 開始計算欄時把結果欄捲進畫面：新欄在最右，修改既有欄則捲到那一欄。
watch(() => props.calc && (props.calc.fieldId || 'new'), key => {
  if (!key) return;
  nextTick(() => {
    const target = root.value?.querySelector('th.calc-target, th.calc-new-col');
    target?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
  });
});
function roundAway(value, decimals) {
  const factor = 10 ** decimals;
  return Math.sign(value) * Math.round(Math.abs(value) * factor + Number.EPSILON) / factor;
}
function calcCell(record) {
  const result = props.calc?.results?.[record.id];
  if (!result) return { text: '', steps: '', bad: false };
  if (result.failure === 'DivideByZero') return { text: '除以零', steps: result.steps, bad: true };
  if (result.failure === 'Overflow') return { text: '數字太大', steps: result.steps, bad: true };
  // 選了小數位數就照後端的四捨五入（遠離零）顯示，與套用後存的值一致。
  const decimals = props.calc?.decimals;
  const text = result.value == null ? '空白' : decimals == null ? String(Number(result.value))
    : fixedNumber({ type: 'formula', decimals }, roundAway(Number(result.value), decimals));
  return { text, steps: result.steps && result.steps !== text ? result.steps : '', bad: false };
}
const isCollapsed = field => props.collapsedLinks.includes(field.id);
// 表頭拖拉排順序：拖到哪一欄就放到那一欄前面。
const draggingField = ref(''), dragOver = ref('');
function headerDragStart(field, event) {
  if (!props.canReorder || props.calc) return;
  draggingField.value = field.id;
  event.dataTransfer.effectAllowed = 'move';
  event.dataTransfer.setData('text/plain', field.label);
}
function headerDrop(field) {
  if (draggingField.value && draggingField.value !== field.id) emit('reorder', { fieldId: draggingField.value, beforeId: field.id });
  draggingField.value = ''; dragOver.value = '';
}
// 「▤ 子表格」欄表頭選單：在上層加「某欄加總」或「筆數」欄（已有的打勾、不能重複加）。
const detailMenu = ref(null); // { child, style }
function openDetailMenu(child, event) {
  if (detailMenu.value?.child === child) { detailMenu.value = null; return; }
  const rect = event.currentTarget.getBoundingClientRect();
  detailMenu.value = { child, style: { top: `${rect.bottom + 4}px`, left: `${Math.max(8, Math.min(rect.left, window.innerWidth - 260))}px` } };
  nextTick(() => document.querySelector('.grid-detail-menu button:not(:disabled)')?.focus());
}
function chooseRollup(child, source) {
  detailMenu.value = null;
  emit('add-rollup', { linkField: child.linkField, sourceFieldId: source.id, label: source.count ? `${child.table.name}筆數` : `${source.label.replace(/\s*\([^)]*\)\s*$/, '')}加總` });
}
function closeDetailMenu(event) { if (!event.target.closest?.('.grid-detail-menu, .grid-detail-head')) detailMenu.value = null; }
watch(detailMenu, open => {
  if (open) window.addEventListener('mousedown', closeDetailMenu);
  else window.removeEventListener('mousedown', closeDetailMenu);
});
onBeforeUnmount(() => window.removeEventListener('mousedown', closeDetailMenu));
// 列首簽核狀態：草稿不標，待審／已核准／已退回才標。
const approvalNames = { pending: '待審', approved: '已核准', rejected: '已退回' };

const root = ref(null);
const selection = ref(null);
// 選取格改變時告訴外層選到哪一筆的哪一欄（外層決定要不要顯示數字來源）。
watch(selection, value => {
  const field = value ? props.fields[value.col] : null;
  emit('inspect', field ? { field, record: recordAt(value.row) } : null);
});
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
  const effective = { ...formDefaults.value, ...props.fixedData, ...draft };
  const hidden = hiddenFieldIds(props.table, formItems.value, effective);
  return missingRequired(props.table.fields, effective).filter(field => !hidden.has(field.id));
});
const draftTouched = computed(() => Object.keys(draft).length > 0);
const lastEditableCol = computed(() => {
  for (let col = props.fields.length - 1; col >= 0; col--) if (!isComputed(props.fields[col]) && isCellEditable(props.fields[col])) return col;
  return -1;
});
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
  nextTick(() => { if (root.value) root.value.scrollLeft = 0; }); // 換表從第一欄開始看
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
  return fixedNumber(field, value);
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
  editing.value = { row, col, initial: initial ?? rawForEdit(row, col), error: '', typed: initial != null && initial !== '' };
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
    // 新增列沒有「下一列」：Enter 跳到下一格，最後一格按 Enter 就建立這一列。
    if (payload.move === 'down') {
      if (col >= lastEditableCol.value) { select(row, col); createDraft(); }
      else afterMove(row, col, 'next');
      return;
    }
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
    return false;
  }
  creating.value = true;
  createError.value = '';
  try {
    await api(`/api/tables/${props.table.id}/records`, { method: 'POST', body: { data: { ...props.fixedData, ...draft } } });
    Object.keys(draft).forEach(key => delete draft[key]);
    Object.keys(draftLabels).forEach(key => delete draftLabels[key]);
    showToast('已新增');
    emit('created');
    return true;
  } catch (caught) {
    createError.value = caught.body?.errors?.map(error => error.message).join('、') || caught.message;
    return false;
  } finally {
    creating.value = false;
  }
}

// 外層（上層表單）用：還有沒建立的新列、編輯中或失敗的格子都算草稿。
defineExpose({
  hasDraft: () => draftTouched.value || !!editing.value || issues.value.length > 0,
  hasPendingRow: () => draftTouched.value,
  hasIssues: () => issues.value.length > 0 || !!editing.value,
  isBusy: () => creating.value || Object.values(cells).some(state => state.status === 'saving'),
  createDraft,
});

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
  } else if ((event.key === 'Process' || event.keyCode === 229) && ['text', 'number'].includes(props.fields[col]?.type)) {
    startIme(row, col); // 不 preventDefault：輸入法的組字要進到接字框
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

// 選取格子後直接打中文：鍵盤事件是 Process，字還在輸入法裡。先把焦點移到蓋在格子上的接字框，
// 組字完成後用那段文字打開格子編輯（同直接打英文字母）。
const imeInput = ref(null), ime = ref(null); // { row, col, style }
function startIme(row, col) {
  const cell = root.value?.querySelector('td.is-selected');
  const rect = cell?.getBoundingClientRect();
  if (!rect || !imeInput.value) return;
  ime.value = { row, col, style: { top: `${rect.top}px`, left: `${rect.left}px`, width: `${rect.width}px`, height: `${rect.height}px` } };
  imeInput.value.value = '';
  imeInput.value.focus({ preventScroll: true });
}
function endIme(blurred = false) {
  const target = ime.value, text = imeInput.value?.value || '';
  if (!target) return;
  ime.value = null;
  if (imeInput.value) imeInput.value.value = '';
  if (text) startEdit(target.row, target.col, text);
  else if (!blurred) focusGrid();
}
function imeInputEvent(event) { if (!event.isComposing) endIme(); }
function imeKeydown(event) {
  if (event.isComposing || event.keyCode === 229) return;
  if (event.key === 'Escape') { event.preventDefault(); ime.value = null; imeInput.value.value = ''; focusGrid(); }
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
  const plan = buildPastePlan({
    fields: props.fields,
    records: props.records.map(record => queue.latest(record.id) ?? record),
    startRow: selection.value.row,
    startCol: selection.value.col,
    matrix,
  });
  if (props.fixedData) for (const row of plan.rows) if (!row.record) row.data = { ...props.fixedData, ...row.data };
  pastePlan.value = plan;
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
    <input ref="imeInput" class="grid-ime" :class="{ active: ime }" :style="ime?.style" tabindex="-1" aria-hidden="true"
      @compositionend="endIme()" @input="imeInputEvent" @keydown="imeKeydown" @blur="ime && endIme(true)">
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
            <th class="grid-rowhead" scope="col">
              <input v-if="selectable && selectableIds.length" class="grid-check" type="checkbox" :checked="allSelected" aria-label="勾選這一頁全部" @change="emit('toggle-select-all', selectableIds)">
              <span v-else>#</span>
            </th>
            <th v-for="field in fields" :key="field.id" :style="columnStyle(field)" scope="col"
              :class="{ 'is-computed': isComputed(field), 'calc-pick': canPick(field), 'calc-dim': calc && !canPick(field) && !isCalcTarget(field), 'calc-target': isCalcTarget(field), 'src-ref': !calc && sourceRefs.includes(field.id), 'src-target': !calc && sourceTarget === field.id, 'can-menu': !calc && hasMenu(field) }"
              :title="canPick(field) ? `放入「${field.label}」` : isComputed(field) ? (field.type === 'formula' ? '自動計算' : '自動帶入') : undefined"
              :draggable="canReorder && !calc && field.id !== nameFieldId ? 'true' : undefined" :data-drop="dragOver === field.id ? 'before' : undefined"
              @dragstart="headerDragStart(field, $event)" @dragend="draggingField = ''; dragOver = ''"
              @dragover="draggingField && ($event.preventDefault(), dragOver = field.id)" @dragleave="dragOver === field.id && (dragOver = '')" @drop.prevent="headerDrop(field)"
              @click="onHeaderClick(field, $event)">
              <span class="grid-th">
                <button v-if="linkToggles.includes(field.id)" class="grid-th-toggle" type="button"
                  :aria-expanded="String(!isCollapsed(field))"
                  :aria-label="`${isCollapsed(field) ? '展開' : '收起'}「${field.label}」的帶入欄位`"
                  :title="isCollapsed(field) ? '展開帶入欄位' : '收起帶入欄位'"
                  @click.stop="emit('toggle-link', field.id)">{{ isCollapsed(field) ? '▸' : '▾' }}</button>
                <button v-if="canPick(field)" class="grid-th-label grid-th-pick" type="button" draggable="true" @dragstart="$event.dataTransfer.setData('text/plain', `[${field.label}]`)" @click.stop="onHeaderClick(field)">{{ field.label }}</button>
                <span v-else class="grid-th-label" :title="field.id === nameFieldId ? `${field.label}（名稱欄：別的表連到這裡時顯示這欄）` : field.label"><AppIcon v-if="field.id === nameFieldId" name="star" :size="12" class="grid-th-star" />{{ field.label }}</span>
                <span v-if="!isComputed(field) && field.required" class="grid-th-required" title="必填">*</span>
                <span v-if="sortState?.fieldId === field.id" class="grid-th-sort" :aria-label="sortState.direction === 'asc' ? '由小到大' : '由大到小'">{{ sortState.direction === 'asc' ? '▲' : '▼' }}</span>
                <button v-if="showMenuButton(field)" class="grid-th-menu" type="button" :aria-label="`「${field.label}」選單`" :aria-haspopup="hasMenu(field) ? 'menu' : undefined" :title="hasMenu(field) ? '這一欄的選單' : field.type === 'formula' && field.expression ? '修改算式' : '欄位設定'" @click.stop="headerMenu(field, $event)"><AppIcon name="chevron-down" :size="14" /></button>
              </span>
              <span class="grid-resize" title="拖曳調整欄寬" @mousedown="startResize($event, field)"></span>
            </th>
            <th v-for="child in detailColumns" :key="`d-${child.linkField.id}`" class="grid-detail-col" scope="col">
              <button v-if="canAddField && !calc" type="button" class="grid-detail-head" aria-haspopup="menu" :aria-expanded="String(detailMenu?.child === child)"
                :title="`在這張表加「${child.table.name}」的加總或筆數`" @click="openDetailMenu(child, $event)"><AppIcon name="subtable" :size="14" /> {{ child.table.name }} <AppIcon name="chevron-down" :size="12" /></button>
              <span v-else class="grid-th-label"><AppIcon name="subtable" :size="14" /> {{ child.table.name }}</span>
            </th>
            <th v-if="calc && !calc.fieldId" class="calc-new-col is-computed" scope="col">{{ calc.name || '新計算欄' }} <small class="calc-new-tag">未建立</small></th>
            <th v-if="canAddField" class="grid-addcol" scope="col">
              <button ref="addButton" type="button" title="新增欄位" aria-label="新增欄位" aria-haspopup="menu" :aria-expanded="String(addMenu)" :disabled="!!calc" @click="toggleAddMenu"><AppIcon name="plus" /></button>
              <div v-if="addMenu" class="grid-add-menu" :style="addMenuStyle" role="menu" @keydown.esc="addMenu = false">
                <button type="button" role="menuitem" @click="chooseAdd('add-field')"><b>填文字、數字、日期或選項</b><small>一般欄位</small></button>
                <button type="button" role="menuitem" @click="chooseAdd('add-link')"><b>每筆{{ table.name }}要選一筆別張表的資料</b><small>連結，例如選一位客戶</small></button>
                <button type="button" role="menuitem" @click="chooseAdd('add-detail')"><b>每筆{{ table.name }}底下有好幾筆明細</b><small>子表格，例如一張單有很多品項</small></button>
                <button type="button" role="menuitem" @click="chooseAdd('add-calc')"><b>用其他欄位算出來</b><small>計算欄，例如 數量 × 單價</small></button>
              </div>
            </th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="(record, row) in records" :key="record.id">
            <th class="grid-rowhead" scope="row">
              <input v-if="selectable && canDeleteRecord(record)" class="grid-check" type="checkbox" :checked="selectedIds.includes(record.id)" :aria-label="`勾選「${recordLabel(table, record, labels)}」`" @change="emit('toggle-select', record.id)">
              <button class="grid-open" type="button" title="打開這筆" :aria-label="`打開「${recordLabel(table, record, labels)}」`" @click="emit('open', record)">
                <svg viewBox="0 0 16 16" width="14" height="14" aria-hidden="true"><path d="M9.5 2.5h4v4M13.5 2.5 8.5 7.5M6.5 13.5h-4v-4M2.5 13.5l5-5" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round"/></svg>
              </button>
              <!-- 子表格（沒有勾選框）保留每列的刪除；主格線改成勾選後刪除。 -->
              <button v-if="!selectable && canEdit && canDeleteRecord(record)" class="grid-delete" type="button" title="刪除這筆資料" :aria-label="`刪除「${recordLabel(table, record, labels)}」`" @click="emit('delete', record)"><AppIcon name="x" :size="14" /></button>
              <span v-if="approvalNames[record.approval?.state]" class="grid-approval" :data-state="record.approval.state">{{ approvalNames[record.approval.state] }}</span>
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
                :typed="!!editing.typed"
                :error="editing.error"
                @commit="onCommit"
                @cancel="editing = null; focusGrid()" />
              <span v-else-if="isCalcTarget(field)" class="calc-cell" :class="{ bad: calcCell(record).bad }"><small v-if="calcCell(record).steps">{{ calcCell(record).steps }} =</small> {{ calcCell(record).text }}</span>
              <template v-else>
                <span v-if="field.type === 'link' && record.data?.[field.fieldKey] && !stateOf(row, col)" class="grid-link">
                  {{ shownValue(row, col) }}
                  <button class="grid-link-open" type="button" title="開啟連結的資料" aria-label="開啟連結的資料" @click.stop="openLink(record, field)"><AppIcon name="link" :size="12" /></button>
                </span>
                <span v-else-if="field.type === 'singleSelect' && shownValue(row, col)" class="pill">{{ shownValue(row, col) }}</span>
                <span v-else class="grid-value">{{ shownValue(row, col) }}</span>
                <span v-if="stateOf(row, col)?.status === 'saving'" class="grid-status">儲存中…</span>
                <span v-else-if="stateOf(row, col)?.status === 'saved'" class="grid-status ok">✓</span>
                <span v-else-if="stateOf(row, col)?.status" class="grid-status bad">!</span>
              </template>
            </td>
            <td v-for="child in detailColumns" :key="`d-${child.linkField.id}`" class="grid-detail-col">
              <button type="button" class="grid-detail-open" :aria-label="`打開「${recordLabel(table, record, labels)}」的${child.table.name}`" @click="emit('open', record)"><AppIcon name="subtable" :size="14" /> 開啟</button>
            </td>
            <td v-if="calc && !calc.fieldId" class="calc-new-col is-computed is-number">
              <span class="calc-cell" :class="{ bad: calcCell(record).bad }"><small v-if="calcCell(record).steps">{{ calcCell(record).steps }} =</small> {{ calcCell(record).text }}</span>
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
                :typed="!!editing.typed"
                :error="editing.error"
                @commit="onCommit"
                @cancel="editing = null; focusGrid()" />
              <span v-else-if="isComputed(field)" class="grid-placeholder">建立後計算</span>
              <span v-else-if="shownValue(draftIndex, col)" class="grid-value">{{ shownValue(draftIndex, col) }}</span>
              <span v-else class="grid-placeholder">{{ col === 0 && !draftTouched ? '＋ 在這裡輸入新資料' : '' }}</span>
            </td>
            <td v-for="child in detailColumns" :key="`d-${child.linkField.id}`" class="grid-detail-col"></td>
            <td v-if="calc && !calc.fieldId" class="calc-new-col is-computed"><span class="grid-placeholder">建立後計算</span></td>
            <td v-if="canAddField" class="grid-addcol"></td>
          </tr>
        </tbody>
        <tfoot v-if="$slots['footer-cell']" class="grid-foot">
          <tr>
            <th class="grid-rowhead" scope="row"><slot name="footer-head" /></th>
            <td v-for="field in fields" :key="field.id" :style="columnStyle(field)" :class="{ 'is-number': ['number', 'formula'].includes(field.type) }"><slot name="footer-cell" :field="field" /></td>
            <td v-for="child in detailColumns" :key="`d-${child.linkField.id}`" class="grid-detail-col"></td>
            <td v-if="calc && !calc.fieldId"></td>
            <td v-if="canAddField" class="grid-addcol"></td>
          </tr>
        </tfoot>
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
    <div v-if="columnMenu" class="grid-add-menu grid-column-menu" :style="columnMenu.style" role="menu" :aria-label="`「${columnMenu.field.label}」選單`" @keydown.esc="columnMenu = null">
      <template v-if="canQuery(columnMenu.field)">
        <button type="button" role="menuitem" @click="chooseColumn('asc')"><AppIcon name="sort" :size="14" /> 由小到大排序</button>
        <button type="button" role="menuitem" @click="chooseColumn('desc')"><AppIcon name="sort" :size="14" /> 由大到小排序</button>
        <button type="button" role="menuitem" @click="chooseColumn('filter')"><AppIcon name="filter" :size="14" /> 篩選這欄…</button>
        <button type="button" role="menuitem" @click="chooseColumn('group')"><AppIcon name="graph" :size="14" /> 分組統計…</button>
      </template>
      <button v-if="columnMenu.field.id !== nameFieldId" type="button" role="menuitem" @click="chooseColumn('hide')"><AppIcon name="eye" :size="14" /> 隱藏這欄</button>
      <template v-if="canAddField">
        <hr class="grid-menu-sep">
        <button type="button" role="menuitem" @click="chooseColumn('settings')"><AppIcon name="pencil" :size="14" /> {{ columnMenu.field.type === 'formula' && columnMenu.field.expression ? '修改算式' : '欄位設定（名稱、類型、規則）' }}</button>
        <button v-if="canBeName(columnMenu.field)" type="button" role="menuitem" @click="chooseColumn('name')"><AppIcon name="star" :size="14" /> 設為名稱欄<small>別的表連到這裡時顯示這欄</small></button>
        <button v-if="columnMenu.field.id !== nameFieldId" type="button" role="menuitem" @click="chooseColumn('summary')"><AppIcon name="check" :size="14" /> {{ summaryIds.includes(columnMenu.field.id) ? '不顯示在清單' : '顯示在清單' }}<small>清單＋表單的左欄，名稱後面最多 4 欄</small></button>
        <button v-if="['number', 'formula'].includes(columnMenu.field.type)" type="button" role="menuitem" @click="chooseColumn('total')">{{ hiddenTotals.includes(columnMenu.field.id) ? '顯示合計' : '不顯示合計' }}</button>
        <button type="button" role="menuitem" class="text-danger" @click="chooseColumn('delete')"><AppIcon name="trash" :size="14" /> 刪除欄位</button>
      </template>
    </div>
    <div v-if="detailMenu" class="grid-add-menu grid-detail-menu" :style="detailMenu.style" role="menu" :aria-label="`「${detailMenu.child.table.name}」選單`" @keydown.esc="detailMenu = null">
      <button v-for="source in detailMenu.child.sources" :key="source.id" type="button" role="menuitem" :disabled="!!source.existing" @click="chooseRollup(detailMenu.child, source)">
        <b>{{ source.count ? '筆數' : `Σ ${source.label}` }}</b><small>{{ source.existing ? `已有「${source.existing}」` : '在這張表加一欄' }}</small>
      </button>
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
