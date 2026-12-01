<script setup>
import { computed, onMounted, reactive, ref, watch } from 'vue';
import { api } from '../api';
import { fixedNumber } from '../fieldTypes';
import { explainField } from '../fieldSource';
import { fetchRecordNames } from '../linkNames';
import { listWorkspaceTables } from '../subtables';
import { columnLabel } from '../dashboard';
import { canEditRecords, confirmAction, getTable, recordLabel, showToast, store } from '../store';

// 明細區塊的「唯讀摘要」（例如撿貨單）：只顯示區塊選定的欄位，不是整張表單。
// 計算欄點數字才寫出怎麼算；要改整筆再點「修改」（打開單筆詳情）。
// 區塊上的按鈕（例如「標為已出貨」）走後端 actions 端點：照保存的設定改那一筆，驗證、版本與交易同一般修改。
// warning：同一張單的其他清單有標紅（例如品項庫存不夠）時，按按鈕前先提醒。
const props = defineProps({
  pageId: { type: String, default: '' }, widget: { type: Object, required: true },
  tableId: { type: String, required: true }, recordId: { type: String, required: true },
  warning: { type: String, default: '' }, revision: { type: Number, default: 0 },
});
const emit = defineEmits(['changed', 'open-record']);
const table = ref(null), record = ref(null), names = ref({}), loading = ref(true), error = ref(''), busy = ref(false);
const opened = reactive({});

const fields = computed(() => (props.widget.visibleFieldIds || [])
  .map(id => table.value?.fields.find(f => f.id === id && f.isActive)).filter(Boolean));
const label = field => columnLabel(props.widget, { field });
const actions = computed(() => canEditRecords() ? props.widget.actions || [] : []);

async function load() {
  loading.value = true; error.value = '';
  try {
    const [schema, row] = await Promise.all([getTable(props.tableId), api(`/api/tables/${props.tableId}/records/${props.recordId}`)]);
    table.value = schema; record.value = row;
    const found = {};
    for (const field of fields.value.filter(f => f.type === 'link' && row.data?.[f.fieldKey])) {
      try { Object.assign(found, await fetchRecordNames(field.linkedTableId, [row.data[field.fieldKey]])); } catch { /* 名稱讀不到時顯示「…」 */ }
    }
    names.value = found;
  } catch (caught) { error.value = caught.status === 404 ? '這筆資料已被刪除' : caught.message; }
  finally { loading.value = false; }
}
onMounted(load);
// 頁面上別的區塊改了資料（或按了重新整理）時跟著重讀。
watch(() => props.revision, () => { if (!busy.value) load(); });

function text(field) {
  if (field.type === 'lookup') return record.value?.lookups?.[field.fieldKey] ?? '';
  const value = record.value?.data?.[field.fieldKey];
  if (value == null || value === '') return '';
  if (field.type === 'singleSelect') return field.options?.find(o => o.value === value)?.label ?? value;
  if (field.type === 'link') return names.value[value] || '…';
  return fixedNumber(field, value);
}
// 計算欄點數字才出現怎麼算（算式與這一筆代入的數字，或統計的對象與條件）。
function explanation(field) {
  if (field.type !== 'formula') return null;
  const inputs = { ...(record.value?.data || {}), ...(record.value?.lookups || {}) };
  return explainField(field, table.value, listWorkspaceTables(store.tables, store.tableCache), inputs);
}
const optionLabel = action => table.value?.fields.find(f => f.id === action.fieldId)?.options?.find(o => o.value === action.value)?.label || '';
const already = action => action.kind !== 'create' && record.value?.data?.[table.value?.fields.find(f => f.id === action.fieldId)?.fieldKey] === action.value;

async function run(action) {
  if (busy.value || !record.value) return;
  if (props.warning && !await confirmAction(`${props.warning}，仍要${action.label}？`, '', action.label)) return;
  busy.value = true;
  const name = recordLabel(table.value, record.value);
  try {
    const result = await api(`/api/dashboards/${props.pageId}/widgets/${props.widget.id}/actions/${action.id}`,
      { method: 'POST', body: { recordId: record.value.id, expectedVersion: record.value.version } });
    if (action.kind === 'create') {
      // 新增一筆〔另一張表〕：建好後打開那筆，讓人補上其他欄位（例如請購的數量）。
      const target = store.tables.find(t => t.id === result.tableId);
      showToast(`${name}：已建立一筆「${target?.name || '資料'}」`);
      emit('changed');
      // 已經建立了：打開那筆時上方寫明「已建立，可以直接修改」，不會以為還沒存。
      emit('open-record', { tableId: result.tableId, recordId: result.id, created: true });
    } else {
      record.value = result;
      showToast(`${name}：已${action.label}`);
      emit('changed');
    }
  } catch (caught) {
    if (caught.body?.code === 'record_version_conflict') { showToast('這筆剛被別人改過，已重新讀取，請再確認一次', 'error'); await load(); }
    else showToast(caught.message, 'error');
  } finally { busy.value = false; }
}
</script>

<template>
  <div class="detail-summary" :aria-busy="loading || busy">
    <p v-if="loading" class="dash-state" role="status">讀取中…</p>
    <div v-else-if="error" class="dash-state dash-error" role="alert"><span>{{ error }}</span>
      <button type="button" class="btn btn-link btn-sm" @click="load">重試</button></div>
    <template v-else>
      <dl class="summary-fields">
        <div v-for="field in fields" :key="field.id" class="summary-field">
          <dt>{{ label(field) }}</dt>
          <dd>
            <button v-if="explanation(field)" type="button" class="summary-calc" :aria-expanded="String(!!opened[field.id])" title="點一下看怎麼算"
              @click="opened[field.id] = !opened[field.id]">{{ text(field) || '—' }}</button>
            <template v-else>{{ text(field) || '—' }}</template>
            <small v-if="opened[field.id]" class="form-source">＝ {{ explanation(field).text }}<template v-if="explanation(field).steps"><br>{{ explanation(field).steps }}</template></small>
          </dd>
        </div>
      </dl>
      <div class="summary-actions">
        <button v-for="(action, index) in actions" :key="action.id" type="button" class="btn" :class="index === 0 ? 'btn-mint' : 'btn-outline-secondary'" :disabled="busy || already(action)"
          :title="already(action) ? `已經是「${optionLabel(action)}」` : undefined" @click="run(action)">{{ busy ? '處理中…' : action.label }}</button>
        <button type="button" class="btn btn-outline-secondary" @click="emit('open-record', { tableId, recordId })">{{ canEditRecords() ? '修改' : '查看全部' }}</button>
      </div>
    </template>
  </div>
</template>
