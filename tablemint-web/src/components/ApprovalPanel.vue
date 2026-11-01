<script setup>
import { computed, ref } from 'vue';
import { api } from '../api';
import { canEditRecords, canManageSchema } from '../store';
const props = defineProps({ table: Object, record: Object, dirty: Boolean });
const emit = defineEmits(['changed']);
const comment = ref(''), busy = ref(false), error = ref('');
const state = computed(() => props.record.approval?.state || 'draft');
const names = { draft: '草稿', pending: '待審', approved: '已核准', rejected: '已退回' };
async function transition(action) {
  busy.value = true; error.value = '';
  try {
    await api(`/api/tables/${props.table.id}/records/${props.record.id}/approval`, { method: 'POST', body: { action, expectedVersion: props.record.version, comment: comment.value || null } });
    emit('changed', await api(`/api/tables/${props.table.id}/records/${props.record.id}`));
    comment.value = '';
  } catch (caught) { error.value = caught.message; }
  finally { busy.value = false; }
}
</script>
<template>
  <section class="wide border rounded p-3 approval-panel">
    <h3 class="h6">簽核：{{ names[state] }}</h3>
    <p class="small text-secondary">提交目前已儲存的版本。草稿／退回可修改；待審／核准鎖定資料與連結到它的明細。管理者可審核（包含自己提交的資料）。</p>
    <p v-if="dirty" class="text-warning">欄位有未儲存變更，請先儲存再送審；明細草稿也請先存檔。</p>
    <p v-if="error" class="text-danger" role="alert">{{ error }}</p>
    <template v-if="canEditRecords() && state !== 'approved'">
      <textarea v-model="comment" class="form-control mb-2" aria-label="簽核意見" maxlength="2000" placeholder="意見（退回時必填）"></textarea>
      <button v-if="['draft','rejected'].includes(state)" type="button" class="btn btn-outline-primary" :disabled="busy || dirty" @click="transition('submit')">提交已儲存版本</button>
      <template v-if="state === 'pending' && canManageSchema()">
        <button type="button" class="btn btn-mint me-2" :disabled="busy" @click="transition('approve')">核准</button>
        <button type="button" class="btn btn-outline-danger" :disabled="busy || !comment.trim()" @click="transition('reject')">退回</button>
      </template>
    </template>
    <ol v-if="record.approval?.history?.length" class="small mt-2 mb-0"><li v-for="(entry,i) in record.approval.history" :key="i">{{ names[entry.state] }} · {{ entry.actor }} · {{ new Date(entry.at).toLocaleString() }} · {{ entry.comment || '無意見' }}</li></ol>
  </section>
</template>
