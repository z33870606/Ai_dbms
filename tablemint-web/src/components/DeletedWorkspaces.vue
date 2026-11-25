<script setup>
import { ref } from 'vue';
import { api } from '../api';
import { store, showToast } from '../store';

// 已刪除的工作區：還原，或輸入名稱後永久刪除。清單只有自己是管理者的。
const emit = defineEmits(['changed']);
const purging = ref('');
const typed = ref('');
const busy = ref(false);

const deletedOn = item => new Date(item.deletedAt).toLocaleDateString('zh-TW');

function startPurge(item) { purging.value = item.id; typed.value = ''; }

async function run(action, item) {
  busy.value = true;
  try {
    if (action === 'restore') {
      await api(`/api/workspaces/${item.id}/restore`, { method: 'POST' });
      showToast(`已還原「${item.name}」`);
    } else {
      await api(`/api/workspaces/${item.id}/purge`, { method: 'POST', body: { name: typed.value } });
      showToast(`已永久刪除「${item.name}」`);
    }
    purging.value = '';
    emit('changed');
  } catch (error) {
    showToast(error.message, 'error');
  } finally {
    busy.value = false;
  }
}
</script>

<template>
  <p v-if="!store.deletedWorkspaces.length" class="text-secondary mb-0">沒有已刪除的工作區</p>
  <ul v-else class="list-unstyled mb-0 deleted-workspaces">
    <li v-for="item in store.deletedWorkspaces" :key="item.id" class="py-2 border-bottom">
      <div class="d-flex align-items-center gap-2">
        <div class="flex-grow-1">
          <div class="fw-semibold">{{ item.name }}</div>
          <small class="text-secondary">{{ deletedOn(item) }} 刪除</small>
        </div>
        <button class="btn btn-sm btn-outline-secondary" type="button" :disabled="busy" @click="run('restore', item)">還原</button>
        <button class="btn btn-sm btn-outline-danger" type="button" :disabled="busy" @click="startPurge(item)">永久刪除</button>
      </div>
      <form v-if="purging === item.id" class="mt-2" @submit.prevent="typed.trim() === item.name && run('purge', item)">
        <label class="form-field">
          <span>資料會全部清掉，無法復原。輸入「{{ item.name }}」確認</span>
          <input v-model="typed" class="form-control form-control-sm" autocomplete="off" :aria-label="`輸入 ${item.name} 確認`">
        </label>
        <div class="d-flex justify-content-end gap-2 mt-2">
          <button class="btn btn-sm btn-link" type="button" @click="purging = ''">取消</button>
          <button class="btn btn-sm btn-danger" type="submit" :disabled="busy || typed.trim() !== item.name">永久刪除</button>
        </div>
      </form>
    </li>
  </ul>
</template>
