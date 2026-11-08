<script setup>
import { computed, ref } from 'vue';
import { api } from '../api';
import { canEditRecords, canManageSchema } from '../store';
import { approvalActor } from '../history';
const props = defineProps({ table: Object, record: Object, dirty: Boolean });
const emit = defineEmits(['changed']);
const comment = ref(''), busy = ref(false), error = ref(''), refreshRequired = ref(false), message = ref('');
const state = computed(() => props.record.approval?.state || 'draft');
const names = { draft: '草稿', pending: '待審', approved: '已核准', rejected: '已退回' };
async function transition(action) {
  if (busy.value || props.dirty || refreshRequired.value) return;
  busy.value = true; error.value = ''; message.value = '';
  let submitted = false;
  try {
    await api(`/api/tables/${props.table.id}/records/${props.record.id}/approval`, { method: 'POST', body: { action, expectedVersion: props.record.version, comment: comment.value || null } });
    submitted = true;
    emit('changed', await api(`/api/tables/${props.table.id}/records/${props.record.id}`));
    comment.value = '';
    message.value = '簽核狀態已更新';
  } catch (caught) {
    refreshRequired.value = submitted || caught.status === 409 || caught instanceof TypeError;
    error.value = submitted ? '操作已送出，但無法載入結果。請先載入最新簽核狀態。' : caught.status === 409 ? '資料或簽核狀態已變更，意見仍保留。' : caught.status === 403 ? '你目前沒有執行此簽核操作的權限。' : caught.message;
  }
  finally { busy.value = false; }
}
async function refresh() {
  if (busy.value) return;
  busy.value = true; error.value = '';
  try {
    emit('changed', await api(`/api/tables/${props.table.id}/records/${props.record.id}`));
    refreshRequired.value = false;
    message.value = '已載入最新狀態，請確認後再操作；意見仍保留。';
  } catch (caught) { error.value = caught.message; }
  finally { busy.value = false; }
}
defineExpose({ hasDraft: () => !!comment.value.trim(), isBusy: () => busy.value });
</script>
<template>
  <section class="wide border rounded p-3 approval-panel">
    <h3 class="h6">簽核：{{ names[state] }}</h3>
    <p v-if="['pending', 'approved'].includes(state)" class="small text-secondary">此筆資料與子表格已鎖定，無法修改。</p>
    <details class="context-help"><summary>簽核說明</summary><p>送出已儲存的版本；管理者可審核，包含自己提交的資料。核准後不能重新編輯。</p></details>
    <p v-if="dirty" class="text-warning">欄位有未儲存變更，請先儲存再送審；子表格草稿也請先存檔。</p>
    <p v-if="error" class="text-danger" role="alert">{{ error }}</p>
    <p v-if="message" role="status">{{ message }}</p>
    <button v-if="refreshRequired" type="button" class="btn btn-outline-secondary mb-2" :disabled="busy" @click="refresh">載入最新簽核狀態</button>
    <p v-if="state === 'approved' && comment" class="small">未送出的意見：{{ comment }} <button type="button" class="btn btn-link btn-sm" @click="comment = ''">清除意見</button></p>
    <template v-if="canEditRecords() && state !== 'approved'">
      <textarea v-model="comment" :disabled="busy" class="form-control mb-2" aria-label="簽核意見" maxlength="2000" placeholder="意見（退回時必填）"></textarea>
      <button v-if="['draft','rejected'].includes(state)" type="button" class="btn btn-outline-primary" :disabled="busy || dirty || refreshRequired" @click="transition('submit')">提交已儲存版本</button>
      <template v-if="state === 'pending' && canManageSchema()">
        <button type="button" class="btn btn-mint me-2" :disabled="busy || dirty || refreshRequired" @click="transition('approve')">核准</button>
        <button type="button" class="btn btn-outline-danger" :disabled="busy || dirty || refreshRequired || !comment.trim()" @click="transition('reject')">退回</button>
      </template>
    </template>
    <ol v-if="record.approval?.history?.length" class="small mt-2 mb-0"><li v-for="(entry,i) in record.approval.history" :key="i">{{ names[entry.state] }} · {{ approvalActor(entry) }} · {{ new Date(entry.at).toLocaleString() }} · {{ entry.comment || '無意見' }}</li></ol>
  </section>
</template>
