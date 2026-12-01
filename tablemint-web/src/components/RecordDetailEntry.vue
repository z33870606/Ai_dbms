<script setup>
import { onMounted, ref } from 'vue';
import { api } from '../api';
import { canEditRecords, canManageSchema, confirmAction, displayFieldOf, getTable, loadTables, recordLabel, store } from '../store';
import { fetchRecordNames } from '../linkNames';
import RecordForm from './RecordForm.vue';
import RecordHistory from './RecordHistory.vue';
import FormLayoutDesigner from './FormLayoutDesigner.vue';
import { ruleFilledChanges, ruleFilledText } from '../ruleChanges';

// simple：頁面上使用時的精簡版（見 RecordForm）；不顯示路徑與調整版面。
const props = defineProps({ target: { type: Object, required: true }, simple: { type: Boolean, default: false } });
const emit = defineEmits(['close', 'open-source', 'changed', 'titled', 'saved']);
const table = ref(null), record = ref(null), form = ref(null);
const loading = ref(true), busy = ref(false), error = ref(''), notice = ref('');
const conflict = ref(false), failures = ref([]);
// 調整版面：就在打開的這張表單上排版（原本設計頁的「表單設定」），存好回到表單。
const layoutMode = ref(false), layout = ref(null);
async function layoutSaved(saved) {
  table.value = saved; store.tableCache[saved.id] = saved;
  await loadTables();
  emit('changed');
}
async function closeLayout() { if (!layout.value?.hasDraft() || await confirmAction('放棄版面的修改？', '', '放棄修改')) layoutMode.value = false; }
let pendingData = null;
const path = () => `/api/tables/${props.target.tableId}/records`;
async function load() {
  loading.value = true; error.value = '';
  try {
    const [schema, row] = await Promise.all([getTable(props.target.tableId), props.target.recordId ? api(`${path()}/${props.target.recordId}`) : null]);
    table.value = schema; record.value = row;
    emit('titled', row ? await titleOf(schema, row) : '新增');
    if (row && props.target.created) notice.value = '已建立，可以直接修改；改完按「儲存變更」。';
  } catch (caught) { error.value = caught.message; }
  finally { loading.value = false; }
}
// 標題：名稱欄；沒有名稱欄的表（例如請購單、出貨明細）用連到的資料名稱，例如「便利貼」，不顯示一串 Id。
async function titleOf(schema, row) {
  const links = (schema.fields || []).filter(field => field.isActive && field.type === 'link' && row.data?.[field.fieldKey]);
  if (displayFieldOf(schema) && row.data?.[displayFieldOf(schema).fieldKey]) return recordLabel(schema, row);
  const labels = {};
  try {
    for (const field of links) {
      const names = await fetchRecordNames(field.linkedTableId, [row.data[field.fieldKey]]);
      for (const [id, label] of Object.entries(names)) labels[`${field.fieldKey}:${id}`] = label;
    }
  } catch { /* 讀不到名稱時照舊 */ }
  return recordLabel(schema, row, labels);
}
async function saveChildren(drafts) {
  const failed = [];
  for (const draft of drafts) {
    try {
      await api(`/api/tables/${draft.tableId}/records`, { method: 'POST', body: { data: { ...draft.data, [draft.linkFieldKey]: record.value.id } } });
    } catch (caught) { failed.push({ ...draft, error: caught.message }); }
  }
  failures.value = failed;
}
async function refreshSaved() {
  // The write has already succeeded. A read failure must never cause another POST.
  try {
    record.value = await api(`${path()}/${record.value.id}`);
    form.value?.acceptSaved(record.value);
  } catch (caught) { error.value = `資料已儲存，但更新畫面失敗：${caught.message}。請關閉後重新開啟確認。`; }
  emit('changed');
}
async function save(payload, reapply = false) {
  if (busy.value || !canEditRecords()) return;
  busy.value = true; error.value = ''; notice.value = '';
  try {
    const data = payload.data;
    let before = record.value?.data || null;
    let version = record.value?.version;
    // 重新套用時以剛讀到的最新版本為準，別人改的欄位不算成規則填的。
    if (reapply) { const latest = await api(`${path()}/${record.value.id}`); version = latest.version; before = latest.data; }
    const saved = record.value
      ? await api(`${path()}/${record.value.id}`, { method: 'PATCH', body: { data, expectedVersion: version } })
      : await api(path(), { method: 'POST', body: { data } });
    record.value = saved;
    form.value?.acceptSaved(saved);
    conflict.value = false; pendingData = null;
    // 新增的那筆存好後，資料區的清單要選到它；標題（麵包屑）換成它的名稱。
    emit('saved', saved); emit('titled', await titleOf(table.value, saved));
    const retained = failures.value;
    await saveChildren(payload.childDrafts || []);
    failures.value = [...retained, ...failures.value];
    await refreshSaved();
    const filled = ruleFilledText(ruleFilledChanges(table.value.fields, data, before, saved.data));
    notice.value = failures.value.length ? '主筆已儲存；以下子表格資料尚未儲存，內容已保留。' : filled ? `資料已儲存。${filled}` : '資料已儲存';
  } catch (caught) {
    error.value = caught.message;
    conflict.value = caught.body?.code === 'record_version_conflict';
    pendingData = conflict.value ? payload : null;
  } finally { busy.value = false; }
}
async function retryChildren() {
  if (busy.value) return;
  busy.value = true; error.value = '';
  try {
    await saveChildren(failures.value);
    // Preserve any parent edits made since the previous save.
    try { form.value?.syncRecord(await api(`${path()}/${record.value.id}`)); }
    catch (caught) { error.value = `子表格已處理，但更新主筆畫面失敗：${caught.message}`; }
    emit('changed');
    notice.value = failures.value.length ? '仍有子表格資料未儲存，請查看原因。' : '保留的子表格資料已儲存';
  } finally { busy.value = false; }
}
function synced(row) { record.value = row; notice.value = ''; emit('changed'); }
defineExpose({ hasDraft: () => failures.value.length > 0 || !!form.value?.hasDraft() || !!(layoutMode.value && layout.value?.hasDraft()), isBusy: () => busy.value || !!form.value?.isBusy() || !!layout.value?.isBusy() });
onMounted(load);
</script>

<template>
  <div class="record-detail-entry" :aria-busy="loading || busy">
    <p v-if="loading" role="status">正在讀取資料…</p>
    <template v-else>
      <p v-if="table && simple && !canEditRecords()" class="text-secondary small mb-2">唯讀</p>
      <p v-if="table && !simple" class="text-secondary record-path">{{ table.name }} › {{ record ? recordLabel(table, record) : '新增' }}<span v-if="!canEditRecords()"> · 唯讀</span>
        <button v-if="canManageSchema()" type="button" class="btn btn-sm btn-link ms-auto" :aria-pressed="layoutMode" @click="layoutMode ? closeLayout() : (layoutMode = true)">{{ layoutMode ? '回到表單' : '調整版面' }}</button></p>
      <FormLayoutDesigner v-if="table && layoutMode" ref="layout" :table="table" @saved="layoutSaved" />
      <template v-if="!layoutMode">
      <div v-if="error" class="alert alert-danger" role="alert">
        {{ error }}
        <button v-if="!table" class="btn btn-sm btn-outline-danger" type="button" @click="load">重新讀取</button>
        <template v-if="conflict">
          <p class="mb-1">輸入已保留。重新套用只會覆寫本次修改的欄位；同欄位以你的輸入為準。</p>
          <button class="btn btn-sm btn-outline-danger" type="button" :disabled="busy" @click="save(pendingData, true)">載入最新版本並重新套用修改</button>
        </template>
      </div>
      <p v-if="notice" role="status" class="alert" :class="failures.length ? 'alert-warning' : 'alert-success'">{{ notice }}</p>
      <section v-if="failures.length" class="alert alert-warning" aria-label="未儲存的子表格資料">
        <ul><li v-for="(failure, index) in failures" :key="index">{{ Object.values(failure.data).join(' · ') }}：{{ failure.error }}</li></ul>
        <button type="button" class="btn btn-outline-secondary" :disabled="busy" @click="retryChildren">重試未儲存的子表格資料</button>
      </section>
      <RecordForm v-if="table" ref="form" :table="table" :record="record" :readonly="!canEditRecords() || conflict" :busy="busy" :simple="simple" :compact-calc="!simple"

        @save="save" @synced="synced" @schema-changed="table = $event" @open-source="emit('open-source', $event)" @close="emit('close')" />
      <RecordHistory v-if="table && record" :table="table" :record="record" />
      </template>
    </template>
  </div>
</template>
