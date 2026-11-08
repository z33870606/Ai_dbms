<script setup>
import { ref } from 'vue';
import { api } from '../api';
import { detailTablePayload, draftRow } from '../fieldBatch';
import { store } from '../store';
import FieldDraftRows from './FieldDraftRows.vue';

const props = defineProps({ table: { type: Object, required: true } });
const emit = defineEmits(['created', 'close']);
const name = ref('');
const rows = ref([draftRow('')]);
const editor = ref(null);
const saving = ref(false);
const error = ref('');
const tried = ref(false);
const baseline = JSON.stringify({ name:name.value, rows:rows.value });
defineExpose({ hasDraft: () => baseline !== JSON.stringify({ name:name.value, rows:rows.value }) || !!editor.value?.hasDraft(), isBusy: () => saving.value });
const nameTaken = () => store.tables.some(item => item.name === name.value.trim());

async function submit() {
  tried.value = true;
  if (saving.value || !name.value.trim() || !rows.value.length || editor.value?.hasProblems()) return;
  saving.value = true; error.value = '';
  try {
    const created = await api('/api/tables', {
      method: 'POST',
      body: detailTablePayload({ name: name.value, parentTable: props.table, rows: rows.value }),
    });
    emit('created', created);
  } catch (caught) {
    error.value = caught.message;
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <form @submit.prevent="submit"><fieldset :disabled="saving">
    <p v-if="error" role="alert" class="alert alert-danger">{{ error }}</p>
    <p class="small text-secondary">每筆「{{ table.name }}」底下的多列資料，在它的表單裡直接填。</p>
    <label class="form-field">
      <span>子表格名稱 <b>*</b></span>
      <input v-model="name" class="form-control" required maxlength="200" placeholder="例如：訂單明細、聯絡人">
    </label>
    <small v-if="nameTaken()" class="text-warning">已有同名的資料表，建議換個名稱以免混淆。</small>
    <p class="small fw-semibold mt-3 mb-1">每一列要有哪些欄位</p>
    <FieldDraftRows ref="editor" :show-problems="tried" v-model="rows" />
    <div class="d-flex justify-content-end gap-2 mt-3">
      <button class="btn btn-link" type="button" @click="$emit('close')">取消</button>
      <button class="btn btn-mint" type="submit" :disabled="saving || !rows.length">建立子表格</button>
    </div>
  </fieldset></form>
</template>
