<script setup>
import { onMounted, ref } from 'vue';
import { api } from '../api';
import { canManageSchema, roleNames, showToast, store } from '../store';

const members = ref([]);
const role = ref('editor');
const inviteUrl = ref('');
const loading = ref(false);

async function load() {
  members.value = await api(`/api/workspaces/${store.currentWorkspaceId}/members`);
}

async function invite() {
  loading.value = true;
  try {
    const invitation = await api(`/api/workspaces/${store.currentWorkspaceId}/invitations`, {
      method: 'POST',
      body: { role: role.value },
    });
    inviteUrl.value = `${location.origin}/?invite=${invitation.token}`;
    showToast('邀請連結已產生');
  } catch (error) {
    showToast(error.message, 'error');
  } finally {
    loading.value = false;
  }
}

async function copyLink() {
  await navigator.clipboard.writeText(inviteUrl.value);
  showToast('已複製邀請連結');
}

function canChange(member) {
  return canManageSchema() && member.userId !== store.user?.id && member.role !== 'admin';
}

async function changeRole(member, nextRole) {
  try {
    await api(`/api/workspaces/${store.currentWorkspaceId}/members/${member.userId}`, {
      method: 'PUT',
      body: { role: nextRole },
    });
    showToast('角色已更新');
    await load();
  } catch (error) {
    showToast(error.message, 'error');
  }
}

onMounted(load);
</script>

<template>
  <div>
    <ul class="list-group mb-3">
      <li v-for="member in members" :key="member.userId" class="list-group-item d-flex justify-content-between align-items-center">
        <span>{{ member.displayName || '使用者' }}</span>
        <select
          v-if="canChange(member)"
          class="form-select form-select-sm w-auto"
          :value="member.role"
          :aria-label="`${member.displayName || '使用者'}的角色`"
          @change="changeRole(member, $event.target.value)">
          <option value="editor">可編輯</option>
          <option value="viewer">可檢視</option>
        </select>
        <span v-else class="small">{{ roleNames[member.role] || member.role }}</span>
      </li>
    </ul>
    <div v-if="canManageSchema()" class="mt-3">
      <p class="text-secondary small">按下後產生邀請連結，請交給對方。</p>
      <div class="d-flex gap-2 align-items-end">
        <label class="form-field flex-grow-1 mb-0">
          <span>邀請角色</span>
          <select v-model="role" class="form-select">
            <option value="editor">可編輯</option>
            <option value="viewer">可檢視</option>
          </select>
        </label>
        <button class="btn btn-mint" type="button" :disabled="loading" @click="invite">產生邀請連結</button>
      </div>
    </div>
    <div v-if="inviteUrl" class="input-group mt-3">
      <input class="form-control" :value="inviteUrl" readonly>
      <button class="btn btn-outline-secondary" type="button" @click="copyLink">複製</button>
    </div>
  </div>
</template>
