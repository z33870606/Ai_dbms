<script setup>
import { computed, ref } from 'vue';
import { apiUpload } from '../api';
import { loadTables } from '../store';
import ImportRelations from './ImportRelations.vue';
import ImportForm from './ImportForm.vue';

const emit = defineEmits(['close', 'imported']);
const items = ref([]), active = ref(0), busy = ref(false), error = ref(''), editors = ref([]);
const relations = ref(null);
const importing = ref(false);
const pendingCount = computed(() => items.value.filter(item => item.selected && !item.table).length);
const failedCount = computed(() => items.value.filter(item => item.failure && !item.table).length);
const importedTables = computed(() => items.value.filter(item => item.table).map(item => item.table));
const working = computed(() => busy.value || relations.value?.isBusy() || editors.value.some(editor => editor?.isBusy()));
defineExpose({ hasDraft: () => items.value.some(item => !item.table) || !!relations.value?.hasDraft(), isBusy: () => working.value });
async function choose(event) {
  const files = [...event.target.files];
  event.target.value = '';
  if (!files.length) return;
  if (files.length > 10) { error.value = '每次最多選擇 10 個檔案。'; return; }
  busy.value = true;
  error.value = '';
  for (const file of files) {
    try {
      const previews = await apiUpload('/api/imports/preview', file);
      items.value.push(...previews.map(preview => ({ source: file.name, preview, table: null, selected: true, failure: '' })));
    } catch (caught) {
      error.value += `${file.name}：${caught.message} `;
    }
  }
  busy.value = false;
}
async function importSelected() {
  if (working.value) return;
  busy.value = true;
  importing.value = true;
  let firstFailure = -1;
  try {
    for (let index = 0; index < items.value.length; index++) {
      if (items.value[index].selected && !items.value[index].table) {
        active.value = index;
        items.value[index].failure = '';
        const succeeded = await editors.value[index]?.submit();
        if (!succeeded && firstFailure < 0) firstFailure = index;
      }
    }
  } finally {
    if (firstFailure >= 0) active.value = firstFailure;
    importing.value = false;
    busy.value = false;
  }
}
async function saved(item, table) {
  item.table = table;
  item.failure = '';
  try { await loadTables(); }
  catch { error.value = '資料表已建立，清單更新失敗，請重新整理。'; }
}
</script>
<template>
  <p>每個工作表或 CSV 各建一張資料表，每表最多 2000 列、40 欄。要加到已有的表：打開那張表 →「更多」→ 匯入資料。</p>
  <label class="form-field">選擇 Excel／CSV 檔案
    <input type="file" multiple accept=".xlsx,.csv" :disabled="working" @change="choose">
  </label>
  <p v-if="busy" role="status">{{ importing ? '正在建立勾選的資料表…' : '讀取檔案中…' }}</p>
  <p v-if="error" role="alert" class="text-danger">{{ error }}</p>
  <p v-if="items.length" role="status">已建立 {{ importedTables.length }} 張，待建立 {{ pendingCount }} 張，失敗 {{ failedCount }} 張。成功項目不會重複建立。</p>
  <button type="button" class="btn btn-mint my-2" :disabled="working || !pendingCount" @click="importSelected">建立勾選的資料表／重試失敗項目</button>
  <nav aria-label="匯入工作表" class="d-flex flex-wrap gap-2 my-3">
    <button v-for="(item, index) in items" :key="index" type="button" class="btn btn-outline-secondary" :aria-pressed="active === index" :disabled="working" @click="active = index">
      {{ item.source }} ／ {{ item.preview.suggestedName }}{{ item.table ? ' ✓ 已建立' : item.failure ? ' — 建立失敗' : '' }}
    </button>
  </nav>
  <template v-for="(item, index) in items" :key="index">
    <div v-show="active === index">
      <label v-if="!item.table"><input v-model="item.selected" type="checkbox" :disabled="working"> 匯入此工作表</label>
      <p v-if="item.table" role="status">已建立「{{ item.table.name }}」。<button type="button" class="btn btn-link" @click="emit('imported', item.table)">開啟資料表</button></p>
      <fieldset v-else :disabled="working"><ImportForm :ref="el => { editors[index] = el; }" :preview="item.preview" @failed="item.failure = $event" @imported="saved(item, $event)" @close="emit('close')" /></fieldset>
    </div>
  </template>
  <ImportRelations ref="relations" :tables="importedTables" :blocked="busy || editors.some(editor => editor?.isBusy())" />
</template>
