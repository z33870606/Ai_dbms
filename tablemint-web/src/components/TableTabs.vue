<script setup>
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue';
import { dataDirectory } from '../dataArea';
import AppIcon from './AppIcon.vue';

// 「資料」與「流程」左邊的樹狀目錄（2026-11-29 取代上方的資料表分頁）：明細表縮排在主表底下，
// 被兩張以上的表參照的表歸進「基本資料」，分組由連結自動判斷；目前這張表底下是它的檢視（ViewPanel 傳送到 #views-side）。
// 目前這張表的 ▾ 是資料表的選單（改名稱、匯入匯出、回收區、規則與簽核、刪除）。窄螢幕改成下拉選單。
const props = defineProps({
  tables: { type: Array, required: true },
  selectedId: { type: String, default: '' },
  canManage: Boolean,
  canEdit: Boolean,
  relations: Boolean, // 正在看關聯圖
  showRelations: { type: Boolean, default: true },
  mode: { type: String, default: 'data' }, // data：表格；flow：規則與簽核
});
const emit = defineEmits(['select', 'create', 'relations', 'rename', 'import', 'export', 'recycle', 'flow', 'data', 'delete']);
const groups = computed(() => dataDirectory(props.tables));
const menuOpen = ref(false), renaming = ref(false), draft = ref(''), input = ref(null);
const selectedName = computed(() => props.tables.find(t => t.id === props.selectedId)?.name || '');

function close(event) { if (!event.target.closest?.('.data-tree-menu, .data-tree-caret')) menuOpen.value = false; }
watch(menuOpen, open => { if (open) window.addEventListener('mousedown', close); else window.removeEventListener('mousedown', close); });
onBeforeUnmount(() => window.removeEventListener('mousedown', close));
watch(() => props.selectedId, () => { menuOpen.value = false; renaming.value = false; });

function choose(action) { menuOpen.value = false; emit(action); }
async function startRename() {
  menuOpen.value = false;
  draft.value = selectedName.value;
  renaming.value = true;
  await nextTick(); (Array.isArray(input.value) ? input.value[0] : input.value)?.select();
}
function finishRename() {
  if (!renaming.value) return;
  renaming.value = false;
  const name = draft.value.trim();
  if (name && name !== selectedName.value) emit('rename', name);
}
</script>

<template>
  <nav class="data-tree" aria-label="資料表">
    <!-- 窄螢幕：下拉選單（分組照樹狀目錄）。 -->
    <label class="data-tree-select">
      <span class="visually-hidden">資料表</span>
      <select class="form-select" :value="relations ? '' : selectedId" @change="$event.target.value && $emit('select', $event.target.value)">
        <option v-if="relations" value="">關聯圖</option>
        <optgroup v-for="group in groups" :key="group.key" :label="group.label || '資料表'">
          <option v-for="{ table, depth } in group.rows" :key="table.id" :value="table.id">{{ depth ? '└ ' : '' }}{{ table.name }}</option>
        </optgroup>
      </select>
    </label>

    <div class="data-tree-body">
      <section v-for="group in groups" :key="group.key" class="data-tree-group" :aria-label="group.label || '資料表'">
        <h2 v-if="group.label" class="data-tree-group-title">{{ group.label }}</h2>
        <ul>
          <li v-for="{ table, depth } in group.rows" :key="table.id" :class="{ active: table.id === selectedId && !relations }" :style="{ '--depth': depth }">
            <form v-if="renaming && table.id === selectedId" class="data-tree-item" @submit.prevent="finishRename">
              <input ref="input" v-model="draft" class="form-control form-control-sm" maxlength="200" aria-label="資料表名稱" @blur="finishRename" @keydown.esc="renaming = false">
            </form>
            <div v-else class="data-tree-item">
              <a :href="`#${mode === 'flow' ? 'flow' : 'table'}-${table.id}`" :aria-current="table.id === selectedId && !relations ? 'page' : undefined"
                @click.prevent="$emit('select', table.id)"><span v-if="depth" class="data-tree-branch" aria-hidden="true">└</span>{{ table.name }}</a>
              <button v-if="table.id === selectedId && !relations" type="button" class="data-tree-caret" aria-haspopup="menu" :aria-expanded="String(menuOpen)"
                :aria-label="`「${table.name}」資料表選單`" @click="menuOpen = !menuOpen"><AppIcon name="chevron-down" :size="14" /></button>
            </div>
            <div v-if="menuOpen && table.id === selectedId" class="data-tree-menu" role="menu" @keydown.esc="menuOpen = false">
              <button v-if="canManage" type="button" role="menuitem" @click="startRename">改名稱</button>
              <button v-if="mode === 'flow'" type="button" role="menuitem" @click="choose('data')">回到表格</button>
              <template v-else>
                <button v-if="canEdit" type="button" role="menuitem" @click="choose('import')">匯入資料…</button>
                <button type="button" role="menuitem" @click="choose('export')">匯出 Excel</button>
                <button v-if="canEdit" type="button" role="menuitem" @click="choose('recycle')">回收區（還原刪除的資料）</button>
                <button v-if="canManage" type="button" role="menuitem" @click="choose('flow')">規則與簽核</button>
              </template>
              <button v-if="canManage" type="button" role="menuitem" class="danger" @click="choose('delete')">刪除資料表</button>
            </div>
            <!-- 這張表的檢視（ViewPanel 傳送進來）。 -->
            <div v-if="table.id === selectedId && !relations && mode !== 'flow'" id="views-side" class="data-tree-views"></div>
          </li>
        </ul>
      </section>
      <p v-if="!tables.length" class="data-tree-empty">還沒有資料表</p>
    </div>

    <div class="data-tree-actions">
      <button v-if="canManage" type="button" class="data-tree-add" title="新增資料表（空白、範本或匯入 Excel）" @click="$emit('create')">
        <AppIcon name="plus" :size="14" /> 新增資料表</button>
      <button v-if="showRelations" type="button" class="data-tree-add" :class="{ active: relations }" :aria-current="relations ? 'page' : undefined" @click="$emit('relations')">
        <AppIcon name="graph" :size="14" /> 關聯圖</button>
    </div>
  </nav>
</template>
