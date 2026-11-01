<script setup>
import { computed, ref, watch } from 'vue';
import { api } from '../api';
const props = defineProps({ table: { type: Object, required: true }, definition: { type: Object, default: null }, revision: { type: Number, default: 0 } });
const sumId = ref(''), groupId = ref(''), result = ref(null), busy = ref(false), error = ref('');
const numeric = computed(() => props.table.fields.filter(f => f.isActive && ['number','formula'].includes(f.type)));
const categories = computed(() => props.table.fields.filter(f => f.isActive && ['text','singleSelect','date','link'].includes(f.type)));
const max = computed(() => Math.max(1, ...(result.value?.groups || []).map(g => Math.abs(sumId.value ? g.sum || 0 : g.count))));
let seq = 0;
async function run() {
  const current = ++seq; busy.value = true; error.value = ''; result.value = null;
  try {
    const value = await api(`/api/tables/${props.table.id}/reports`, { method: 'POST', body: {
      definition: props.definition || {}, sumFieldId: sumId.value || null, groupFieldId: groupId.value || null,
    } });
    if (current === seq) result.value = value;
  } catch (caught) { if (current === seq) error.value = caught.message; }
  finally { if (current === seq) busy.value = false; }
}
function label(key) {
  if (key == null || key === '') return '（空白）';
  const field = props.table.fields.find(f => f.id === groupId.value);
  return field?.options?.find(o => o.value === key)?.label || key;
}
watch(() => props.table.id, () => { sumId.value = ''; groupId.value = ''; });
watch(() => [props.table.id, props.definition, props.revision, sumId.value, groupId.value], run, { immediate: true });
</script>
<template>
  <section class="panel-card p-3 mb-3 report-panel">
    <h3 class="h5">報表</h3>
    <p class="small text-secondary">統計全部符合目前條件的資料，不受列表頁碼影響。最多 200 組，超過時請縮小條件。</p>
    <div class="d-flex gap-3 flex-wrap mb-3">
      <label>數值加總<select v-model="sumId" class="form-select" aria-label="報表加總欄位"><option value="">只計筆數</option><option v-for="f in numeric" :key="f.id" :value="f.id">{{ f.label }}</option></select></label>
      <label>分類分組<select v-model="groupId" class="form-select" aria-label="報表分組欄位"><option value="">不分組</option><option v-for="f in categories" :key="f.id" :value="f.id">{{ f.label }}</option></select></label>
      <button type="button" class="btn btn-outline-secondary" :disabled="busy" @click="run">更新報表</button>
    </div>
    <p v-if="busy" role="status">報表載入中…</p>
    <p v-else-if="error" role="alert" class="text-danger">{{ error }}</p>
    <template v-else-if="result">
      <p class="report-total">符合筆數：{{ result.count }}<span v-if="sumId"> · 加總：{{ result.sum }}</span></p>
      <p v-if="result.count === 0">沒有符合條件的資料。</p>
      <table v-else-if="groupId" class="table"><thead><tr><th>分類</th><th>筆數</th><th v-if="sumId">加總</th><th>長條圖（{{ sumId ? '加總絕對值' : '筆數' }}）</th></tr></thead>
        <tbody><tr v-for="g in result.groups" :key="g.key ?? 'null'"><th>{{ label(g.key) }}</th><td>{{ g.count }}</td><td v-if="sumId">{{ g.sum }}</td>
          <td style="width:40%"><div class="report-bar" :style="{ width: `${Math.abs(sumId ? g.sum || 0 : g.count) / max * 100}%`, background: sumId && g.sum < 0 ? '#bc4d43' : '#26816b' }" :aria-label="String(sumId ? g.sum : g.count)"></div></td>
        </tr></tbody></table>
    </template>
  </section>
</template>
<style scoped>.report-bar { height: 20px; min-width: 1px; border-radius: 3px; } th { overflow-wrap: anywhere; }</style>
