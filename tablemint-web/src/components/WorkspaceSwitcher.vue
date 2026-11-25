<script setup>
import { store, canManageSchema } from '../store';

// 「建立新工作區」放在下拉選單最後一項；選了就開建立視窗，選單回到目前工作區。
const emit = defineEmits(['change', 'create']);
const CREATE = '__create__';
function choose(event) {
  if (event.target.value === CREATE) {
    event.target.value = store.currentWorkspaceId;
    emit('create');
  } else emit('change', event.target.value);
}
</script>

<template>
  <div class="workspace-switcher">
    <label for="workspace-select">目前工作區</label>
    <select
      id="workspace-select"
      class="form-select form-select-sm"
      :value="store.currentWorkspaceId"
      @change="choose">
      <option v-for="workspace in store.workspaces" :key="workspace.id" :value="workspace.id">
        {{ workspace.name }}
      </option>
      <option v-if="canManageSchema()" :value="CREATE">＋ 建立新工作區</option>
    </select>
  </div>
</template>
