<script setup>
import { computed, ref, watch } from 'vue';
import { canManageSchema, store } from '../store';
import { downloadWorkbook } from '../api';
const selected = ref([]), exporting = ref(false), exportError = ref('');
watch(() => store.currentWorkspaceId, () => { selected.value = []; exportError.value = ''; });
async function exportTables() {
  exporting.value = true; exportError.value = '';
  try { await downloadWorkbook(selected.value); }
  catch (caught) { exportError.value = caught.message; }
  finally { exporting.value = false; }
}
const emit = defineEmits(['create', 'open', 'relations', 'dashboard']);
const search = ref('');
const tables = computed(() => store.tables.filter(table => table.name.toLocaleLowerCase().includes(search.value.trim().toLocaleLowerCase())));
</script>
<template>
  <section class="home">
    <header class="home-toolbar">
      <h2 class="h4 mb-0">資料表</h2>
      <input v-model="search" type="search" class="form-control" aria-label="尋找資料表" placeholder="尋找資料表">
      <button type="button" class="btn btn-outline-secondary" @click="emit('dashboard')">儀表板</button>
      <button type="button" class="btn btn-outline-secondary" @click="emit('relations')">關聯圖</button>
      <button v-if="canManageSchema()" type="button" class="btn btn-mint" @click="emit('create')">建立與範本</button>
    </header>
    <div class="d-flex align-items-center gap-2 my-2">
      <button class="btn btn-outline-secondary" :disabled="exporting || !selected.length || selected.length > 20" @click="exportTables">{{ exporting ? '匯出中…' : `匯出 Excel（${selected.length} 張）` }}</button>
      <span class="small text-secondary">最多 20 張、合計十萬筆完整資料；連結欄輸出記錄 ID。</span>
    </div>
    <p v-if="exportError" role="alert" class="text-danger">{{ exportError }}</p>
    <section class="home-panel" aria-label="工作區資料表">
      <div v-for="table in tables" :key="table.id" class="d-flex align-items-center gap-2">
      <input v-model="selected" :value="table.id" type="checkbox" :disabled="exporting" :aria-label="`選取 ${table.name} 匯出`">
      <button class="home-row" type="button" @click="emit('open', table.id)">
        <span>{{ table.name }}</span><small>{{ table.fields?.length || 0 }} 個欄位</small><span class="home-chevron" aria-hidden="true">›</span>
      </button>
      </div>
      <p v-if="!store.tables.length" class="home-empty">這個工作區還沒有資料表。<template v-if="!canManageSchema()">請聯絡管理者建立。</template></p>
      <p v-else-if="!tables.length" class="home-empty">沒有符合名稱的資料表。</p>
    </section>
  </section>
</template>
