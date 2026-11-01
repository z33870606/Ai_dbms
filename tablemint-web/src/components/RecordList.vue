<script setup>
import { computed, onMounted, ref, watch } from 'vue';
import { api, buildQuery } from '../api';
import { toggleVisibleField, visibleFieldKeys } from '../columns';
import { canEditRecords, canManageSchema, confirmAction, firstTextField, getTable, recordLabel, showToast } from '../store';
import DataGrid from './DataGrid.vue';
import ViewPanel from './ViewPanel.vue';
import ReportPanel from './ReportPanel.vue';

const props = defineProps({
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
const reportOpen = ref(false), reportRevision = ref(0);
function applyView(definition) { viewDefinition.value = definition; page.value = 1; load(); }
const fields = computed(() => props.table.fields.filter(field => field.isActive));
const columnsOpen = ref(false);
const storedKeys = ref(null);
const textField = computed(() => firstTextField(props.table));
const pageCount = computed(() => Math.max(1, Math.ceil(total.value / pageSize)));
const shownFields = computed(() => {
  if (viewDefinition.value?.visibleFieldIds) return viewDefinition.value.visibleFieldIds.map(id => fields.value.find(f => f.id === id)).filter(Boolean);
  const keys = new Set(visibleFieldKeys(props.table.fields, storedKeys.value));
  return fields.value.filter(field => keys.has(field.fieldKey));
});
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
  reportRevision.value++;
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
  if (!await confirmAction('刪除這筆資料？', '這筆資料會從列表移除。')) return;
  try {
    await api(`/api/tables/${props.table.id}/records/${record.id}?expectedVersion=${record.version}`, { method: 'DELETE' });
    showToast('資料已刪除');
    emit('changed');
    await load();
  } catch (caught) {
    showToast(caught.message, 'error');
  }
}

async function onCreated() {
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
  viewDefinition.value = null;
  page.value = 1;
  search.value = '';
  columnsOpen.value = false;
  labels.value = {};
  storedKeys.value = readStored();
  load();
});
onMounted(() => {
  storedKeys.value = readStored();
  load();
});
defineExpose({ load });
</script>

<template>
  <ViewPanel :key="table.id" :table="table" @apply="applyView" />
  <button type="button" class="btn btn-outline-secondary mb-3" @click="reportOpen = !reportOpen">{{ reportOpen ? '隱藏報表' : '顯示報表' }}</button>
  <ReportPanel v-if="reportOpen" :table="table" :definition="viewDefinition ? { ...viewDefinition, filters: [...(viewDefinition.filters || []), ...(search.trim() && textField ? [{ fieldId: textField.id, operator: 'contains', value: search.trim() }] : [])] } : { filters: search.trim() && textField ? [{ fieldId: textField.id, operator: 'contains', value: search.trim() }] : [] }" :revision="reportRevision" />
  <div v-if="error" class="alert alert-danger">{{ error }}</div>
  <div v-else-if="loading && !items.length && !search" class="panel-card empty-state">正在讀取資料…</div>
  <div v-else class="panel-card">
    <div class="panel-toolbar">
      <div class="toolbar-filters">
        <div class="search-box">
          <input
            v-model="search"
            :placeholder="textField ? `搜尋 ${textField.label}` : '沒有可搜尋的文字欄'"
            :disabled="!textField">
        </div>
        <div v-if="!viewDefinition" class="column-picker">
          <button class="btn btn-outline-secondary" type="button" @click="columnsOpen = !columnsOpen">顯示欄位</button>
          <div v-if="columnsOpen" class="column-menu">
            <label v-for="field in fields" :key="field.id">
              <input type="checkbox" :checked="isShown(field)" @change="toggleColumn(field)">
              <span>{{ field.label }}</span>
            </label>
          </div>
        </div>
      </div>
      <button v-if="canEditRecords()" class="btn btn-mint" type="button" @click="$emit('create')">＋ 用表單新增</button>
    </div>
    <div v-if="!items.length && !canEditRecords()" class="empty-state">
      <h3>{{ search ? '沒有符合的資料' : '還沒有資料' }}</h3>
      <p>目前沒有可顯示的資料。</p>
    </div>
    <template v-else>
      <p class="grid-hint">
        單擊選取格子，雙擊或按 Enter 編輯；Tab 存檔並移到下一格，Esc 取消。可從 Excel 複製多格後按 Ctrl+V 貼上。
        <span v-if="search && !items.length">沒有符合的資料。</span>
      </p>
      <DataGrid
        :table="table"
        :fields="shownFields"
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
        @field-menu="$emit('field-menu', $event)" />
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
</template>
