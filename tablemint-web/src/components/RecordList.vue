<script setup>
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { api, buildQuery } from '../api';
import { collapsibleLinkIds, hideCollapsedLookups, moveIdBefore, pinNameField, toggleCollapsedLink, visibleFieldKeys } from '../columns';
import { keepSelected, toggleAllSelected, toggleSelected } from '../recordSelection';
import { allocateFieldKey, canEditRecords, canManageSchema, confirmAction, displayFieldOf, getTable, loadTables, recordLabel, showToast, store } from '../store';
import { fixedNumber } from '../fieldTypes';
import { listWorkspaceTables, subtablesOf } from '../subtables';
import { fieldSource } from '../fieldSource';
import { cellText, newestSort, summaryFields, toggleSummary } from '../dataArea';
import DataGrid from './DataGrid.vue';
import GridFormulaBar from './GridFormulaBar.vue';
import GridSourceBar from './GridSourceBar.vue';
import ViewPanel from './ViewPanel.vue';
import ReportPanel from './ReportPanel.vue';
import SidePanel from './SidePanel.vue';
import RecycleBin from './RecycleBin.vue';
import RecordImportPanel from './RecordImportPanel.vue';

// mode：list＝清單＋表單的左欄（名稱加摘要欄位，點一筆在右欄打開）；grid＝寬表格（整批編輯、匯出）。
const props = defineProps({
  table: { type: Object, required: true },
  mode: { type: String, default: 'grid' },
  selectedId: { type: String, default: '' },
});
const emit = defineEmits(['create', 'edit', 'changed', 'open-link', 'add-field', 'add-detail', 'add-link', 'field-menu', 'table-updated', 'open-dashboard',
  'delete-field', 'set-display', 'reorder-fields', 'select', 'loaded', 'mode']);

const page = ref(1);
const pageSize = 50;
const search = ref('');
const items = ref([]);
const total = ref(0);
const labels = ref({});
const error = ref('');
const loading = ref(false);
const viewDefinition = ref(null);
const viewPanel = ref(null), mainGrid = ref(null);
// 新增列填了還沒建立：重新整理或關分頁前也要提醒（離開資料表的確認由 App 透過 hasViewDraft 處理）。
let unloadAllowed = false;
function guardUnload(event) {
  if (!unloadAllowed && mainGrid.value?.hasPendingRow()) { event.preventDefault(); event.returnValue = ''; }
}
onMounted(() => window.addEventListener('beforeunload', guardUnload));
onBeforeUnmount(() => window.removeEventListener('beforeunload', guardUnload));
const reportRevision = ref(0);
const recycleOpen = ref(false);
const importOpen = ref(false);
// 分組統計：工具列或表頭「⋯ → 分組統計…」開側面板，從那一欄開始（分組欄或要合計的數字欄），算目前條件下的全部資料。
const groupStart = ref(null); // { groupId, sumId }
// field 為 null 時（工具列按鈕）：預設依第一個單選或連結欄分組，只算筆數。
function openGroup(field) {
  const numeric = !!field && ['number', 'formula'].includes(field.type);
  const firstGroup = fields.value.find(item => item.type === 'singleSelect') || fields.value.find(item => item.type === 'link');
  groupStart.value = numeric ? { sumId: field.id, groupId: firstGroup?.id || '' } : { sumId: '', groupId: field?.id || firstGroup?.id || '' };
}
watch(() => props.table.id, () => { groupStart.value = null; });
watch(() => props.mode, () => { page.value = 1; load(); });
// 只換了欄位順序或顯示欄位時不重讀資料（拖拉表頭不會閃一下「正在讀取」）。
function applyView(definition) {
  const query = d => JSON.stringify(d ? { ...d, visibleFieldIds: undefined } : null);
  const same = query(definition) === query(viewDefinition.value);
  viewDefinition.value = definition;
  if (same) return;
  page.value = 1; load();
}
const fields = computed(() => props.table.fields.filter(field => field.isActive));
const storedKeys = ref(null);
// 工具列搜尋：後端比對所有文字、數字、日期、計算欄與單選名稱（不只第一個文字欄）。沒有文字欄的表不顯示搜尋框。
const searchable = computed(() => fields.value.some(field => field.type === 'text'));
const searchText = computed(() => searchable.value ? search.value.trim() : '');
const reportDefinition = computed(() => ({
  filters: [...(viewDefinition.value?.filters || [])],
  ...(searchText.value ? { search: searchText.value } : {}),
}));
const pageCount = computed(() => Math.max(1, Math.ceil(total.value / pageSize)));
// 名稱欄（別的表連過來時顯示這欄）固定在第一欄、一定顯示。
const nameField = computed(() => displayFieldOf(props.table));
const shownFields = computed(() => {
  const chosen = viewDefinition.value?.visibleFieldIds
    ? viewDefinition.value.visibleFieldIds.map(id => fields.value.find(f => f.id === id)).filter(Boolean)
    : personalIds.value.map(id => fields.value.find(field => field.id === id)).filter(Boolean);
  return pinNameField(chosen, nameField.value);
});
// 拖表頭換順序：管理者在「全部資料」時改的是這張表的欄位順序（大家預設看到的順序、表單預設順序）；
// 選了檢視時改的是檢視；其他人改的是自己的顯示順序。
function reorderColumn({ fieldId, beforeId }) {
  viewPanel.value?.moveBefore(fieldId, beforeId);
  if (!canManageSchema() || viewPanel.value?.isViewSelected()) return;
  const ids = props.table.fields.filter(field => field.isActive).map(field => field.id);
  const next = moveIdBefore(ids, fieldId, beforeId);
  if (next.join(',') !== ids.join(',')) emit('reorder-fields', [...next, ...props.table.fields.filter(f => !f.isActive).map(f => f.id)]);
}
// 「全部資料」用個人顯示欄位，順序照個人設定（沒存過照欄位順序）。
const personalIds = computed(() => {
  const keys = visibleFieldKeys(props.table.fields, storedKeys.value);
  const order = Array.isArray(storedKeys.value) ? storedKeys.value : [];
  const rank = key => { const index = order.indexOf(key); return index < 0 ? order.length + keys.indexOf(key) : index; };
  return [...keys].sort((a, b) => rank(a) - rank(b)).map(key => fields.value.find(field => field.fieldKey === key)?.id).filter(Boolean);
});
function savePersonalIds(ids) {
  const keys = ids.map(id => fields.value.find(field => field.id === id)?.fieldKey).filter(Boolean);
  if (!keys.length || keys.join(',') === personalIds.value.map(id => fields.value.find(field => field.id === id)?.fieldKey).join(',')) return;
  storedKeys.value = keys;
  try { localStorage.setItem(storageKey(), JSON.stringify(keys)); } catch { /* 只影響這次畫面 */ }
}
// 連結欄可收起它的自動帶入欄（只存此瀏覽器，與欄寬相同）；帶入欄預設不在顯示欄位裡。
const collapsedLinks = ref([]);
const linkToggles = computed(() => collapsibleLinkIds(shownFields.value));
const gridFields = computed(() => hideCollapsedLookups(shownFields.value, collapsedLinks.value));
function collapsedKey() { return `tablemint.collapsed-links.${props.table.id}`; }
function readCollapsed() {
  try {
    const raw = JSON.parse(localStorage.getItem(collapsedKey()) || '[]');
    return Array.isArray(raw) ? raw : [];
  } catch { return []; }
}
function toggleLink(linkId) {
  collapsedLinks.value = toggleCollapsedLink(collapsedLinks.value, linkId);
  try { localStorage.setItem(collapsedKey(), JSON.stringify(collapsedLinks.value)); } catch { /* 無法保存時只影響這次畫面 */ }
}
// 勾選：勾了才出現「刪除所選」。
const selectedIds = ref([]);
const removing = ref(false);
// 格線上的計算欄：null 或 { field（修改時）, columns, results, name }。
const calc = ref(null);
const calcBar = ref(null);
const calcBusy = ref(false);
const recordIds = computed(() => items.value.map(record => record.id));
function startCalc(field = null) {
  calc.value = { field, fieldId: field?.id || null, columns: [], results: {}, name: field?.label || '' };
}
function onCalcPreview(update) {
  if (!calc.value) return;
  calc.value = { ...calc.value, ...update };
}
async function applyCalc({ label, expression, rollupLinkFieldId, rollupSourceFieldId, decimals }) {
  const current = calc.value;
  if (!current) return;
  calcBusy.value = true;
  try {
    const latest = await api(`/api/tables/${props.table.id}`);
    // 小數位數另一支 API（同樣重算整張表）；跟算式一起套用時接在後面送。
    const setDecimals = async (fieldId, version) => (await api(`/api/tables/${props.table.id}/fields/${fieldId}/decimals`, {
      method: 'PUT', body: { decimals, expectedVersion: version },
    }));
    if (current.field) {
      let table = latest, recomputed = 0;
      if (expression) {
        const result = await api(`/api/tables/${props.table.id}/fields/${current.field.id}/formula`, {
          method: 'PUT', body: { expression, expectedVersion: table.version },
        });
        table = result.table; recomputed = result.recomputed;
      }
      if (decimals !== undefined) {
        const result = await setDecimals(current.field.id, table.version);
        table = result.table; recomputed = Math.max(recomputed, result.recomputed);
      }
      emit('table-updated', table);
      showToast(`已更新「${current.field.label}」，重算 ${recomputed} 筆`);
    } else {
      const fieldKey = allocateFieldKey(latest.fields.map(field => field.fieldKey));
      const formula = rollupLinkFieldId ? { rollupLinkFieldId, rollupSourceFieldId } : { expression };
      let table = await api(`/api/tables/${props.table.id}/fields`, {
        method: 'POST',
        body: { fieldKey, label, type: 'formula', required: false, ...formula, expectedVersion: latest.version },
      });
      if (decimals != null) {
        const created = table.fields.find(field => field.fieldKey === fieldKey);
        try { table = (await setDecimals(created.id, table.version)).table; }
        catch (error) { showToast(`已新增「${label}」，小數位數沒有套用：${error.message}`, 'error'); }
      }
      // 已存過個人顯示欄位時，把新欄加進去，否則建完會看不到。
      if (Array.isArray(storedKeys.value)) {
        storedKeys.value = [...storedKeys.value, fieldKey];
        try { localStorage.setItem(storageKey(), JSON.stringify(storedKeys.value)); } catch { /* 只影響這次畫面 */ }
      }
      emit('table-updated', table);
      showToast(`已新增計算欄「${label}」`);
    }
    calc.value = null;
    await load();
  } catch (error) {
    showToast(error.message, 'error');
  } finally {
    calcBusy.value = false;
  }
}
// 主格線最後的「▤ 子表格」欄：每個子表格一欄，表頭選單列出可加總的數字欄與筆數（已有的標出名稱）。
const detailColumns = computed(() => subtablesOf(props.table, listWorkspaceTables(store.tables, store.tableCache))
  .filter(child => child.linkField.isDetail)
  .map(child => {
    const existing = sourceId => props.table.fields.find(field => field.isActive && field.type === 'formula'
      && field.rollupLinkFieldId === child.linkField.id && field.rollupSourceFieldId === sourceId)?.label || '';
    return {
      ...child,
      sources: [
        ...child.table.fields.filter(field => field.isActive && ['number', 'formula'].includes(field.type))
          .map(field => ({ id: field.id, label: field.label, existing: existing(field.id) })),
        { id: child.linkField.id, label: '筆數', count: true, existing: existing(child.linkField.id) },
      ],
    };
  }));
// 計算列裡點子表格的「Σ」而算式已有內容時：先加一欄加總（同新增欄位 API），再把它放進算式。
// 從「▤ 子表格」欄表頭加的不放進算式，只加欄位。
async function addRollupForCalc({ linkField, sourceFieldId, label }, insert = true) {
  if (calcBusy.value) return;
  calcBusy.value = true;
  try {
    const latest = await api(`/api/tables/${props.table.id}`);
    const taken = new Set(latest.fields.map(field => field.label));
    let name = label;
    for (let index = 2; taken.has(name); index++) name = `${label} ${index}`;
    const fieldKey = allocateFieldKey(latest.fields.map(field => field.fieldKey));
    const table = await api(`/api/tables/${props.table.id}/fields`, {
      method: 'POST',
      body: { fieldKey, label: name, type: 'formula', required: false, rollupLinkFieldId: linkField.id, rollupSourceFieldId: sourceFieldId, expectedVersion: latest.version },
    });
    if (Array.isArray(storedKeys.value)) {
      storedKeys.value = [...storedKeys.value, fieldKey];
      try { localStorage.setItem(storageKey(), JSON.stringify(storedKeys.value)); } catch { /* 只影響這次畫面 */ }
    }
    emit('table-updated', table);
    await nextTick();
    if (insert) calcBar.value?.insert(`[${name}]`);
    showToast(`已加上「${name}」欄`);
    await load();
    // 從「▤」欄加的：直接選第一筆的新欄，ƒx 列示範它是怎麼加出來的。
    const created = table.fields.find(field => field.fieldKey === fieldKey);
    if (!insert && created && items.value.length) inspected.value = { fieldId: created.id, recordId: items.value[0].id, total: false };
  } catch (error) {
    showToast(error.message, 'error');
  } finally {
    calcBusy.value = false;
  }
}
watch(() => props.table.id, () => { calc.value = null; });

// 點到自動計算的格子或底部合計：上方顯示它怎麼來的。只記 Id，資料重新讀取後仍對得上。
const workspaceTables = computed(() => listWorkspaceTables(store.tables, store.tableCache));
const inspected = ref(null); // { fieldId, recordId, total }
function onInspect(target) {
  inspected.value = target && fieldSource(target.field, props.table, workspaceTables.value)
    ? { fieldId: target.field.id, recordId: target.record?.id || null, total: false } : null;
}
function inspectTotal(field) { inspected.value = { fieldId: field.id, recordId: null, total: true }; }
const inspectedField = computed(() => inspected.value && fields.value.find(field => field.id === inspected.value.fieldId) || null);
const inspectedRecord = computed(() => inspected.value?.recordId && items.value.find(record => record.id === inspected.value.recordId) || null);
const inspectedSource = computed(() => inspectedField.value && !inspected.value.total ? fieldSource(inspectedField.value, props.table, workspaceTables.value) : null);
watch(() => props.table.id, () => { inspected.value = null; });
watch(calc, value => { if (value) inspected.value = null; });
// 加總的子表格或帶入的來源表可能是別人剛建的：找不到時重新讀一次資料表清單，再判斷是否真的不存在。
const refreshedFor = new Set();
const sourceChecking = ref(false);
watch(inspectedSource, source => {
  const missing = source && (['sum', 'count'].includes(source.kind) ? !source.child : source.kind === 'lookup' && source.targetMissing);
  const key = inspected.value?.fieldId;
  if (!missing || !key || refreshedFor.has(key)) return;
  refreshedFor.add(key);
  sourceChecking.value = true;
  loadTables().catch(() => {}).finally(() => { sourceChecking.value = false; });
});

// 點到自動計算的格子或合計時，格線上方才出現 ƒx 列寫出怎麼算的；平常不佔位。
const hasSourceBar = computed(() => !!inspected.value);

// 底部合計列：數字欄的全部資料合計（跟著檢視條件與搜尋），由伺服器計算，不是只加目前這一頁。
const totals = ref(null); // { count, sums: fieldId → 合計, filtered }
const hiddenTotals = computed(() => props.table.hiddenTotalFieldIds || []);
const totalFields = computed(() => gridFields.value.filter(field => ['number', 'formula'].includes(field.type) && !hiddenTotals.value.includes(field.id)));
// 編輯結構時表頭「⋯ → 不顯示合計／顯示合計」：存在資料表上，所有人看到的都一樣。
async function toggleTotal(field) {
  const hidden = hiddenTotals.value.includes(field.id);
  const next = hidden ? hiddenTotals.value.filter(id => id !== field.id) : [...hiddenTotals.value, field.id];
  try {
    const table = await api(`/api/tables/${props.table.id}`, { method: 'PATCH', body: { expectedVersion: props.table.version, hiddenTotalFieldIds: next } });
    emit('table-updated', table);
    showToast(hidden ? `「${field.label}」顯示合計` : `「${field.label}」不顯示合計`);
  } catch (caught) {
    if (caught.status === 409) { emit('table-updated', await api(`/api/tables/${props.table.id}`)); showToast('資料表剛被改過，已重新載入，請再試一次。', 'error'); }
    else showToast(caught.message, 'error');
  }
}
const isTotalField = field => totalFields.value.some(item => item.id === field.id);
// 清單的摘要欄位（名稱後面最多 4 欄）：管理者在欄名選單「顯示在清單」切換，存在資料表上，所有人看到的都一樣。
const summary = computed(() => summaryFields(props.table));
const summaryIds = computed(() => props.table.summaryFieldIds?.length ? props.table.summaryFieldIds : summary.value.map(field => field.id));
async function toggleSummaryField(field) {
  const next = toggleSummary(props.table, field.id);
  if (!next) { showToast('清單最多顯示 8 個摘要欄位，先拿掉一個。', 'error'); return; }
  try {
    const table = await api(`/api/tables/${props.table.id}`, { method: 'PATCH', body: { expectedVersion: props.table.version, summaryFieldIds: next } });
    emit('table-updated', table);
    showToast(next.includes(field.id) ? `「${field.label}」顯示在清單` : `「${field.label}」不顯示在清單`);
  } catch (caught) {
    if (caught.status === 409) { emit('table-updated', await api(`/api/tables/${props.table.id}`)); showToast('資料表剛被改過，已重新載入，請再試一次。', 'error'); }
    else showToast(caught.message, 'error');
  }
}
const numericType = field => ['number', 'formula'].includes(field.type);
let totalsSeq = 0;
async function loadTotals() {
  const seq = ++totalsSeq;
  // 清單模式不顯示合計列，不必算。
  if (!totalFields.value.length || props.mode !== 'grid') { totals.value = null; return; }
  const definition = reportDefinition.value;
  try {
    const result = await api(`/api/tables/${props.table.id}/reports/totals`, {
      method: 'POST', body: { definition, fieldIds: totalFields.value.map(field => field.id) },
    });
    if (seq === totalsSeq) totals.value = { count: result.count, sums: result.sums || {}, filtered: definition.filters.length > 0 || !!definition.search };
  } catch {
    if (seq === totalsSeq) totals.value = null; // 合計讀不到不影響資料，下次重新讀取時再試
  }
}
const numberText = (value, field) => value == null ? '' : field?.type === 'formula' && field.decimals != null
  ? fixedNumber(field, value) : Number(value).toLocaleString('en-US', { maximumFractionDigits: 6 }).replace(/,/g, '');
watch(() => totalFields.value.map(field => field.id).join(','), () => loadTotals());
watch(reportRevision, () => loadTotals());

let loadSeq = 0;

function storageKey() {
  return `tablemint.visible-fields.${props.table.id}`;
}

function readStored() {
  try {
    const raw = localStorage.getItem(storageKey());
    return raw ? JSON.parse(raw) : null;
  } catch {
    return null;
  }
}

async function load() {
  const seq = ++loadSeq;
  loading.value = true;
  error.value = '';
  try {
    // 格線依建立順序排列，存檔後列不會跳到最上面。
    const query = {
      page: page.value,
      pageSize,
      sortBy: 'createdAt',
      sortDirection: 'ascending',
    };
    let result;
    // 清單頁沒有自己排序時，有日期的表依日期新的在前，其餘依建立時間新的在前（格線維持建立順序）。
    const listDefault = props.mode === 'list' && !viewDefinition.value?.sorts?.length;
    if (viewDefinition.value || searchText.value || listDefault) {
      const definition = viewDefinition.value ? JSON.parse(JSON.stringify(viewDefinition.value)) : {};
      if (searchText.value) definition.search = searchText.value;
      if (listDefault) { definition.sorts = newestSort(props.table); definition.newestFirst = true; }
      result = await api(`/api/tables/${props.table.id}/records/query`, { method: 'POST', body: { definition, page: page.value, pageSize } });
    } else result = await api(`/api/tables/${props.table.id}/records?${buildQuery(query)}`);
    if (seq !== loadSeq) return;
    items.value = result.items;
    total.value = result.totalCount;
    emit('loaded', result.items.map(record => record.id));
    selectedIds.value = keepSelected(selectedIds.value, result.items.map(record => record.id));
    loadTotals();
    await resolveLinks(result.items);
  } catch (caught) {
    if (seq !== loadSeq) return;
    error.value = caught.message;
    items.value = [];
  } finally {
    if (seq === loadSeq) loading.value = false;
  }
}

async function resolveLinks(records) {
  const next = { ...labels.value };
  for (const field of fields.value.filter(item => item.type === 'link' && item.linkedTableId)) {
    const ids = [...new Set(records.map(record => record.data?.[field.fieldKey]).filter(Boolean))]
      .filter(id => !next[`${field.fieldKey}:${id}`]);
    if (!ids.length) continue;
    const table = await getTable(field.linkedTableId);
    for (let start = 0; start < ids.length; start += 100) {
      const pageResult = await api(`/api/tables/${field.linkedTableId}/records?${buildQuery({
        page: 1,
        pageSize: 100,
        ids: ids.slice(start, start + 100).join(','),
      })}`);
      for (const record of pageResult.items) {
        next[`${field.fieldKey}:${record.id}`] = recordLabel(table, record);
      }
    }
  }
  labels.value = next;
}

async function onRecordSaved(saved) {
  reportRevision.value++;
  if (viewDefinition.value) { await load(); emit('changed'); return; }
  const index = items.value.findIndex(item => item.id === saved.id);
  if (index < 0) return;
  const current = items.value[index];
  if (current.version > saved.version) return;
  items.value.splice(index, 1, saved);
  await resolveLinks([saved]);
  emit('changed');
}

// 刪除勾選的資料：每筆沿用單筆刪除（先檢查、再刪，各自一個交易），不在前端假裝整批成功。
async function removeSelected() {
  const records = items.value.filter(record => selectedIds.value.includes(record.id));
  if (!records.length || removing.value) return;
  removing.value = true;
  try { await removeRecords(records); } finally { removing.value = false; }
}
async function removeRecords(records) {
  const children = subtablesOf(props.table, listWorkspaceTables(store.tables, store.tableCache))
    .filter(child => child.linkField.isDetail).map(child => `「${child.table.name}」`);
  const blockedToast = caught => {
    const body = caught.body;
    const target = body?.code === 'record_referenced' && body.referencingTableId && body.referencingRecordId
      ? { tableId: body.referencingTableId, recordId: body.referencingRecordId } : null;
    showToast(caught.message, 'error', target ? { label: '查看', run: () => emit('open-link', target) } : null);
  };
  // 先問能不能刪：被其他資料連到的不刪，並說明原因。
  const ready = [], blocked = [];
  for (const record of records) {
    try { await api(`/api/tables/${props.table.id}/records/${record.id}/delete-check`); ready.push(record); }
    catch (caught) { blocked.push(caught); }
  }
  if (!ready.length) { blockedToast(blocked[0]); return; }
  const title = ready.length === 1 ? `刪除「${recordLabel(props.table, ready[0], labels.value)}」？` : `刪除 ${ready.length} 筆資料？`;
  const notes = [
    children.length ? `底下${[...new Set(children)].join('、')}的資料會一起移到回收區，可一起還原。` : '可從回收區還原。',
    blocked.length ? `另有 ${blocked.length} 筆被其他資料連到，不會刪除。` : '',
  ].filter(Boolean).join('');
  if (!await confirmAction(title, notes)) return;
  let done = 0;
  const failed = [...blocked];
  for (const record of ready) {
    try {
      await api(`/api/tables/${props.table.id}/records/${record.id}?expectedVersion=${record.version}`, { method: 'DELETE' });
      done++;
    } catch (caught) { failed.push(caught); }
  }
  if (done) {
    reportRevision.value++;
    emit('changed');
  }
  if (failed.length) blockedToast(Object.assign(new Error(`${done ? `已移到回收區 ${done} 筆；` : ''}${failed.length} 筆沒有刪除：${failed[0].message}`), { body: failed[0].body }));
  else showToast(done === 1 ? '已移到回收區' : `已移到回收區 ${done} 筆`);
  selectedIds.value = [];
  await load();
}

async function onCreated() {
  reportRevision.value++;
  await load();
  if (page.value < pageCount.value) showToast('新資料在最後一頁');
  emit('changed');
}

let searchTimer = 0;
watch(search, () => {
  window.clearTimeout(searchTimer);
  searchTimer = window.setTimeout(() => { page.value = 1; load(); }, 300);
});
watch(() => props.table.id, () => {
  recycleOpen.value = false;
  importOpen.value = false;
  selectedIds.value = [];
  viewDefinition.value = null;
  page.value = 1;
  search.value = '';
  labels.value = {};
  storedKeys.value = readStored();
  collapsedLinks.value = readCollapsed();
  load();
});
onMounted(() => {
  storedKeys.value = readStored();
  collapsedLinks.value = readCollapsed();
  load();
});
defineExpose({ startCalc, openRecycle: () => { recycleOpen.value = true; }, openImport: () => { importOpen.value = true; }, load: () => { reportRevision.value++; return load(); }, hasViewDraft: () => viewPanel.value?.hasDraft() || mainGrid.value?.hasPendingRow() || false, allowViewUnload: value => { unloadAllowed = value; viewPanel.value?.allowUnload(value); } });
</script>

<template>
  <div class="panel-card record-workspace">
    <ViewPanel ref="viewPanel" :key="table.id" :table="table" :default-ids="personalIds" @apply="applyView" @personal-ids="savePersonalIds">
      <template #search>
        <label v-if="searchable" class="toolbar-search">
          <span class="visually-hidden">搜尋資料</span>
          <input
            v-model="search"
            class="form-control"
            type="search"
            placeholder="搜尋">
        </label>
      </template>
      <template #tools>
        <div class="btn-group mode-toggle" role="group" aria-label="顯示方式">
          <button class="btn btn-outline-secondary" type="button" :class="{ active: mode === 'list' }" :aria-pressed="mode === 'list'" @click="emit('mode', 'list')">清單</button>
          <button class="btn btn-outline-secondary" type="button" :class="{ active: mode === 'grid' }" :aria-pressed="mode === 'grid'" title="寬表格：整批編輯、匯出" @click="emit('mode', 'grid')">表格</button>
        </div>
        <button v-if="mode === 'grid'" class="btn btn-outline-secondary" type="button" @click="openGroup(null)">分組統計</button>
      </template>
      <template #actions>
        <template v-if="selectedIds.length">
          <span class="toolbar-selection" role="status">已勾選 {{ selectedIds.length }} 筆</span>
          <button class="btn btn-outline-danger" type="button" :disabled="removing" @click="removeSelected">{{ removing ? '刪除中…' : '刪除' }}</button>
          <button class="btn btn-link" type="button" @click="selectedIds = []">取消勾選</button>
        </template>
        <template v-else>
          <button v-if="canEditRecords()" class="btn btn-mint" type="button" @click="$emit('create')">＋ 新增{{ table.name }}</button>
        </template>
      </template>
    </ViewPanel>
    <RecycleBin v-if="recycleOpen" :table="table" @close="recycleOpen = false" @restored="reportRevision++; load(); emit('changed')" />
    <RecordImportPanel v-if="importOpen" :table="table" @close="importOpen = false" @imported="reportRevision++; load(); emit('changed')" />
    <SidePanel v-if="groupStart" title="分組統計" wide @close="groupStart = null">
      <ReportPanel :table="table" :definition="reportDefinition" :revision="reportRevision" :start="groupStart"
        @edit-filters="groupStart = null; viewPanel?.openSettings()" @open-dashboard="groupStart = null; emit('open-dashboard', $event)" />
    </SidePanel>
    <div>
    <div v-if="error" class="alert alert-danger m-3" role="alert">{{ error }} <button type="button" class="btn btn-outline-danger btn-sm" @click="load">重試載入資料</button></div>
    <div v-else-if="loading && !items.length" class="empty-state" role="status">正在讀取資料…</div>
    <div v-else-if="!items.length && !canEditRecords()" class="empty-state">
      <h3>{{ search || viewDefinition?.filters?.length ? '沒有符合的資料' : '還沒有資料' }}</h3>
      <p>目前沒有可顯示的資料。</p>
    </div>
    <template v-else>
      <p v-if="loading" class="px-3 pt-2 mb-0 small text-secondary" role="status">正在更新資料…</p>
      <p v-if="!items.length" class="grid-hint">{{ search || viewDefinition?.filters?.length ? '沒有符合的資料。' : mode === 'list' ? '還沒有資料，按「＋ 新增」開始。' : '還沒有資料，可從下方新增列開始。' }}</p>
      <div v-if="mode === 'list' && items.length" class="record-pick" role="listbox" :aria-label="`${table.name}清單`"
        :style="{ '--summary-count': summary.length }">
        <div class="record-pick-head" aria-hidden="true">
          <span>{{ nameField?.label || '名稱' }}</span><span v-for="field in summary" :key="field.id" :class="{ num: numericType(field) }">{{ field.label }}</span>
        </div>
        <button v-for="record in items" :key="record.id" type="button" role="option" class="record-pick-row" :class="{ active: record.id === selectedId }"
          :aria-selected="record.id === selectedId" @click="emit('select', record)">
          <span class="record-pick-name">{{ recordLabel(table, record, labels) }}</span>
          <span v-for="field in summary" :key="field.id" class="record-pick-cell" :class="{ num: numericType(field) }">{{ cellText(field, record, labels) }}</span>
        </button>
      </div>
      <template v-if="mode === 'grid'">
      <GridFormulaBar
        v-if="calc"
        ref="calcBar"
        :key="calc.fieldId || 'new'"
        :table="table"
        :field="calc.field"
        :record-ids="recordIds"
        :busy="calcBusy"
        @preview="onCalcPreview"
        @apply="applyCalc"
        @cancel="calc = null"
        @add-rollup="addRollupForCalc"
        @settings="calc = null; $emit('field-menu', $event)" />
      <GridSourceBar
        v-else-if="hasSourceBar"
        :table="table"
        :tables="workspaceTables"
        :field="inspectedField && (inspected.total ? totals : inspectedSource) ? inspectedField : null"
        :record="inspectedRecord"
        :total="inspected?.total && totals ? { value: totals.sums[inspectedField?.id], count: totals.count, filtered: totals.filtered } : null"
        :can-manage="canManageSchema()"
        :checking="sourceChecking"
        @edit="startCalc($event)"
        @settings="$emit('field-menu', $event)"
        @open-record="$emit('edit', $event)" />
      <DataGrid
        ref="mainGrid"
        :table="table"
        :fields="gridFields"
        :link-toggles="linkToggles"
        :collapsed-links="collapsedLinks"
        :formats="viewDefinition?.formats || []"
        :records="items"
        :labels="labels"
        :can-edit="canEditRecords()"
        :can-add-field="canManageSchema()"
        :name-field-id="nameField?.id || ''"
        :selectable="canEditRecords()"
        :selected-ids="selectedIds"
        @toggle-select="selectedIds = toggleSelected(selectedIds, $event)"
        @toggle-select-all="selectedIds = toggleAllSelected(selectedIds, $event)"
        @open="$emit('edit', $event)"
        @record-saved="onRecordSaved"
        @created="onCreated"
        @reload="load"
        @open-link="$emit('open-link', $event)"
        :calc="calc"
        @add-field="$emit('add-field')"
        @add-detail="$emit('add-detail')"
        @add-link="$emit('add-link')"
        @add-calc="startCalc()"
        @calc-pick="calcBar?.insert(`[${$event.label}]`)"
        @calc-edit="startCalc($event)"
        @field-menu="$emit('field-menu', $event)"
        @toggle-link="toggleLink"
        :source-refs="inspectedSource?.refs || []"
        :source-target="inspected && !inspected.total ? inspected.fieldId : ''"
        can-sort-filter
        :sort-state="viewDefinition?.sorts?.[0] || null"
        @sort="viewPanel?.sortBy($event.field.id, $event.direction)"
        @filter="viewPanel?.filterBy($event.id)"
        @group="openGroup"
        :hidden-totals="hiddenTotals"
        :summary-ids="summaryIds"
        @toggle-summary="toggleSummaryField"
        :can-reorder="true"
        @reorder="reorderColumn"
        @hide-field="viewPanel?.hideField($event.id)"
        @set-name="$emit('set-display', $event.id)"
        @delete-field="$emit('delete-field', $event)"
        :detail-columns="calc ? [] : detailColumns"
        @add-rollup="addRollupForCalc($event, false)"
        @toggle-total="toggleTotal"
        @inspect="onInspect">
        <template v-if="totals && items.length" #footer-head><span class="grid-total-head">合計（{{ totals.count }} 筆）</span></template>
        <template v-if="totals && items.length" #footer-cell="{ field }">
          <button v-if="isTotalField(field)" class="grid-total" type="button"
            :class="{ active: inspected?.total && inspected.fieldId === field.id }"
            :aria-label="`${field.label}合計 ${numberText(totals.sums[field.id], field)}`"
            @click="inspectTotal(field)">{{ numberText(totals.sums[field.id], field) }}</button>
        </template>
      </DataGrid>
      </template>
      <div class="d-flex justify-content-between align-items-center px-3 py-2">
        <small class="text-secondary">共 {{ total }} 筆</small>
        <div class="btn-group btn-group-sm">
          <button class="btn btn-outline-secondary" type="button" :disabled="page <= 1" @click="page--; load()">上一頁</button>
          <span class="btn btn-outline-secondary disabled">{{ page }} / {{ pageCount }}</span>
          <button class="btn btn-outline-secondary" type="button" :disabled="page >= pageCount" @click="page++; load()">下一頁</button>
        </div>
      </div>
    </template>
    </div>
  </div>
</template>
