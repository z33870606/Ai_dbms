<script setup>
import { store, canManageSchema } from '../store';

defineEmits(['change', 'create', 'members']);
</script>

<template>
  <div class="workspace-switcher">
    <label for="workspace-select">目前工作區</label>
    <select
      id="workspace-select"
      class="form-select form-select-sm"
      :value="store.currentWorkspaceId"
      @change="$emit('change', $event.target.value)">
      <option v-for="workspace in store.workspaces" :key="workspace.id" :value="workspace.id">
        {{ workspace.name }}
      </option>
    </select>
    <div class="workspace-actions">
      <button class="workspace-action" type="button" @click="$emit('members')">成員與職務</button>
      <button
        v-if="canManageSchema() || !store.authEnabled"
        class="workspace-action"
        type="button"
        @click="$emit('create')">建立新工作區</button>
    </div>
  </div>
</template>
