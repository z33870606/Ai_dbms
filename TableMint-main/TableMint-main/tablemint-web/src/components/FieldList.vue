<script setup>
import { ref, watch } from 'vue';
import { canManageSchema, fieldTypeNames, store } from '../store';

const props = defineProps({
  table: { type: Object, required: true },
  busy: { type: Boolean, default: false },
});
const emit = defineEmits(['rename', 'remove', 'reorder']);

const ordered = ref([]);
const draggingId = ref('');

watch(
  () => props.table.fields,
  (fields) => { ordered.value = [...fields]; },
  { immediate: true },
);

function targetName(field) {
  return store.tables.find(table => table.id === field.linkedTableId)?.name || '未指定';
}

function typeLabel(field) {
  const name = fieldTypeNames[field.type] || field.type;
  if (field.type !== 'link') return name;
  return `${name} · ${targetName(field)}`;
}

function canReorder() {
  return canManageSchema() && ordered.value.length > 1 && !props.busy;
}

function sameOrder(ids) {
  return ids.length === ordered.value.length && ids.every((id, index) => ordered.value[index].id === id);
}

function applyOrder(ids) {
  if (sameOrder(ids)) return;
  const byId = Object.fromEntries(ordered.value.map(field => [field.id, field]));
  ordered.value = ids.map(id => byId[id]);
  emit('reorder', ids);
}

function move(index, delta) {
  const target = index + delta;
  if (!canReorder() || target < 0 || target >= ordered.value.length) return;
  const ids = ordered.value.map(field => field.id);
  [ids[index], ids[target]] = [ids[target], ids[index]];
  applyOrder(ids);
}

function onDragStart(event, field) {
  if (!canReorder()) {
    event.preventDefault();
    return;
  }
  draggingId.value = field.id;
  event.dataTransfer.effectAllowed = 'move';
  event.dataTransfer.setData('text/plain', field.id);
}

function onDragOver(event) {
  if (!draggingId.value) return;
  event.preventDefault();
  event.dataTransfer.dropEffect = 'move';
}

function onDrop(targetIndex) {
  if (!canReorder() || !draggingId.value) return;
  const from = ordered.value.findIndex(field => field.id === draggingId.value);
  draggingId.value = '';
  if (from < 0 || from === targetIndex) return;
  const ids = ordered.value.map(field => field.id);
  const [moved] = ids.splice(from, 1);
  ids.splice(targetIndex, 0, moved);
  applyOrder(ids);
}

function onDragEnd() {
  draggingId.value = '';
}
</script>

<template>
  <div class="panel-card field-list" :class="{ 'can-edit': canManageSchema() }">
    <div v-if="!ordered.length" class="empty-state">
      <h3>尚未設定欄位</h3>
      <p>新增欄位後，就可以開始填資料。</p>
    </div>
    <template v-else>
      <div class="field-head" aria-hidden="true">
        <span></span>
        <span>顯示名稱</span>
        <span>型態</span>
        <span>必填</span>
        <span v-if="canManageSchema()"></span>
      </div>
      <div
        v-for="(field, index) in ordered"
        :key="field.id"
        class="field-item"
        :class="{ 'is-dragging': draggingId === field.id }"
        @dragover="onDragOver"
        @drop.prevent="onDrop(index)">
        <div class="field-index">
          <span
            v-if="canManageSchema()"
            class="field-handle"
            role="button"
            :draggable="canReorder()"
            :aria-disabled="(!canReorder()).toString()"
            :aria-label="`拖曳以移動「${field.label}」`"
            @dragstart="onDragStart($event, field)"
            @dragend="onDragEnd">
            ⋮⋮
          </span>
          <span class="field-position">{{ index + 1 }}</span>
        </div>
        <b class="field-name">{{ field.label }}</b>
        <div class="field-meta">
          <span class="field-type">{{ typeLabel(field) }}</span>
          <span class="field-flag" :class="field.required ? 'is-required' : 'is-optional'">
            {{ field.required ? '必填' : '選填' }}
          </span>
        </div>
        <div v-if="canManageSchema()" class="field-toolbar">
          <div class="field-move">
            <button
              class="btn btn-outline-secondary btn-sm"
              type="button"
              :disabled="!canReorder() || index === 0"
              :aria-label="`上移「${field.label}」`"
              @click="move(index, -1)">
              ↑
            </button>
            <button
              class="btn btn-outline-secondary btn-sm"
              type="button"
              :disabled="!canReorder() || index === ordered.length - 1"
              :aria-label="`下移「${field.label}」`"
              @click="move(index, 1)">
              ↓
            </button>
          </div>
          <div class="field-actions">
            <button class="btn btn-outline-secondary btn-sm" type="button" @click="$emit('rename', field)">
              改名稱
            </button>
            <button class="btn btn-outline-danger btn-sm" type="button" @click="$emit('remove', field)">
              刪除
            </button>
          </div>
        </div>
      </div>
    </template>
  </div>
</template>
