<script setup>
import { computed, onMounted, ref, watch } from 'vue';
import { api, buildQuery } from '../api';
import { collapsibleLinkIds, hideCollapsedLookups, toggleCollapsedLink, toggleVisibleField, visibleFieldKeys } from '../columns';
import { canEditRecords, canManageSchema, confirmAction, firstTextField, getTable, recordLabel, showToast } from '../store';
import DataGrid from './DataGrid.vue';
import ViewPanel from './ViewPanel.vue';
import ReportPanel from './ReportPanel.vue';
import RecycleBin from './RecycleBin.vue';

const props = defineProps({
  analysis: Boolean,
  table: { type: Object, required: true },
});
const emit = defineEmits(['create', 'edit', 'changed', 'open-link', 'add-field', 'field-menu']);

const page = ref(1);
const pageSize = 50;
const search = ref('');
const items = ref([]);
const total = ref(0);
const labels = ref({});
const error = ref('');
const loading = ref(false);
const viewDefinition = ref(null);
const viewPanel = ref(null);
const reportRevision = ref(0);
const reportVisited = ref(false);
const recycleOpen = ref(false);
watch(() => props.analysis, active => { if (active) reportVisited.value = true; }, { immediate: true });
function applyView(definition) { viewDefinition.value = definition; page.value = 1; load(); }
const fields = computed(() => props.table.fields.filter(field => field.isActive));
const storedKeys = ref(null);
const textField = computed(() => firstTextField(props.table));
const reportDefinition = computed(() => ({ filters: [
  ...(viewDefinition.value?.filters || []),
  ...(search.value.trim() && textField.value ? [{ fieldId: textField.value.id, operator: 'contains', value: search.value.trim() }] : []),
] }));
const pageCount = computed(() => Math.max(1, Math.ceil(total.value / pageSize)));
const shownFields = computed(() => {
  if (viewDefinition.value?.visibleFieldIds) return viewDefinition.value.visibleFieldIds.map(id => fields.value.find(f => f.id === id)).filter(Boolean);
  const keys = new Set(visibleFieldKeys(props.table.fields, storedKeys.value));
  return fields.value.filter(field => keys.has(field.fieldKey));
});
// 連結欄可收起它的自動帶入欄（只存此瀏覽器，與欄寬相同）；預設全部展開。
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

function isShown(field) {
  return shownFields.value.some(item => item.fieldKey === field.fieldKey);
}

function toggleColumn(field) {
  const next = toggleVisibleField(
    props.table.fields,
    shownFields.value.map(item => item.fieldKey),
    field.fieldKey,
  );
  if (next.rejected) {
    showToast('至少要顯示一個欄位', 'error');
    return;
  }
  storedKeys.value = next.keys;
  localStorage.setItem(storageKey(), JSON.stringify(next.keys));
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
    if (search.value.trim() && textField.value) {
      query.searchField = textField.value.fieldKey;
      query.search = search.value.trim();
    }
    let result;
    if (viewDefinition.value) {
      const definition = JSON.parse(JSON.stringify(viewDefinition.value));
      if (search.value.trim() && textField.value) definition.filters = [...(definition.filters || []), { fieldId: textField.value.id, operator: 'contains', value: search.value.trim() }];
      result = await api(`/api/tables/${props.table.id}/records/query`, { method: 'POST', body: { definition, page: page.value, pageSize } });
    } else result = await api(`/api/tables/${props.table.id}/records?${buildQuery(query)}`);
    if (seq !== loadSeq) return;
    items.value = result.items;
    total.value = result.totalCount;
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

async function remove(record) {
  if (!await confirmAction(`刪除「${recordLabel(props.table, record)}」？`, '可從回收區還原。')) return;
  try {
    await api(`/api/tables/${props.table.id}/records/${record.id}?expectedVersion=${record.version}`, { method: 'DELETE' });
    reportRevision.value++;
    showToast('已移到回收區');
    emit('changed');
    await load();
  } catch (caught) {
    const body = caught.body;
    const target = body?.code === 'record_referenced' && body.referencingTableId && body.referencingRecordId
      ? { tableId: body.referencingTableId, recordId: body.referencingRecordId } : null;
    showToast(caught.message, 'error', target ? { label: '查看', run: () => emit('open-link', target) } : null);
  }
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
defineExpose({ openRecycle: () => { recycleOpen.value = true; }, load: () => { reportRevision.value++; return load(); }, hasViewDraft: () => viewPanel.value?.hasDraft() || false, allowViewUnload: value => viewPanel.value?.allowUnload(value) });
</script>

<template>
  <div class="panel-card record-workspace">
    <ViewPanel ref="viewPanel" :key="table.id" :table="table" @apply="applyView">
      <template #search>
        <label class="toolbar-search">
          <span class="visually-hidden">{{ textField ? `搜尋 ${textField.label}` : '搜尋資料' }}</span>
          <input
            v-model="search"
            class="form-control"
            type="search"
            :placeholder="textField ? `搜尋 ${textField.label}` : '沒有可搜尋的文字欄'"
            :disabled="!textField">
        </label>
      </template>
      <template #actions>
        <button v-if="!analysis && canEditRecords()" class="btn btn-mint" type="button" @click="$emit('create')">＋ 用表單新增</button>
      </template>
      <template #personal-columns>
        <details v-if="!viewDefinition" class="personal-columns">
          <summary>預設列表的個人顯示欄位</summary>
          <p class="small text-secondary">立即套用並保存在此瀏覽器；下方檢視設定的顯示欄位則需按「套用條件」或儲存共用檢視。</p>
          <div class="d-flex flex-wrap gap-3">
            <label v-for="field in fields" :key="field.id">
              <input type="checkbox" :checked="isShown(field)" @change="toggleColumn(field)">
              <span>{{ field.label }}</span>
            </label>
          </div>
        </details>
      </template>
    </ViewPanel>
    <RecycleBin v-if="recycleOpen" :table="table" @close="recycleOpen = false" @restored="reportRevision++; load(); emit('changed')" />
    <ReportPanel v-if="reportVisited" v-show="analysis" :active="analysis" :table="table" :definition="reportDefinition" :revision="reportRevision" @edit-filters="viewPanel?.openSettings()" />
    <div v-show="!analysis">
    <div v-if="error" class="alert alert-danger m-3" role="alert">{{ error }} <button type="button" class="btn btn-outline-danger btn-sm" @click="load">重試載入資料</button></div>
    <div v-else-if="loading && !items.length" class="empty-state" role="status">正在讀取資料…</div>
    <div v-else-if="!items.length && !canEditRecords()" class="empty-state">
      <h3>{{ search || viewDefinition?.filters?.length ? '沒有符合的資料' : '還沒有資料' }}</h3>
      <p>目前沒有可顯示的資料。</p>
    </div>
    <template v-else>
      <p v-if="loading" class="px-3 pt-2 mb-0 small text-secondary" role="status">正在更新資料…</p>
      <p v-if="!items.length" class="grid-hint">{{ search || viewDefinition?.filters?.length ? '沒有符合的資料。' : '還沒有資料，可從下方新增列開始。' }}</p>
      <details class="grid-help"><summary>操作說明</summary><p>雙擊或 Enter 編輯；Tab 儲存並移到下一格，Esc 取消。Ctrl+V 貼上多格資料。</p></details>
      <DataGrid
        :table="table"
        :fields="gridFields"
        :link-toggles="linkToggles"
        :collapsed-links="collapsedLinks"
        :formats="viewDefinition?.formats || []"
        :records="items"
        :labels="labels"
        :can-edit="canEditRecords()"
        :can-add-field="canManageSchema()"
        @open="$emit('edit', $event)"
        @delete="remove"
        @record-saved="onRecordSaved"
        @created="onCreated"
        @reload="load"
        @open-link="$emit('open-link', $event)"
        @add-field="$emit('add-field')"
        @field-menu="$emit('field-menu', $event)"
        @toggle-link="toggleLink" />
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
