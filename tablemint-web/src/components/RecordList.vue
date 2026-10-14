<script setup>
import { computed, onMounted, ref, watch } from 'vue';
import { api, buildQuery } from '../api';
import { toggleVisibleField, visibleFieldKeys } from '../columns';
import { canEditRecords, confirmAction, firstTextField, getTable, recordLabel, showToast } from '../store';

const props = defineProps({
  table: { type: Object, required: true },
});
const emit = defineEmits(['create', 'edit', 'changed', 'open-link']);

const page = ref(1);
const pageSize = 20;
const search = ref('');
const items = ref([]);
const total = ref(0);
const labels = ref({});
const error = ref('');
const loading = ref(false);
const fields = computed(() => props.table.fields.filter(field => field.isActive));
const columnsOpen = ref(false);
const storedKeys = ref(null);
const textField = computed(() => firstTextField(props.table));
const pageCount = computed(() => Math.max(1, Math.ceil(total.value / pageSize)));
const shownFields = computed(() => {
  const keys = new Set(visibleFieldKeys(props.table.fields, storedKeys.value));
  return fields.value.filter(field => keys.has(field.fieldKey));
});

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

function onRowClick(event, record) {
  if (event.target.closest('button, a, .link-badge')) return;
  emit('edit', record);
}

async function load() {
  loading.value = true;
  error.value = '';
  try {
    const query = {
      page: page.value,
      pageSize,
      sortBy: 'updatedAt',
      sortDirection: 'descending',
    };
    if (search.value.trim() && textField.value) {
      query.searchField = textField.value.fieldKey;
      query.search = search.value.trim();
    }
    const result = await api(`/api/tables/${props.table.id}/records?${buildQuery(query)}`);
    items.value = result.items;
    total.value = result.totalCount;
    await resolveLinks(result.items);
  } catch (caught) {
    error.value = caught.message;
    items.value = [];
  } finally {
    loading.value = false;
  }
}

async function resolveLinks(records) {
  const next = {};
  for (const field of fields.value.filter(item => item.type === 'link' && item.linkedTableId)) {
    const ids = [...new Set(records.map(record => record.data?.[field.fieldKey]).filter(Boolean))];
    if (!ids.length) continue;
    const table = await getTable(field.linkedTableId);
    const pageResult = await api(`/api/tables/${field.linkedTableId}/records?${buildQuery({
      page: 1,
      pageSize: 100,
      ids: ids.join(','),
    })}`);
    for (const record of pageResult.items) {
      next[`${field.fieldKey}:${record.id}`] = recordLabel(table, record);
    }
  }
  labels.value = next;
}

function openLink(field, record) {
  const recordId = record.data?.[field.fieldKey];
  if (!field.linkedTableId || !recordId) return;
  emit('open-link', {
    tableId: field.linkedTableId,
    recordId,
    label: labels.value[`${field.fieldKey}:${recordId}`] || '',
  });
}

function display(record, field) {
  if (field.type === 'lookup') {
    const lookedUp = record.lookups?.[field.fieldKey];
    return lookedUp == null || lookedUp === '' ? '—' : String(lookedUp);
  }
  const value = record.data?.[field.fieldKey];
  if (value == null || value === '') return '—';
  if (field.type === 'singleSelect') {
    return field.options.find(option => option.value === value)?.label || value;
  }
  if (field.type === 'link') return labels.value[`${field.fieldKey}:${value}`] || String(value).slice(0, 8);
  return String(value);
}

function formatTime(value) {
  return new Intl.DateTimeFormat('zh-TW', { month: 'numeric', day: 'numeric', hour: '2-digit', minute: '2-digit' })
    .format(new Date(value));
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

let searchTimer = 0;
watch(search, () => {
  window.clearTimeout(searchTimer);
  searchTimer = window.setTimeout(() => { page.value = 1; load(); }, 300);
});
watch(() => props.table.id, () => {
  page.value = 1;
  search.value = '';
  columnsOpen.value = false;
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
  <div v-if="error" class="alert alert-danger">{{ error }}</div>
  <div v-else-if="loading && !items.length && !search" class="panel-card empty-state">正在讀取資料…</div>
  <div v-else class="panel-card">
    <div v-if="items.length || search" class="panel-toolbar">
      <div class="toolbar-filters">
        <div class="search-box">
          <input
            v-model="search"
            :placeholder="textField ? `搜尋 ${textField.label}` : '沒有可搜尋的文字欄'"
            :disabled="!textField">
        </div>
        <div class="column-picker">
          <button class="btn btn-outline-secondary" type="button" @click="columnsOpen = !columnsOpen">顯示欄位</button>
          <div v-if="columnsOpen" class="column-menu">
            <label v-for="field in fields" :key="field.id">
              <input type="checkbox" :checked="isShown(field)" @change="toggleColumn(field)">
              <span>{{ field.label }}</span>
            </label>
          </div>
        </div>
      </div>
      <button v-if="canEditRecords()" class="btn btn-mint" type="button" @click="$emit('create')">＋ 新增資料</button>
    </div>
    <div v-if="!items.length" class="empty-state">
      <h3>{{ search ? '沒有符合的資料' : '還沒有資料' }}</h3>
      <p v-if="!search">{{ canEditRecords() ? '新增第一筆資料，開始使用這張表。' : '目前沒有可顯示的資料。' }}</p>
      <button v-if="canEditRecords() && !search" class="btn btn-mint" type="button" @click="$emit('create')">新增第一筆資料</button>
    </div>
    <template v-else>
    <div class="table-responsive">
      <table class="table data-table mb-0">
        <thead>
          <tr>
            <th v-for="field in shownFields" :key="field.id">{{ field.type === 'link' ? '🔗 ' : '' }}{{ field.label }}</th>
            <th class="cell-time">更新時間</th>
            <th class="cell-actions"></th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="record in items" :key="record.id" class="data-row" @click="onRowClick($event, record)">
            <td v-for="field in shownFields" :key="field.id">
              <button
                v-if="field.type === 'link' && record.data?.[field.fieldKey]"
                class="badge rounded-pill bg-primary-subtle text-primary border border-primary-subtle px-2 py-1 link-badge"
                type="button"
                @click="openLink(field, record)">
                🔗 {{ display(record, field) }}
              </button>
              <span v-else-if="field.type === 'singleSelect' && record.data?.[field.fieldKey]" class="pill">{{ display(record, field) }}</span>
              <span v-else>{{ display(record, field) }}</span>
            </td>
            <td class="cell-time">{{ formatTime(record.updatedAt) }}</td>
            <td class="cell-actions">
              <div v-if="canEditRecords()" class="d-flex justify-content-end gap-1 flex-nowrap">
                <button class="btn btn-sm btn-outline-secondary" type="button" @click="$emit('edit', record)">編輯</button>
                <button class="btn btn-sm btn-outline-danger" type="button" @click="remove(record)">刪除</button>
              </div>
              <div v-else class="d-flex justify-content-end flex-nowrap">
                <button class="btn btn-sm btn-outline-secondary" type="button" @click="$emit('edit', record)">檢視</button>
              </div>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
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
