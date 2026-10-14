<script setup>
defineProps({
  tables: { type: Array, required: true },
  selectedId: { type: String, default: null },
});
defineEmits(['select']);
</script>

<template>
  <nav class="table-list" aria-label="Table 清單">
    <a
      v-for="table in tables"
      :key="table.id"
      class="table-link"
      :class="{ active: table.id === selectedId }"
      :href="'#table-' + table.id"
      @click.prevent="$emit('select', table.id)">{{ table.name }}</a>
    <div v-if="!tables.length" class="text-secondary small px-2 py-2">尚未建立 Table</div>
  </nav>
</template>
