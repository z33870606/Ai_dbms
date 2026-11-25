<script setup>
import { computed } from 'vue';
import { store, canManageSchema } from '../store';

// 下拉選單最後幾項是動作：建立新工作區、刪除這個工作區（管理者、非個人工作區）、已刪除的工作區（有才顯示）。
// 選了動作就通知外層，選單回到目前工作區。
const emit = defineEmits(['change', 'create', 'delete', 'deleted']);
const ACTIONS = { __create__: 'create', __delete__: 'delete', __deleted__: 'deleted' };
const current = computed(() => store.workspaces.find(workspace => workspace.id === store.currentWorkspaceId));
const canDelete = computed(() => canManageSchema() && current.value && !current.value.isPersonal);
function choose(event) {
  const action = ACTIONS[event.target.value];
  if (action) {
    event.target.value = store.currentWorkspaceId;
    emit(action);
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
      <option v-if="canManageSchema()" value="__create__">＋ 建立新工作區</option>
      <option v-if="canDelete" value="__delete__">刪除這個工作區</option>
      <option v-if="store.deletedWorkspaces.length && !store.previewRoleId" value="__deleted__">已刪除的工作區（{{ store.deletedWorkspaces.length }}）</option>
    </select>
  </div>
</template>
