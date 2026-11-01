<script setup>
import { computed, onMounted, reactive, ref } from 'vue';
import { api } from '../api';
import { applyServerErrors, MAX_BATCH_ROWS, planToOperations } from '../grid';
import { fieldTypeNames, showToast } from '../store';
import ModalDialog from './ModalDialog.vue';

const props = defineProps({
  table: { type: Object, required: true },
  plan: { type: Object, required: true },
});
const emit = defineEmits(['close', 'applied', 'reload']);

const state = reactive(props.plan);
const checking = ref(false);
const applying = ref(false);
const conflict = ref(false);
const serverMessage = ref('');
const creates = computed(() => state.rows.filter(row => !row.record).length);
const updates = computed(() => state.rows.length - creates.value);
const blocked = computed(() => state.errorCount > 0 || (state.rowMessages?.length ?? 0) > 0 || state.tooManyRows || conflict.value);

function endpoint() {
  return `/api/tables/${props.table.id}/records/batch`;
}

function absorb(caught) {
  if (caught.body?.rows) applyServerErrors(state, caught.body.rows);
  if (caught.status === 409) {
    conflict.value = true;
    serverMessage.value = '有資料在你複製之後被其他人修改過。請重新載入列表，再貼上一次。';
  } else if (!caught.body?.rows) {
    serverMessage.value = caught.message;
  }
}

async function check() {
  if (state.errorCount > 0 || state.tooManyRows || !state.rows.length) return;
  checking.value = true;
  try {
    await api(endpoint(), { method: 'POST', body: { dryRun: true, operations: planToOperations(state) } });
  } catch (caught) {
    absorb(caught);
  } finally {
    checking.value = false;
  }
}

async function apply() {
  applying.value = true;
  try {
    const result = await api(endpoint(), { method: 'POST', body: { operations: planToOperations(state) } });
    showToast(`已貼上：新增 ${result.created} 筆、更新 ${result.updated} 筆`);
    emit('applied', result);
  } catch (caught) {
    absorb(caught);
  } finally {
    applying.value = false;
  }
}

function rowMessages(offset) {
  return (state.rowMessages || []).filter(item => item.offset === offset).map(item => item.message);
}

function shown(cell) {
  if (cell.error) return cell.raw || '（空白）';
  if (cell.value == null) return '（清空）';
  if (cell.field.type === 'singleSelect') {
    return cell.field.options.find(option => option.value === cell.value)?.label ?? cell.value;
  }
  return String(cell.value);
}

onMounted(check);
</script>

<template>
  <ModalDialog title="貼上預覽" kicker="確認後才會寫入" size="xl" @close="emit('close')">
    <p class="field-hint">
      將更新 {{ updates }} 筆、新增 {{ creates }} 筆。整批會一起成功或一起失敗，不會只寫進一半。
    </p>
    <div v-if="state.tooManyRows" class="alert alert-warning py-2">一次最多貼上 {{ MAX_BATCH_ROWS }} 列，請分批貼上。</div>
    <div v-if="state.droppedColumns" class="alert alert-warning py-2">右側超出 {{ state.droppedColumns }} 欄，沒有對應的欄位，已略過。</div>
    <div v-if="state.errorCount" class="alert alert-danger py-2">有 {{ state.errorCount }} 格需要修正，請回試算表改好後重新貼上。</div>
    <div v-if="serverMessage" class="alert alert-danger py-2 d-flex align-items-center justify-content-between gap-2">
      <span>{{ serverMessage }}</span>
      <button v-if="conflict" class="btn btn-sm btn-outline-danger" type="button" @click="emit('reload')">重新載入列表</button>
    </div>
    <div class="paste-grid">
      <table>
        <thead>
          <tr>
            <th>列</th>
            <th v-for="field in state.columns" :key="field.id">
              {{ field.label }}
              <small>{{ fieldTypeNames[field.type] || field.type }}</small>
            </th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="row in state.rows" :key="row.offset">
            <th>
              {{ row.record ? '更新' : '新增' }}
              <small v-for="message in rowMessages(row.offset)" :key="message" class="paste-row-error">{{ message }}</small>
            </th>
            <td v-for="cell in row.cells" :key="cell.field.id" :class="{ 'has-error': cell.error }">
              <span>{{ shown(cell) }}</span>
              <small v-if="cell.error">{{ cell.error }}</small>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
    <template #footer>
      <button class="btn btn-outline-secondary" type="button" @click="emit('close')">取消</button>
      <button class="btn btn-mint" type="button" :disabled="blocked || checking || applying" @click="apply">
        {{ checking ? '檢查中…' : applying ? '寫入中…' : '確認貼上' }}
      </button>
    </template>
  </ModalDialog>
</template>
