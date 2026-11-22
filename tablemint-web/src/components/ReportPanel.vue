<script setup>
import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { api } from '../api';
import { newId, widgetPayload } from '../dashboard';
import { addWidgetToDashboard } from '../dashboardSave';
import { fetchRecordNames } from '../linkNames';
import { canManageSchema, showToast } from '../store';
// 分組統計（表頭「⋯ → 分組統計…」的側面板）：目前條件下全部資料依某欄分組的筆數與合計。
// 選完就重算；喜歡就「加到頁面」直接保存。start 是從哪一欄開啟的預設選擇。
const props = defineProps({ active: { type: Boolean, default: true }, table: { type: Object, required: true }, definition: { type: Object, default: null }, revision: { type: Number, default: 0 }, start: { type: Object, default: null } });
const emit = defineEmits(['edit-filters', 'open-dashboard']);
const sumId = ref(props.start?.sumId || ''), groupId = ref(props.start?.groupId || ''), result = ref(null), busy = ref(false), error = ref(''), errorKind = ref(''), notice = ref('');
const numeric = computed(() => props.table.fields.filter(f => f.isActive && ['number', 'formula'].includes(f.type)));
const categories = computed(() => props.table.fields.filter(f => f.isActive && ['text', 'singleSelect', 'date', 'link'].includes(f.type)));
const sumField = computed(() => numeric.value.find(f => f.id === sumId.value));
const groupField = computed(() => categories.value.find(f => f.id === groupId.value));
// 工具列搜尋也算一項條件。
const filterCount = computed(() => (props.definition?.filters?.length || 0) + (props.definition?.search ? 1 : 0));
const plain = label => String(label || '').replace(/\s*[（(][^（）()]*[)）]\s*$/, '');
const sumTitle = computed(() => `${plain(sumField.value?.label)}合計`);
const measure = group => sumId.value ? group.sum ?? 0 : group.count;
const maximum = computed(() => Math.max(1, ...(result.value?.groups || []).map(g => Math.abs(measure(g)))));
const signed = computed(() => (result.value?.groups || []).some(g => measure(g) < 0));
const requestKey = computed(() => JSON.stringify({ tableId: props.table.id, definition: props.definition || {}, sumFieldId: sumId.value || null, groupFieldId: groupId.value || null }));
const names = ref({});
let seq = 0, timer;
async function run() {
  clearTimeout(timer);
  if (!props.active) return;
  const current = ++seq, { tableId, ...body } = JSON.parse(requestKey.value);
  busy.value = true; error.value = ''; errorKind.value = ''; result.value = null;
  try {
    const value = await api(`/api/tables/${tableId}/reports`, { method: 'POST', body });
    const linked = groupField.value?.type === 'link' ? groupField.value.linkedTableId : '';
    const found = linked ? await fetchRecordNames(linked, value.groups.map(g => g.key)).catch(() => ({})) : {};
    if (current === seq) { names.value = found; result.value = value; }
  } catch (caught) {
    if (current !== seq) return;
    errorKind.value = caught.status === 403 ? 'permission' : caught.body?.code || 'load';
    error.value = errorKind.value === 'too_many_report_groups' ? '分組超過 200 組，請縮小篩選範圍或改用其他分組欄位。' :
      errorKind.value === 'permission' ? '你沒有讀取這份資料的權限。' :
      errorKind.value === 'invalid_report_field' ? '欄位已變更，請重新選擇。' :
      caught instanceof TypeError ? '無法連線，請稍後重試。' : caught.message;
  } finally { if (current === seq) busy.value = false; }
}
function label(key) {
  if (key == null || key === '') return '（空白）';
  if (groupField.value?.type === 'link') return names.value[key] || '…';
  return groupField.value?.options?.find(o => o.value === key)?.label || key;
}
function barStyle(group) {
  const value = measure(group), width = Math.abs(value) / maximum.value * (signed.value ? 50 : 100);
  return { width: `${width}%`, left: `${signed.value ? (value < 0 ? 50 - width : 50) : 0}%` };
}

// 加到頁面：照目前的條件、合計與分組做成一個區塊（有分組是長條圖，否則是數字卡），加到最近看的頁面並直接保存。
const adding = ref(false);
async function addToDashboard() {
  if (adding.value) return;
  adding.value = true;
  try {
    const widget = widgetPayload({
      id: newId(), type: groupId.value ? 'bar' : 'kpi', title: '', tableId: props.table.id,
      filters: (props.definition?.filters || []).map(f => ({ ...f })),
      metric: sumId.value ? 'sum' : 'count', valueFieldId: sumId.value || null, groupFieldId: groupId.value || null,
      size: groupId.value ? 'medium' : 'small',
    }, props.table);
    const saved = await addWidgetToDashboard(widget);
    showToast(`已加到「${saved.name}」`, 'normal', { label: '查看', run: () => emit('open-dashboard', saved.id) });
  } catch (caught) {
    showToast(caught.message, 'error');
  } finally { adding.value = false; }
}

watch(() => props.table.id, () => { sumId.value = ''; groupId.value = ''; notice.value = ''; });
watch(() => props.start, start => { if (start) { sumId.value = start.sumId || ''; groupId.value = start.groupId || ''; } });
watch(() => props.table.fields, () => {
  const removed = [];
  if (sumId.value && !sumField.value) { sumId.value = ''; removed.push('合計'); }
  if (groupId.value && !groupField.value) { groupId.value = ''; removed.push('分組'); }
  if (removed.length) notice.value = `${removed.join('、')}欄位已移除，已重設。`;
}, { deep: true });
watch(() => [props.active, requestKey.value, props.revision], () => {
  ++seq; clearTimeout(timer); result.value = null; error.value = ''; errorKind.value = '';
  busy.value = props.active;
  if (props.active) timer = setTimeout(run, 150);
}, { immediate: true });
onBeforeUnmount(() => { ++seq; clearTimeout(timer); });
</script>
<template>
  <section class="report-panel" aria-label="分組統計" :aria-busy="busy">
    <div class="report-controls">
      <label>合計<select v-model="sumId" class="form-select" aria-label="合計欄位"><option value="">只算筆數</option><option v-for="f in numeric" :key="f.id" :value="f.id">{{ f.label }}</option></select></label>
      <label>分組<select v-model="groupId" class="form-select" aria-label="分組欄位"><option value="">不分組</option><option v-for="f in categories" :key="f.id" :value="f.id">{{ f.label }}</option></select></label>
      <span class="report-scope">{{ filterCount ? `符合 ${filterCount} 項條件` : '全部資料' }}</span>
      <button v-if="canManageSchema()" type="button" class="btn btn-outline-secondary ms-auto" :disabled="busy || adding || !!error" @click="addToDashboard">{{ adding ? '加入中…' : '加到頁面' }}</button>
    </div>
    <p v-if="notice" role="status" class="text-secondary small">{{ notice }}</p>
    <div v-if="error" role="alert" class="alert alert-danger report-state">
      <p>{{ error }}</p>
      <button v-if="errorKind === 'too_many_report_groups'" type="button" class="btn btn-outline-secondary" @click="emit('edit-filters')">調整篩選</button>
      <button v-else type="button" class="btn btn-outline-secondary" @click="run">重試</button>
    </div>
    <p v-else-if="busy" role="status" class="report-state">計算中…</p>
    <template v-else-if="result">
      <dl class="report-total">
        <div><dt>筆數</dt><dd>{{ result.count }}</dd></div>
        <div v-if="sumId"><dt>{{ sumTitle }}</dt><dd>{{ result.sum }}</dd></div>
      </dl>
      <div v-if="result.count === 0" class="report-state">
        <p>{{ filterCount ? '沒有符合條件的資料。' : '還沒有資料。' }}</p>
        <button v-if="filterCount" type="button" class="btn btn-outline-secondary btn-sm" @click="emit('edit-filters')">調整篩選</button>
      </div>
      <div v-else-if="groupId" class="report-results" tabindex="0" role="region" aria-label="分組結果">
        <table class="table mb-0">
          <thead><tr><th scope="col">{{ groupField?.label || '分組' }}</th><th scope="col" class="report-number">筆數</th><th v-if="sumId" scope="col" class="report-number">{{ sumTitle }}</th><th scope="col" class="report-chart-heading"></th></tr></thead>
          <tbody><tr v-for="g in result.groups" :key="g.key ?? 'null'">
            <th scope="row">{{ label(g.key) }}</th><td class="report-number">{{ g.count }}</td><td v-if="sumId" class="report-number">{{ g.sum }}</td>
            <td class="report-chart"><div class="report-track" :class="{ signed }" :aria-label="`${label(g.key)}：${measure(g)}`" role="img"><span class="report-bar" :class="{ negative: measure(g) < 0 }" :style="barStyle(g)"></span></div></td>
          </tr></tbody>
        </table>
      </div>
    </template>
  </section>
</template>
