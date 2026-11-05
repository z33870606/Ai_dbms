<script setup>
import { computed, ref } from 'vue';
import { api } from '../api';
import { loadTables } from '../store';
import { createTransferRetry } from '../transferRetry';
const props = defineProps({ tables: { type: Array, required: true }, blocked: Boolean });
const busy = ref(false), error = ref(''), selected = ref(null), preview = ref(null), applied = ref([]);
const retry = createTransferRetry(), uncertain = ref(false);
const candidates = computed(() => {
  const result = [];
  for (const source of props.tables) {
    for (const target of props.tables) {
      if (source.id === target.id) continue;
      for (const field of source.fields.filter(field => field.isActive && ['text', 'number'].includes(field.type))) {
        for (const other of target.fields.filter(other => other.isActive && other.type === field.type && other.label.trim() === field.label.trim())) {
          const id = `${source.id}/${field.id}/${target.id}/${other.id}`;
          if (!applied.value.includes(id)) result.push({ id, source, target, field, other });
        }
      }
    }
  }
  return result;
});
function request(item) { return { sourceTableId: item.source.id, sourceFieldId: item.field.id, targetTableId: item.target.id, targetFieldId: item.other.id }; }
async function inspect(item) {
  if (busy.value || props.blocked || uncertain.value) return;
  selected.value = item; preview.value = null; error.value = ''; busy.value = true;
  try { preview.value = await api('/api/imports/relations/preview', { method: 'POST', body: request(item) }); }
  catch (caught) { error.value = caught.message; }
  finally { busy.value = false; }
}
async function apply() {
  if (busy.value || props.blocked) return;
  busy.value = true; error.value = '';
  try {
    const body = retry.body || retry.prepare({ relation: request(selected.value), label: `${selected.value.field.label}（連結 ${selected.value.target.name}）`, fingerprint: preview.value.fingerprint });
    const result = await api('/api/imports/relations/apply', { method: 'POST', body });
    if (!result?.id) throw new Error('伺服器回應不完整，請重試確認。');
    retry.success(); uncertain.value = false;
    applied.value.push(selected.value.id); preview.value = null; selected.value = null;
    try { await loadTables(); }
    catch { error.value = '關聯已建立，但資料表清單更新失敗，請重新整理；不需再次套用。'; }
  } catch (caught) {
    uncertain.value = retry.failure(caught);
    error.value = caught.message;
    if (!uncertain.value) preview.value = null;
  }
  finally { busy.value = false; }
}
defineExpose({ isBusy: () => busy.value, hasDraft: () => uncertain.value });
</script>
<template>
  <section v-if="tables.length > 1" class="import-block">
    <h3 class="h6">關聯建議</h3>
    <p class="small text-secondary">依本次已建立資料表的同名、同型別欄位建議。保留原始欄，另建連結欄；空白編號略過。</p>
    <p v-if="applied.length" role="status">已套用 {{ applied.length }} 個關聯。</p>
    <p v-if="!candidates.length">目前沒有可建議的關聯，可在設計模式建立。</p>
    <button v-for="item in candidates" :key="item.id" class="btn btn-outline-secondary d-block mb-2" type="button" :disabled="busy || blocked || uncertain" @click="inspect(item)">{{ item.source.name }}「{{ item.field.label }}」 → {{ item.target.name }}「{{ item.other.label }}」</button>
    <p v-if="busy" role="status">檢查／套用關聯中…</p>
    <p v-if="error" role="alert" class="text-danger">{{ error }}</p>
    <div v-if="uncertain" class="alert alert-warning" role="alert">
      <p>尚未確認關聯是否已建立。請重試確認原操作，暫勿新增其他關聯；關閉或重新整理會失去重試資料。</p>
      <button type="button" class="btn btn-mint" :disabled="busy || blocked" @click="apply">重試確認關聯結果</button>
    </div>
    <div v-if="preview && !uncertain">
      <p>符合 {{ preview.matched }} 筆，找不到或不唯一 {{ preview.missing }} 筆，目標重複編號 {{ preview.duplicateKeys }} 組。</p>
      <p v-if="preview.missingValues?.length">找不到或不唯一的值（最多列 10 個） {{ preview.missingValues.join('、') }}</p>
      <p v-if="preview.duplicateValues?.length">重複編號（最多列 10 個） {{ preview.duplicateValues.join('、') }}</p>
      <button class="btn btn-mint" type="button" :disabled="busy || blocked || !preview.matched || preview.missing > 0 || preview.duplicateKeys > 0" @click="apply">確認建立連結欄並填入資料</button>
    </div>
  </section>
</template>
