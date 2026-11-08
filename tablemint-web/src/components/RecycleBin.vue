<script setup>
import { computed, nextTick, onMounted, ref } from 'vue';
import { api, buildQuery } from '../api';
import { formatValue, restoreFailure } from '../history';
import { loadLinkLabels } from '../historyLabels';
import { displayFieldOf, recordLabel, showToast, store } from '../store';
import SidePanel from './SidePanel.vue';

// 回收區：這張表已刪除的資料，最近刪除的在前（後端分頁）。可還原者與可刪除者相同（editor、admin）。
const props = defineProps({ table: { type: Object, required: true } });
const emit = defineEmits(['close', 'restored']);
const pageSize = 20;
const page = ref(1), total = ref(0), items = ref([]), labels = ref({});
const loading = ref(true), error = ref(''), busyId = ref(''), failures = ref({});
const list = ref(null);
const pageCount = computed(() => Math.max(1, Math.ceil(total.value / pageSize)));
// 標題已顯示顯示欄位，摘要列出其餘前 4 個一般欄位。
const summaryFields = computed(() => props.table.fields.filter(field => field.isActive && !['formula', 'lookup'].includes(field.type) && field.id !== displayFieldOf(props.table)?.id).slice(0, 4));
const tableName = id => store.tables.find(table => table.id === id)?.name || '';
let sequence = 0;

async function load() {
  const current = ++sequence;
  loading.value = true; error.value = '';
  try {
    const result = await api(`/api/tables/${props.table.id}/records/deleted?${buildQuery({ page: page.value, pageSize })}`);
    if (current !== sequence) return;
    if (!result.items.length && page.value > 1 && result.totalCount > 0) { page.value = Math.ceil(result.totalCount / pageSize); return load(); }
    items.value = result.items; total.value = result.totalCount;
    labels.value = await loadLinkLabels(props.table, result.items.map(item => ({ values: key => [item.data?.[key]] })));
  } catch (caught) { if (current === sequence) error.value = caught.message; }
  finally { if (current === sequence) loading.value = false; }
}

async function restore(item, index) {
  if (busyId.value) return;
  busyId.value = item.id;
  failures.value = { ...failures.value, [item.id]: '' };
  try {
    await api(`/api/tables/${props.table.id}/records/${item.id}/restore`, { method: 'POST', body: { expectedVersion: item.version } });
    showToast(`已還原「${recordLabel(props.table, item, labels.value)}」`);
    store.linkedRevision++; // 一起還原的子表格資料要重新讀取
    emit('restored');
    await load();
    await nextTick();
    const buttons = list.value?.querySelectorAll('.recycle-restore') || [];
    (buttons[Math.min(index, buttons.length - 1)] || list.value)?.focus();
  } catch (caught) {
    const message = restoreFailure(caught, props.table, tableName);
    if (caught.status === 409 || caught.status === 404) { await load(); showToast(message, 'error'); }
    else failures.value = { ...failures.value, [item.id]: message };
  } finally { busyId.value = ''; }
}

function move(step) { page.value += step; load(); }
const time = value => new Date(value).toLocaleString();
// 本機免登入時沒有帳號，與修改紀錄一致顯示「本機使用者」；登入時沒有紀錄（功能上線前刪除）就不顯示。
const deleter = item => item.deletedBy || (store.authEnabled ? '' : '本機使用者');
onMounted(load);
</script>

<template>
  <SidePanel :title="`回收區 · ${table.name}`" @close="emit('close')">
    <p v-if="loading && !items.length" role="status">正在讀取回收區…</p>
    <div v-else-if="error" class="alert alert-danger" role="alert">
      無法讀取回收區：{{ error }}
      <button type="button" class="btn btn-sm btn-outline-danger ms-2" @click="load">重試</button>
    </div>
    <p v-else-if="!items.length" class="empty-state">回收區是空的。</p>
    <template v-else>
      <p v-if="loading" role="status" class="small text-secondary">正在更新…</p>
      <ul ref="list" class="recycle-list" tabindex="-1" aria-label="已刪除的資料">
        <li v-for="(item, index) in items" :key="item.id" class="recycle-item">
          <div class="recycle-main">
            <strong>{{ recordLabel(table, item, labels) }}</strong>
            <span class="small text-secondary">刪除於 {{ time(item.deletedAt) }}<template v-if="deleter(item)"> · {{ deleter(item) }}</template></span>
          </div>
          <dl class="recycle-values small">
            <template v-for="field in summaryFields" :key="field.id">
              <dt>{{ field.label }}</dt><dd>{{ formatValue(field, item.data?.[field.fieldKey], labels) }}</dd>
            </template>
          </dl>
          <p v-if="failures[item.id]" class="text-danger small mb-2" role="alert">{{ failures[item.id] }}</p>
          <button type="button" class="btn btn-sm btn-mint recycle-restore" :disabled="!!busyId" :aria-label="`還原「${recordLabel(table, item, labels)}」`" @click="restore(item, index)">
            {{ busyId === item.id ? '還原中…' : '還原' }}
          </button>
        </li>
      </ul>
      <div class="d-flex justify-content-between align-items-center mt-2">
        <small class="text-secondary">共 {{ total }} 筆</small>
        <div v-if="pageCount > 1" class="btn-group btn-group-sm">
          <button class="btn btn-outline-secondary" type="button" :disabled="page <= 1 || loading" @click="move(-1)">上一頁</button>
          <span class="btn btn-outline-secondary disabled">{{ page }} / {{ pageCount }}</span>
          <button class="btn btn-outline-secondary" type="button" :disabled="page >= pageCount || loading" @click="move(1)">下一頁</button>
        </div>
      </div>
    </template>
  </SidePanel>
</template>
