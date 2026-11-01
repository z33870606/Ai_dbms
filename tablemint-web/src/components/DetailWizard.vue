<script setup>
import { ref } from 'vue';
import { api } from '../api';
import { detailTablePayload, draftRow } from '../fieldBatch';
import { showToast, store } from '../store';
import FieldDraftRows from './FieldDraftRows.vue';

const props = defineProps({ table: { type: Object, required: true } });
const emit = defineEmits(['created', 'close']);
const name = ref(`${props.table.name}明細`);
const rows = ref([draftRow('項目'), { ...draftRow('數量'), type: 'number' }]);
const editor = ref(null);
const saving = ref(false);
const nameTaken = () => store.tables.some(item => item.name === name.value.trim());

async function submit() {
  if (saving.value || !name.value.trim() || !rows.value.length || editor.value?.hasProblems()) return;
  saving.value = true;
  try {
    const created = await api('/api/tables', {
      method: 'POST',
      body: detailTablePayload({ name: name.value, parentTable: props.table, rows: rows.value }),
    });
    emit('created', created);
  } catch (error) {
    showToast(error.message, 'error');
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <form @submit.prevent="submit">
    <p class="text-secondary small">
      明細表適合「一筆{{ table.name }}底下有很多列」的情況。建立後，打開任何一筆「{{ table.name }}」的詳細資料，
      下方就能直接新增、修改、刪除明細列；明細表會自動記住屬於哪一筆，不需要另外填。
    </p>
    <label class="form-field">
      <span>明細表名稱 <b>*</b></span>
      <input v-model="name" class="form-control" required maxlength="200">
    </label>
    <small v-if="nameTaken()" class="text-warning">已有同名的資料表，建議換個名稱以免混淆。</small>
    <p class="small fw-semibold mt-3 mb-1">每一列明細要有哪些欄位</p>
    <FieldDraftRows ref="editor" v-model="rows" />
    <div class="d-flex justify-content-end gap-2 mt-3">
      <button class="btn btn-link" type="button" @click="$emit('close')">取消</button>
      <button class="btn btn-mint" type="submit" :disabled="saving || !rows.length">建立明細表</button>
    </div>
  </form>
</template>
