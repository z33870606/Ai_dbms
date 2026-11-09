<script setup>
import { computed, nextTick, ref, watch } from 'vue';
import { api } from '../api';
import { canEditRecords, canManageSchema, showToast, store } from '../store';
const props = defineProps({ table: Object, record: Object, dirty: Boolean });
const emit = defineEmits(['changed']);
// 簽核是詳情頁首的一行：狀態＋按鈕。意見只在核准或退回時才出現；歷程在下方「修改紀錄」。
const comment = ref(''), busy = ref(false), error = ref(''), refreshRequired = ref(false), deciding = ref(''), commentBox = ref(null);
const state = computed(() => props.record.approval?.state || 'draft');
const names = { draft: '草稿', pending: '待審', approved: '已核准', rejected: '已退回' };
const done = { submit: '已送審', approve: '已核准', reject: '已退回', withdraw: '已撤回', reopen: '已重新開啟' };
const decisionLabels = {
  approve: { label: '核准意見', placeholder: '意見（可不填）', confirm: '確認核准' },
  reject: { label: '退回原因', placeholder: '退回原因（必填）', confirm: '確認退回' },
  reopen: { label: '重新開啟原因', placeholder: '原因（可不填）', confirm: '確認重新開啟' },
};
const lastComment = computed(() => state.value === 'rejected' ? props.record.approval?.history?.at(-1)?.comment : '');
const blocked = computed(() => busy.value || props.dirty || refreshRequired.value);
// 撤回：送審的人自己或管理者（後端同規則）。本機免登入時送審者是 local-demo-admin。
const me = computed(() => store.user?.id || 'local-demo-admin');
const canWithdraw = computed(() => canEditRecords() && (canManageSchema() || props.record.approval?.history?.findLast(e => e.state === 'pending')?.actor === me.value));
// 狀態已被別人改掉時，這次的核准／退回／重新開啟不再適用。
watch(state, () => cancelDecision());
async function decide(action) {
  deciding.value = action; error.value = '';
  await nextTick(); commentBox.value?.focus();
}
function cancelDecision() { deciding.value = ''; comment.value = ''; error.value = ''; }
async function transition(action) {
  if (blocked.value) return;
  if (action === 'reject' && !comment.value.trim()) { error.value = '請填寫退回原因。'; return; }
  busy.value = true; error.value = '';
  let submitted = false;
  try {
    await api(`/api/tables/${props.table.id}/records/${props.record.id}/approval`, { method: 'POST', body: { action, expectedVersion: props.record.version, comment: comment.value.trim() || null } });
    submitted = true;
    emit('changed', await api(`/api/tables/${props.table.id}/records/${props.record.id}`));
    comment.value = ''; deciding.value = '';
    showToast(done[action]);
  } catch (caught) {
    refreshRequired.value = submitted || caught.status === 409 || caught instanceof TypeError;
    error.value = submitted ? '已送出，但讀不到結果。請載入最新狀態。' : caught.status === 409 ? '這筆剛被別人改過，意見仍保留。' : caught.status === 403 ? '你沒有這個簽核權限。' : caught.message;
  }
  finally { busy.value = false; }
}
async function refresh() {
  if (busy.value) return;
  busy.value = true; error.value = '';
  try {
    emit('changed', await api(`/api/tables/${props.table.id}/records/${props.record.id}`));
    refreshRequired.value = false;
  } catch (caught) { error.value = caught.message; }
  finally { busy.value = false; }
}
defineExpose({ hasDraft: () => !!comment.value.trim(), isBusy: () => busy.value });
</script>
<template>
  <section class="wide approval-bar" aria-label="簽核">
    <div class="approval-line">
      <span class="approval-state" :data-state="state">{{ names[state] }}</span>
      <span v-if="['pending', 'approved'].includes(state)" class="small text-secondary">已鎖定，不能修改</span>
      <span v-if="lastComment" class="small">退回原因：{{ lastComment }}</span>
      <span class="approval-actions">
        <template v-if="canEditRecords() && ['draft','rejected'].includes(state)">
          <span v-if="dirty" class="small text-secondary">先儲存變更</span>
          <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="blocked" @click="transition('submit')">送審</button>
        </template>
        <button v-if="state === 'pending' && canWithdraw && !deciding" type="button" class="btn btn-sm btn-outline-secondary" :disabled="blocked" @click="transition('withdraw')">撤回</button>
        <template v-if="state === 'pending' && canManageSchema() && !deciding">
          <button type="button" class="btn btn-sm btn-mint" :disabled="blocked" @click="decide('approve')">核准</button>
          <button type="button" class="btn btn-sm btn-outline-danger" :disabled="blocked" @click="decide('reject')">退回</button>
        </template>
        <button v-if="state === 'approved' && canManageSchema() && !deciding" type="button" class="btn btn-sm btn-outline-secondary" :disabled="blocked" @click="decide('reopen')">重新開啟</button>
        <button v-if="refreshRequired" type="button" class="btn btn-sm btn-outline-secondary" :disabled="busy" @click="refresh">載入最新狀態</button>
      </span>
    </div>
    <div v-if="deciding" class="approval-decide">
      <textarea ref="commentBox" v-model="comment" :disabled="busy" class="form-control" rows="2" maxlength="2000"
        :aria-label="decisionLabels[deciding].label" :placeholder="decisionLabels[deciding].placeholder"></textarea>
      <div class="d-flex gap-2 mt-2">
        <button type="button" class="btn btn-sm" :class="deciding === 'reject' ? 'btn-danger' : 'btn-mint'" :disabled="blocked" @click="transition(deciding)">{{ decisionLabels[deciding].confirm }}</button>
        <button type="button" class="btn btn-sm btn-link" :disabled="busy" @click="cancelDecision">取消</button>
      </div>
    </div>
    <p v-if="error" class="text-danger small mb-0" role="alert">{{ error }}</p>
  </section>
</template>
