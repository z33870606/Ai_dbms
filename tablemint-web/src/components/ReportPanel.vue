<script setup>
import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { api } from '../api';
const props = defineProps({ active: { type: Boolean, default: true }, table: { type: Object, required: true }, definition: { type: Object, default: null }, revision: { type: Number, default: 0 } });
const emit = defineEmits(['edit-filters']);
const sumId = ref(''), groupId = ref(''), result = ref(null), busy = ref(false), error = ref(''), errorKind = ref(''), notice = ref('');
const numeric = computed(() => props.table.fields.filter(f => f.isActive && ['number', 'formula'].includes(f.type)));
const categories = computed(() => props.table.fields.filter(f => f.isActive && ['text', 'singleSelect', 'date', 'link'].includes(f.type)));
const sumField = computed(() => numeric.value.find(f => f.id === sumId.value));
const groupField = computed(() => categories.value.find(f => f.id === groupId.value));
const filterCount = computed(() => props.definition?.filters?.length || 0);
const measure = group => sumId.value ? group.sum ?? 0 : group.count;
const maximum = computed(() => Math.max(1, ...(result.value?.groups || []).map(g => Math.abs(measure(g)))));
const signed = computed(() => (result.value?.groups || []).some(g => measure(g) < 0));
const requestKey = computed(() => JSON.stringify({ tableId: props.table.id, definition: props.definition || {}, sumFieldId: sumId.value || null, groupFieldId: groupId.value || null }));
let seq = 0, timer;
async function run() {
  clearTimeout(timer);
  if (!props.active) return;
  const current = ++seq, { tableId, ...body } = JSON.parse(requestKey.value);
  busy.value = true; error.value = ''; errorKind.value = ''; result.value = null;
  try {
    const value = await api(`/api/tables/${tableId}/reports`, { method: 'POST', body });
    if (current === seq) result.value = value;
  } catch (caught) {
    if (current !== seq) return;
    errorKind.value = caught.status === 403 ? 'permission' : caught.body?.code || 'load';
    error.value = errorKind.value === 'too_many_report_groups' ? '分類超過 200 組，請縮小篩選範圍或改用其他分組欄位。' :
      errorKind.value === 'permission' ? '你目前沒有讀取這份報表的權限。' :
      errorKind.value === 'invalid_report_field' ? '報表欄位已變更，請重新選擇加總或分組欄位。' :
      caught instanceof TypeError ? '無法連線，請稍後重試。' : caught.message;
  } finally { if (current === seq) busy.value = false; }
}
function label(key) {
  if (key == null || key === '') return '（空白）';
  return groupField.value?.options?.find(o => o.value === key)?.label || key;
}
function barStyle(group) {
  const value = measure(group), width = Math.abs(value) / maximum.value * (signed.value ? 50 : 100);
  return { width: `${width}%`, left: `${signed.value ? (value < 0 ? 50 - width : 50) : 0}%` };
}
watch(() => props.table.id, () => { sumId.value = ''; groupId.value = ''; notice.value = ''; });
watch(() => props.table.fields, () => {
  const removed = [];
  if (sumId.value && !sumField.value) { sumId.value = ''; removed.push('加總'); }
  if (groupId.value && !groupField.value) { groupId.value = ''; removed.push('分組'); }
  if (removed.length) notice.value = `${removed.join('、')}欄位已移除或不適用，已重設選擇。`;
}, { deep: true });
watch(() => [props.active, requestKey.value, props.revision], () => {
  ++seq; clearTimeout(timer); result.value = null; error.value = ''; errorKind.value = '';
  busy.value = props.active;
  if (props.active) timer = setTimeout(run, 150);
}, { immediate: true });
onBeforeUnmount(() => { ++seq; clearTimeout(timer); });
</script>
<template>
  <section class="report-panel" aria-label="統計報表" :aria-busy="busy">
    <div class="report-heading">
      <h3 class="h5 mb-0">統計報表</h3>
      <span class="small text-secondary">{{ filterCount ? `符合目前 ${filterCount} 項條件的全部資料` : '全部資料' }}</span>
    </div>
    <div class="report-controls">
      <label>數值加總<select v-model="sumId" class="form-select" aria-label="報表加總欄位"><option value="">只計筆數</option><option v-for="f in numeric" :key="f.id" :value="f.id">{{ f.label }}</option></select></label>
      <label>分類分組<select v-model="groupId" class="form-select" aria-label="報表分組欄位"><option value="">不分組</option><option v-for="f in categories" :key="f.id" :value="f.id">{{ f.label }}</option></select></label>
      <button type="button" class="btn btn-outline-secondary" :disabled="busy" @click="run">更新報表</button>
    </div>
    <p v-if="notice" role="status" class="text-secondary small">{{ notice }}</p>
    <p v-if="busy" role="status" class="report-state">報表載入中…</p>
    <div v-else-if="error" role="alert" class="alert alert-danger report-state">
      <p>{{ error }}</p>
      <button v-if="errorKind === 'too_many_report_groups'" type="button" class="btn btn-outline-secondary" @click="emit('edit-filters')">調整篩選</button>
      <button v-else type="button" class="btn btn-outline-secondary" @click="run">重試報表</button>
    </div>
    <template v-else-if="result">
      <dl class="report-total">
        <div><dt>符合筆數</dt><dd>{{ result.count }}</dd></div>
        <div v-if="sumId"><dt>{{ sumField?.label }}加總</dt><dd>{{ result.sum }}</dd></div>
        <div v-if="groupId && result.count"><dt>分類數</dt><dd>{{ result.groups.length }}</dd></div>
      </dl>
      <div v-if="result.count === 0" class="report-state">
        <p>{{ filterCount ? '沒有符合條件的資料。' : '還沒有資料可供統計。' }}</p>
        <button v-if="filterCount" type="button" class="btn btn-outline-secondary btn-sm" @click="emit('edit-filters')">調整篩選</button>
      </div>
      <div v-else-if="groupId" class="report-results" tabindex="0" role="region" aria-label="分類統計結果">
        <table class="table mb-0">
          <thead><tr><th scope="col">{{ groupField?.label || '分類' }}</th><th scope="col" class="report-number">筆數</th><th v-if="sumId" scope="col" class="report-number">{{ sumField?.label }}加總</th><th scope="col" class="report-chart-heading">{{ signed ? '分布（左負右正）' : '分布' }}</th></tr></thead>
          <tbody><tr v-for="g in result.groups" :key="g.key ?? 'null'">
            <th scope="row">{{ label(g.key) }}</th><td class="report-number">{{ g.count }}</td><td v-if="sumId" class="report-number">{{ g.sum }}</td>
            <td class="report-chart"><div class="report-track" :class="{ signed }" :aria-label="`${label(g.key)}：${measure(g)}`" role="img"><span class="report-bar" :class="{ negative: measure(g) < 0 }" :style="barStyle(g)"></span></div></td>
          </tr></tbody>
        </table>
      </div>
    </template>
  </section>
</template>
