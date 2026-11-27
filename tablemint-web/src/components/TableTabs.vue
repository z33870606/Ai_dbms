<script setup>
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue';
import { tableTree } from '../tableRelations';
import AppIcon from './AppIcon.vue';

// 「資料」與「流程」上方的資料表分頁：一張表一個分頁，子表格排在上層後面。
// 目前這張表的 ▾ 是資料表的選單（改名稱、匯入匯出、回收區、規則與簽核、刪除），表的事都在這裡。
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
const rows = computed(() => tableTree(props.tables));
const menuOpen = ref(false), renaming = ref(false), draft = ref(''), input = ref(null), menuStyle = ref({});
// 分頁列可以橫向捲動，選單用 fixed 定位才不會被裁掉。
function toggleMenu(event) {
  if (menuOpen.value) { menuOpen.value = false; return; }
  const rect = event.currentTarget.closest('.table-tab').getBoundingClientRect();
  menuStyle.value = { top: `${rect.bottom + 4}px`, left: `${Math.max(8, rect.left)}px` };
  menuOpen.value = true;
}

function close(event) { if (!event.target.closest?.('.table-tab-menu, .table-tab.active')) menuOpen.value = false; }
watch(menuOpen, open => { if (open) window.addEventListener('mousedown', close); else window.removeEventListener('mousedown', close); });
onBeforeUnmount(() => window.removeEventListener('mousedown', close));
// 換表時把目前的分頁捲進畫面（表很多或在手機上時）。
const bar = ref(null);
watch(() => props.selectedId, async () => {
  menuOpen.value = false; renaming.value = false;
  await nextTick();
  bar.value?.querySelector('.table-tab.active')?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
}, { immediate: true });

function choose(action) { menuOpen.value = false; emit(action); }
async function startRename() {
  menuOpen.value = false;
  draft.value = props.tables.find(t => t.id === props.selectedId)?.name || '';
  renaming.value = true;
  await nextTick(); (Array.isArray(input.value) ? input.value[0] : input.value)?.select();
}
function finishRename() {
  if (!renaming.value) return;
  renaming.value = false;
  const name = draft.value.trim();
  if (name && name !== props.tables.find(t => t.id === props.selectedId)?.name) emit('rename', name);
}
</script>

<template>
  <div class="table-tabs" role="navigation" aria-label="資料表">
    <div ref="bar" class="table-tabs-scroll">
      <template v-for="{ table, depth } in rows" :key="table.id">
        <form v-if="renaming && table.id === selectedId" class="table-tab active" @submit.prevent="finishRename">
          <input ref="input" v-model="draft" class="table-tab-input" maxlength="200" aria-label="資料表名稱" @blur="finishRename" @keydown.esc="renaming = false">
        </form>
        <div v-else class="table-tab" :class="{ active: table.id === selectedId && !relations, child: depth > 0 }">
          <a :href="`#table-${table.id}`" :aria-current="table.id === selectedId && !relations ? 'page' : undefined"
            @click.prevent="$emit('select', table.id)"><span v-if="depth" class="table-tab-child" aria-hidden="true">└</span>{{ table.name }}</a>
          <button v-if="table.id === selectedId && !relations" type="button" class="table-tab-caret" aria-haspopup="menu" :aria-expanded="String(menuOpen)"
            :aria-label="`「${table.name}」資料表選單`" @click="toggleMenu"><AppIcon name="chevron-down" :size="14" /></button>
          <div v-if="menuOpen && table.id === selectedId" class="table-tab-menu" :style="menuStyle" role="menu" @keydown.esc="menuOpen = false">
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
        </div>
      </template>
      <span v-if="!tables.length" class="table-tabs-empty">還沒有資料表</span>
    </div>
    <button v-if="canManage" type="button" class="table-tabs-add" title="新增資料表（空白、範本或匯入 Excel）" @click="$emit('create')">
      <AppIcon name="plus" :size="14" /> 新增資料表</button>
    <button v-if="showRelations" type="button" class="table-tabs-graph" :class="{ active: relations }" :aria-current="relations ? 'page' : undefined" @click="$emit('relations')">
      <AppIcon name="graph" :size="14" /> 關聯圖</button>
  </div>
</template>
