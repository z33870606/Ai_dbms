<script setup>
import { computed, ref, watch } from 'vue';
import { canManageSchema, store } from '../store';
import { downloadWorkbook } from '../api';
// 首頁就是資料表清單；匯出整個工作區放在工具列，單張表的匯出在資料表的「更多」選單。
const exporting = ref(false), exportError = ref('');
watch(() => store.currentWorkspaceId, () => { exportError.value = ''; });
const tooMany = computed(() => store.tables.length > 20);
async function exportAll() {
  exporting.value = true; exportError.value = '';
  try { await downloadWorkbook(store.tables.map(table => table.id), store.workspaces?.find?.(item => item.id === store.currentWorkspaceId)?.name || 'TableMint'); }
  catch (caught) { exportError.value = caught.message; }
  finally { exporting.value = false; }
}
const emit = defineEmits(['create', 'open']);
const search = ref('');
const tables = computed(() => store.tables.filter(table => table.name.toLocaleLowerCase().includes(search.value.trim().toLocaleLowerCase())));
</script>
<template>
  <section class="home">
    <header class="home-toolbar">
      <h2 class="h4 mb-0">資料表</h2>
      <input v-model="search" type="search" class="form-control" aria-label="尋找資料表" placeholder="尋找資料表">
      <button v-if="store.tables.length" type="button" class="btn btn-outline-secondary" :disabled="exporting || tooMany"
        :title="tooMany ? '一次最多 20 張，請從各資料表的「更多」匯出' : undefined" @click="exportAll">{{ exporting ? '匯出中…' : '全部匯出 Excel' }}</button>
      <button v-if="canManageSchema()" type="button" class="btn btn-mint" @click="emit('create')">建立與範本</button>
    </header>
    <p v-if="exportError" role="alert" class="text-danger">{{ exportError }}</p>
    <section class="home-panel" aria-label="工作區資料表">
      <button v-for="table in tables" :key="table.id" class="home-row" type="button" @click="emit('open', table.id)">
        <span>{{ table.name }}</span><small>{{ table.fields?.length || 0 }} 個欄位</small><span class="home-chevron" aria-hidden="true">›</span>
      </button>
      <p v-if="!store.tables.length" class="home-empty">這個工作區還沒有資料表。<template v-if="!canManageSchema()">請聯絡管理者建立。</template></p>
      <p v-else-if="!tables.length" class="home-empty">沒有符合名稱的資料表。</p>
    </section>
  </section>
</template>
