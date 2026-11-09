<script setup>
import { computed } from 'vue';
import { tableTree } from '../tableRelations';

const props = defineProps({
  tables: { type: Array, required: true },
  selectedId: { type: String, default: null },
});
defineEmits(['select']);
// 子表格排在上層正下方並縮排，一眼看出誰是誰的子表格。
const rows = computed(() => tableTree(props.tables));
</script>

<template>
  <nav class="table-list" aria-label="資料表清單">
    <a
      v-for="{ table, depth } in rows"
      :key="table.id"
      class="table-link"
      :class="{ active: table.id === selectedId, 'is-child': depth > 0 }"
      :style="depth ? { '--depth': depth } : undefined"
      :href="'#table-' + table.id"
      @click.prevent="$emit('select', table.id)">{{ table.name }}</a>
    <div v-if="!tables.length" class="text-secondary small px-2 py-2">尚未建立資料表</div>
  </nav>
</template>
