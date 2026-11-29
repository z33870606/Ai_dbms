<script setup>
import { computed, ref, watch } from 'vue';
import { api } from '../api';
import { fixedNumber } from '../fieldTypes';
import { fetchLinkedRecords, fetchRecordNames } from '../linkNames';
import { LIST_PAGE_SIZE, columnKey, columnLabel, flaggedColumns, linkedText, listEntries } from '../dashboard';
import { store } from '../store';
import AppIcon from './AppIcon.vue';

// 頁面上的清單：篩選、排序、筆數與分頁都由後端算（頁面 API 會先檢查這個人看得到這頁）。
// 點一列＝選這筆（跟著它的明細與清單會換）；雙擊或「開啟」打開單筆詳情。
// preview：編輯區塊時還沒保存，改用資料表的 records/query 試算（不含「跟著」條件）。
const props = defineProps({
  pageId: { type: String, default: '' }, widget: { type: Object, required: true }, table: { type: Object, default: null },
  following: Boolean, followRecordId: { type: String, default: '' }, selectedId: { type: String, default: '' },
  revision: { type: Number, default: 0 }, preview: Boolean,
});
// flagged：這一頁有幾列被標色（例如數量比庫存多），頁面上的按鈕按下前用來提醒。
const emit = defineEmits(['select', 'open', 'loaded', 'flagged']);
const rows = ref([]), total = ref(0), page = ref(1), loading = ref(false), error = ref(''), names = ref({});
// 欄位：這張表的欄位，加上「連結帶來的欄位」（緊接在連結欄後面，值從連到的那筆讀）。
const entries = computed(() => listEntries(props.widget, props.table, store.tables));
const columns = computed(() => entries.value.filter(entry => !entry.linked).map(entry => entry.field));
const linkedRecords = ref({}); // 連結欄 Id → { 資料 Id → 資料 }
const pages = computed(() => Math.max(1, Math.ceil(total.value / LIST_PAGE_SIZE)));
const waiting = computed(() => props.following && !props.followRecordId && !props.preview);

let seq = 0;
async function load() {
  const current = ++seq;
  if (waiting.value || !props.table) { rows.value = []; total.value = 0; error.value = ''; settled.value = true; emit('loaded', []); return; }
  loading.value = true; error.value = ''; settled.value = false;
  try {
    const result = props.preview
      ? await api(`/api/tables/${props.widget.tableId}/records/query`, { method: 'POST', body: {
        definition: { filters: props.widget.filters || [], sorts: props.widget.sorts || [], visibleFieldIds: props.widget.visibleFieldIds?.length ? props.widget.visibleFieldIds : null },
        page: page.value, pageSize: 5 } })
      : await api(`/api/dashboards/${props.pageId}/widgets/${props.widget.id}/records`, { method: 'POST', body: {
        followRecordId: props.followRecordId || null, page: page.value, pageSize: LIST_PAGE_SIZE } });
    if (current !== seq) return;
    rows.value = result.items; total.value = result.totalCount;
    emit('loaded', result.items);
    const [found, linked] = await Promise.all([linkNames(result.items), loadLinked(result.items)]);
    if (current !== seq) return;
    names.value = found; linkedRecords.value = linked;
  } catch (caught) {
    if (current === seq) { error.value = caught.message; rows.value = []; emit('loaded', []); }
  } finally { if (current === seq) { loading.value = false; settled.value = true; } }

}

// 連結欄顯示對方資料的名稱（同格線）。讀不到名稱不影響清單。
async function linkNames(items) {
  const found = {};
  try {
    for (const field of columns.value.filter(f => f.type === 'link')) {
      const map = await fetchRecordNames(field.linkedTableId, items.map(r => r.data?.[field.fieldKey]));
      for (const [id, label] of Object.entries(map)) found[`${field.fieldKey}:${id}`] = label;
    }
  } catch { /* 名稱讀不到時顯示「…」 */ }
  return found;
}

// 連結帶來的欄位：每個連結欄讀一次它連到的那幾筆。讀不到時那幾格空白，不影響清單。
async function loadLinked(items) {
  const found = {};
  const links = [...new Map(entries.value.filter(e => e.linked).map(e => [e.linked.link.id, e.linked])).values()];
  try {
    for (const def of links) found[def.link.id] = await fetchLinkedRecords(def.targetTableId, items.map(r => r.data?.[def.link.fieldKey]));
  } catch { /* 讀不到時空白 */ }
  return found;
}
function linkedCell(record, def) {
  const target = linkedRecords.value[def.link.id]?.[record.data?.[def.link.fieldKey]];
  return target ? linkedText(def.field, target.data?.[def.field.fieldKey]) : '';
}

const numeric = field => ['number', 'formula'].includes(field.type);
const hasLabel = entry => (props.widget.labels || []).some(label => label.key === columnKey(entry));
// 標色：每列算出每個數字欄的值（本表存好的數字或計算結果；連結帶來的取對方那筆的值），交給 flaggedColumns 判斷。
function numberOf(record, entry) {
  const value = entry.linked
    ? linkedRecords.value[entry.linked.link.id]?.[record.data?.[entry.linked.link.fieldKey]]?.data?.[entry.field.fieldKey]
    : record.data?.[entry.field.fieldKey];
  return typeof value === 'number' ? value : null;
}
const flags = computed(() => {
  const rules = props.widget.highlights || [];
  if (!rules.length) return {};
  const result = {};
  for (const record of rows.value) {
    const values = {};
    for (const entry of entries.value) if (numeric(entry.field)) values[columnKey(entry)] = numberOf(record, entry);
    const flagged = flaggedColumns(rules, values);
    if (flagged.size) result[record.id] = flagged;
  }
  return result;
});
// 讀取中（列或連結帶來的值還沒到）回報 null＝還不知道，頁面上的按鈕會先提醒，不會當成沒有標紅。
const settled = ref(true);
watch(() => [Object.keys(flags.value).length, settled.value, (props.widget.highlights || []).length],
  ([count, ready, rules]) => emit('flagged', !rules ? 0 : ready ? count : null), { immediate: true });

function cell(record, field) {
  if (field.type === 'lookup') return record.lookups?.[field.fieldKey] ?? '';
  const value = record.data?.[field.fieldKey];
  if (value == null || value === '') return '';
  if (field.type === 'singleSelect') return field.options?.find(o => o.value === value)?.label ?? value;
  if (field.type === 'link') return names.value[`${field.fieldKey}:${value}`] || '…';
  return fixedNumber(field, value);
}


watch(() => [props.followRecordId, JSON.stringify(props.widget), props.table?.version], () => { page.value = 1; load(); }, { immediate: true });
watch(() => props.revision, () => load());
function go(delta) { page.value = Math.min(pages.value, Math.max(1, page.value + delta)); load(); }
function keySelect(event, record) {
  if (event.key === 'Enter') emit('open', record.id);
  else if (event.key === ' ') { event.preventDefault(); emit('select', record.id); }
}
</script>

<template>
  <div class="list-block" :aria-busy="loading">
    <p v-if="waiting" class="dash-state">選一筆，這裡就會列出相關資料。</p>
    <div v-else-if="error" class="dash-state dash-error" role="alert"><span>{{ error }}</span>
      <button type="button" class="btn btn-link btn-sm" @click="load">重試</button></div>
    <p v-else-if="!loading && !rows.length" class="dash-state">沒有符合條件的資料</p>
    <div v-else class="list-block-scroll">
      <table class="list-block-table">
        <thead><tr><th v-for="entry in entries" :key="entry.key" :class="{ num: numeric(entry.field), 'list-linked': entry.linked && !hasLabel(entry) }" :title="hasLabel(entry) ? (entry.linked ? entry.linked.label : entry.field.label) : undefined" scope="col">{{ columnLabel(widget, entry) }}</th><th class="list-open-col"><span class="visually-hidden">開啟</span></th></tr></thead>
        <tbody>
          <tr v-for="record in rows" :key="record.id" :class="{ selected: record.id === selectedId, flagged: flags[record.id] }" tabindex="0" :aria-selected="record.id === selectedId"
            @click="emit('select', record.id)" @dblclick="emit('open', record.id)" @keydown="keySelect($event, record)">
            <td v-for="entry in entries" :key="entry.key" :class="{ num: numeric(entry.field), 'list-flag': flags[record.id]?.has(columnKey(entry)) }">{{ entry.linked ? linkedCell(record, entry.linked) : cell(record, entry.field) }}</td>
            <td class="list-open-col"><button type="button" class="btn btn-sm btn-link" :aria-label="'開啟這筆'" title="開啟" @click.stop="emit('open', record.id)"><AppIcon name="open" :size="14" /></button></td>
          </tr>
        </tbody>
      </table>
    </div>
    <footer v-if="!waiting && !error && total" class="list-block-foot">
      <span>共 {{ total }} 筆</span>
      <template v-if="!preview && pages > 1">
        <button type="button" class="btn btn-sm btn-light" :disabled="page <= 1 || loading" aria-label="上一頁" @click="go(-1)">‹</button>
        <span>{{ page }} / {{ pages }}</span>
        <button type="button" class="btn btn-sm btn-light" :disabled="page >= pages || loading" aria-label="下一頁" @click="go(1)">›</button>
      </template>
    </footer>
  </div>
</template>
