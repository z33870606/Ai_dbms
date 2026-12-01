<script setup>
import { computed, nextTick, ref, watch } from 'vue';
import { canEditRecords, confirmAction, showToast, store } from '../store';
import { downloadWorkbook } from '../api';
import { neighbour } from '../dataArea';
import RecordList from './RecordList.vue';
import RecordPane from './RecordPane.vue';

// 「資料」區的一張表（2026-12-01 改成整頁切換，像 Ragic）：清單頁全寬（名稱加摘要欄位，篩選、排序、分頁在後端，有日期的表新的在前）；
// 點一筆換成全寬的表單頁（欄位群組、計算欄一行摘要、子表格全寬、連過來的資料、修改紀錄），上方「← 清單」與上一筆、下一筆；
// 表單裡點連結在同一頁換成那一筆（麵包屑回去）。清單頁保持掛著，回來時篩選、頁數、捲動位置都還在。
// 工具列可切成「表格」（寬表格，整批編輯與匯出）；在表格裡打開一筆會換成那一筆的表單頁。
// 欄位的事在欄名選單（表格），表的事在左邊目錄的 ▾ 選單。
// routeRecordId：網址上的那一筆（#table-{表}/{筆}）；換了就打開或回到清單。record-shown：表單頁換成哪一筆（回到清單是 ''）。
const props = defineProps({
  table: { type: Object, required: true },
  routeRecordId: { type: String, default: '' },
});
const emit = defineEmits(['set-display', 'create-field', 'rename-field', 'delete-field', 'reorder-fields',
  'records-changed', 'table-updated', 'open-dashboard', 'record-shown']);
const records = ref(null), pane = ref(null);
const exporting = ref(false);
async function exportTable() {
  if (exporting.value) return;
  exporting.value = true;
  try { await downloadWorkbook([props.table.id], props.table.name); }
  catch (caught) { showToast(caught.message, 'error'); }
  finally { exporting.value = false; }
}

// 清單或表格：記在這個瀏覽器（預設清單）。
const MODE_KEY = 'tablemint.data-mode';
function readMode() { try { return localStorage.getItem(MODE_KEY) === 'grid' ? 'grid' : 'list'; } catch { return 'list'; } }
const mode = ref(readMode());
async function setMode(next) {
  if (next === mode.value) return;
  if (next === 'grid' && !await leavePane()) return;
  applyMode(next);
}
function applyMode(next) {
  mode.value = next;
  try { localStorage.setItem(MODE_KEY, next); } catch { /* 只影響這次畫面 */ }
}

// 右欄：target 換了就重新打開（第一層）；selectedId 是清單上反白的那筆（新增存好後換成新的那筆）。
const target = ref(null), selectedId = ref(''), ids = ref([]);
const previous = computed(() => neighbour(ids.value, selectedId.value, -1));
const next = computed(() => neighbour(ids.value, selectedId.value, 1));
watch(() => props.table.id, () => { target.value = null; selectedId.value = ''; });
// 網址上的那一筆換了（重新整理、瀏覽器上一頁／下一頁）：打開那一筆或回到清單。
watch(() => [props.table.id, props.routeRecordId], async ([, recordId]) => {
  const current = target.value?.tableId === props.table.id ? target.value.recordId || '' : '';
  if (recordId === current) return;
  if (!await leavePane()) { emit('record-shown', current); return; }
  if (recordId) { if (mode.value !== 'list') applyMode('list'); show(recordId, false); }
  else if (target.value) closePane(false);
}, { immediate: true });
async function leavePane() {
  if (pane.value?.isBusy()) { showToast('儲存中，請稍候。'); return false; }
  return !pane.value?.hasDraft() || confirmAction('還沒儲存，確定離開？', '修改會放棄。', '不儲存，離開');
}
// 換成表單頁時記住清單捲到哪裡，回到清單時捲回去；表單頁從頂端開始。
let listScroll = 0;
function show(recordId, announce = true) {
  if (!target.value) { listScroll = window.scrollY; }
  selectedId.value = recordId || ''; target.value = { tableId: props.table.id, recordId: recordId || null };
  if (announce && recordId) emit('record-shown', recordId);
  nextTick(() => window.scrollTo({ top: 0 }));
}
async function select(record) {
  if (record.id === selectedId.value && target.value?.recordId === record.id && pane.value?.depth() === 1) return;
  if (!await leavePane()) return;
  show(record.id);
}
async function createNew() {
  if (!canEditRecords()) { showToast('你的帳號只有檢視權限', 'error'); return; }
  if (!await leavePane()) return;
  if (mode.value !== 'list') await setMode('list');
  show('');
}
// 從表格打開一筆：表單頁回去時回到表格（記住從哪裡來）。
const returnToGrid = ref(false);
async function openFromGrid(record) {
  const scroll = window.scrollY;
  await setMode('list');
  returnToGrid.value = true;
  show(record.id);
  listScroll = scroll;
}
function closePane(announce = true) {
  target.value = null;
  if (announce) emit('record-shown', '');
  // 表單頁的「← 清單」已確認過未存內容，這裡直接切回表格。
  if (returnToGrid.value) { returnToGrid.value = false; applyMode('grid'); }
  nextTick(() => window.scrollTo({ top: listScroll }));
}
// 從格線的連結格或其他地方打開一筆：右欄已有一筆就接在後面（麵包屑可以回去），否則直接打開。
async function openTarget(item) {
  if (mode.value !== 'list') await setMode('list');
  if (target.value && pane.value) { pane.value.open(item); return; }
  if (item.tableId === props.table.id) show(item.recordId);
  else { listScroll = window.scrollY; selectedId.value = ''; target.value = item; nextTick(() => window.scrollTo({ top: 0 })); }
}
function onSaved(record) {
  if (record.tableId === props.table.id && selectedId.value !== record.id) { selectedId.value = record.id; emit('record-shown', record.id); }
  records.value?.load();
}
function onChanged() { store.linkedRevision += 1; records.value?.load(); emit('records-changed'); }

defineExpose({
  reloadRecords: () => records.value?.load(),
  hasViewDraft: () => !!records.value?.hasViewDraft() || !!pane.value?.hasDraft(),
  isBusy: () => !!pane.value?.isBusy(),
  allowViewUnload: value => records.value?.allowViewUnload(value),
  openImport: () => records.value?.openImport(),
  openRecycle: () => records.value?.openRecycle(),
  openTarget,
  exportTable,
});
</script>

<template>
  <section class="record-browser" :class="[`mode-${mode}`, { 'showing-record': mode === 'list' && target }]" :aria-label="table.name">
    <RecordList
      v-show="!(mode === 'list' && target)"
      ref="records"
      class="record-browser-list"
      :table="table"
      :mode="mode"
      :selected-id="selectedId"
      @mode="setMode"
      @select="select"
      @loaded="ids = $event"
      @create="createNew"
      @edit="openFromGrid"
      @changed="emit('records-changed')"
      @open-link="openTarget"
      @open-dashboard="emit('open-dashboard', $event)"
      @add-field="emit('create-field')"
      @add-detail="emit('create-field', 'detail')"
      @add-link="emit('create-field', 'relation')"
      @table-updated="emit('table-updated', $event)"
      @field-menu="emit('rename-field', $event)"
      @delete-field="emit('delete-field', $event)"
      @set-display="emit('set-display', $event)"
      @reorder-fields="emit('reorder-fields', $event)" />
    <div v-if="mode === 'list' && target" class="record-browser-pane panel-card">
      <RecordPane ref="pane" :target="target" :previous="previous" :next="next" :list-label="`${table.name}${returnToGrid ? '表格' : '清單'}`"
        @back="closePane" @cancel="closePane" @move="show" @saved="onSaved" @changed="onChanged" />
    </div>
  </section>
</template>
