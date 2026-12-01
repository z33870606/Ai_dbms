<script setup>
import { computed, onMounted, ref } from 'vue';
import { api } from '../api';
import { canManageSchema, confirmAction, loadJobRoles, roleNames, showToast, store } from '../store';

// 成員與職務：管理者可改任何其他成員的角色、移除成員、產生／作廢邀請連結。
// 最後一位管理者與個人工作區的擁有者由後端擋下（409），這裡只顯示原因。
// 職務（倉管、出貨……）決定看得到哪些頁面，和權限等級分開；一個成員可以有多個職務。
const roleHints = { admin: '可改結構與成員', editor: '可新增、修改資料', viewer: '只能看' };
const roles = ['admin', 'editor', 'viewer'];
const members = ref([]), invitations = ref([]);
const loading = ref(true), loadError = ref(''), busy = ref(false), message = ref('');
const role = ref('editor');
const newRoleName = ref('');
const jobRoleName = id => store.jobRoles.find(item => item.id === id)?.name;
const invite = ref(null); // { url, role, expiresAt, note, jobRoleIds }
// 邀請時一起寫備註名稱（例如「小陳」）與職務，加入後直接看得到自己的頁面（2026-12-01）。
const inviteNote = ref(''), inviteJobs = ref([]);
const toggleInviteJob = id => { inviteJobs.value = inviteJobs.value.includes(id) ? inviteJobs.value.filter(item => item !== id) : [...inviteJobs.value, id]; };
const inviteText = item => [roleNames[item.role], ...(item.jobRoleIds || []).map(jobRoleName).filter(Boolean)].join('・');
const linkOf = invitation => `${location.origin}/?invite=${invitation.token}`;
const isAdmin = computed(() => canManageSchema());
const me = computed(() => store.user?.id);
const dateText = value => new Date(value).toLocaleDateString('zh-TW', { month: 'numeric', day: 'numeric' });
// 每個職務看得到哪些頁面：只給這個職務（或含它）的頁面，加上沒限定職務的共用頁面。
const sharedPages = computed(() => store.pages.filter(page => !page.roleIds?.length).map(page => page.name));
const pagesOf = roleId => store.pages.filter(page => page.roleIds?.includes(roleId)).map(page => page.name);
const membersWith = roleId => members.value.filter(member => member.jobRoleIds?.includes(roleId)).length;

async function load() {
  loading.value = true; loadError.value = '';
  try {
    const base = `/api/workspaces/${store.currentWorkspaceId}`;
    const [list] = await Promise.all([api(`${base}/members`), loadJobRoles()]);
    members.value = list;
    invitations.value = isAdmin.value ? await api(`${base}/invitations`) : [];
  } catch (error) { loadError.value = error.message; }
  finally { loading.value = false; }
}

async function run(action) {
  if (busy.value) return;
  busy.value = true; message.value = '';
  try { await action(); }
  catch (error) { message.value = error.message; await load(); }
  finally { busy.value = false; }
}

function changeRole(member, next) {
  run(async () => {
    const name = member.displayName || '使用者';
    if (member.role === 'admin' && !await confirmAction(`把「${name}」改成${roleNames[next]}？`, '之後不能再改結構與成員。', '改角色')) { await load(); return; }
    await api(`/api/workspaces/${store.currentWorkspaceId}/members/${encodeURIComponent(member.userId)}`, { method: 'PUT', body: { role: next } });
    showToast(`「${name}」改為${roleNames[next]}`);
    await load();
  });
}

// 點職務切換有沒有；整組送出，後端驗證職務屬於這個工作區。
function toggleJobRole(member, roleId) {
  run(async () => {
    const current = member.jobRoleIds || [];
    const next = current.includes(roleId) ? current.filter(id => id !== roleId) : [...current, roleId];
    const saved = await api(`/api/workspaces/${store.currentWorkspaceId}/members/${encodeURIComponent(member.userId)}/job-roles`, { method: 'PUT', body: { jobRoleIds: next } });
    member.jobRoleIds = saved.jobRoleIds;
  });
}

function addJobRole() {
  const name = newRoleName.value.trim();
  if (!name) return;
  run(async () => {
    await api('/api/job-roles', { method: 'POST', body: { name, canOpenTables: false } });
    newRoleName.value = '';
    showToast(`已新增職務「${name}」`);
    await loadJobRoles();
  });
}

function updateJobRole(item, changes) {
  const name = (changes.name ?? item.name).trim();
  if (!name || (name === item.name && (changes.canOpenTables ?? item.canOpenTables) === item.canOpenTables)) { load(); return; }
  run(async () => {
    await api(`/api/job-roles/${item.id}`, { method: 'PUT', body: { name, canOpenTables: changes.canOpenTables ?? item.canOpenTables, expectedVersion: item.version } });
    await loadJobRoles();
  });
}

function removeJobRole(item) {
  run(async () => {
    if (!await confirmAction(`刪除職務「${item.name}」？`, '有這個職務的成員會一起拿掉。', '刪除')) return;
    try {
      await api(`/api/job-roles/${item.id}?expectedVersion=${item.version}`, { method: 'DELETE' });
    } catch (error) {
      if (error.body?.code === 'job_role_in_use') throw new Error(`頁面「${error.body.pages.join('、')}」只給這個職務看，請先改掉。`);
      throw error;
    }
    showToast(`已刪除職務「${item.name}」`);
    await load();
  });
}

function remove(member) {
  run(async () => {
    const name = member.displayName || '使用者';
    if (!await confirmAction(`移除「${name}」？`, '對方之後看不到這個工作區，要再邀請才能加入。', '移除')) return;
    await api(`/api/workspaces/${store.currentWorkspaceId}/members/${encodeURIComponent(member.userId)}`, { method: 'DELETE' });
    showToast(`已移除「${name}」`);
    await load();
  });
}

function createInvite() {
  run(async () => {
    const invitation = await api(`/api/workspaces/${store.currentWorkspaceId}/invitations`, { method: 'POST',
      body: { role: role.value, note: inviteNote.value.trim() || null, jobRoleIds: inviteJobs.value } });
    invite.value = { ...invitation, url: linkOf(invitation) };
    inviteNote.value = ''; inviteJobs.value = [];
    await load();
  });
}
// 重新產生：原來的連結作廢，用同樣的權限、備註與職務產生新的（例如對方說連結弄丟了）。
function renew(invitation) {
  run(async () => {
    const fresh = await api(`/api/workspaces/${store.currentWorkspaceId}/invitations/${invitation.id}/renew`, { method: 'POST' });
    invite.value = { ...fresh, url: linkOf(fresh) };
    showToast('已重新產生連結，舊的連結不能用了');
    await load();
  });
}

function revoke(invitation) {
  run(async () => {
    if (!await confirmAction('作廢這個邀請連結？', '已經拿到連結的人就不能用它加入。', '作廢')) return;
    await api(`/api/workspaces/${store.currentWorkspaceId}/invitations/${invitation.id}`, { method: 'DELETE' });
    showToast('邀請連結已作廢');
    if (invite.value && invitations.value.length) invite.value = null;
    await load();
  });
}

async function copyLink() {
  try { await navigator.clipboard.writeText(invite.value.url); showToast('已複製邀請連結'); }
  catch { message.value = '無法自動複製，請選取連結後自行複製。'; }
}

onMounted(load);
</script>

<template>
  <div class="members-panel members-area">
    <p v-if="!store.authEnabled && !store.user?.id" class="small text-secondary">本機展示沒有登入，所有人都是管理者。</p>
    <p v-if="loading" role="status">讀取成員中…</p>
    <div v-else-if="loadError" class="alert alert-danger" role="alert">
      {{ loadError }} <button type="button" class="btn btn-link" @click="load">重試</button>
    </div>
    <template v-else>
      <p v-if="message" class="text-danger" role="alert">{{ message }}</p>
      <div class="members-grid">
      <section class="members-card" aria-label="成員">
        <h2 class="members-card-title">成員 <small>{{ members.length }} 人</small></h2>
        <p class="members-card-hint">權限等級決定能改什麼；職務決定看得到哪些頁面。點職務切換。</p>
      <ul class="member-list">
        <li v-for="member in members" :key="member.userId">
          <span class="member-name">{{ member.displayName || '使用者' }}<template v-if="member.userId === me">（你）</template></span>
          <select v-if="isAdmin && member.userId !== me" class="form-select form-select-sm" :value="member.role" :disabled="busy"
            :aria-label="`${member.displayName || '使用者'}的角色`" @change="changeRole(member, $event.target.value)">
            <option v-for="item in roles" :key="item" :value="item">{{ roleNames[item] }}（{{ roleHints[item] }}）</option>
          </select>
          <span v-else class="small">{{ roleNames[member.role] || member.role }}</span>
          <div v-if="isAdmin && store.jobRoles.length" class="member-jobs" role="group" :aria-label="`${member.displayName || '使用者'}的職務`">
            <button v-for="item in store.jobRoles" :key="item.id" type="button" class="job-chip" :class="{ on: member.jobRoleIds?.includes(item.id) }"
              :aria-pressed="String(!!member.jobRoleIds?.includes(item.id))" :disabled="busy" @click="toggleJobRole(member, item.id)">{{ item.name }}</button>
          </div>
          <span v-else-if="member.jobRoleIds?.length" class="small text-secondary">{{ member.jobRoleIds.map(jobRoleName).filter(Boolean).join('、') }}</span>
          <button v-if="isAdmin && member.userId !== me" class="btn btn-sm btn-outline-danger" type="button" :disabled="busy"
            :aria-label="`移除「${member.displayName || '使用者'}」`" @click="remove(member)">移除</button>
        </li>
      </ul>
      </section>

      <section v-if="isAdmin" class="members-card" aria-label="職務">
        <h2 class="members-card-title">職務 <small>{{ store.jobRoles.length }} 個</small></h2>
        <ul v-if="store.jobRoles.length" class="role-cards">
          <li v-for="item in store.jobRoles" :key="item.id" class="role-card">
            <div class="role-card-head">
              <input class="form-control form-control-sm" :value="item.name" maxlength="50" :aria-label="`職務名稱：${item.name}`" :disabled="busy"
                @change="updateJobRole(item, { name: $event.target.value })" @keydown.enter.prevent="$event.target.blur()">
              <span class="role-card-count">{{ membersWith(item.id) }} 人</span>
              <button class="btn btn-sm btn-link text-danger" type="button" :disabled="busy" :aria-label="`刪除職務「${item.name}」`" @click="removeJobRole(item)">刪除</button>
            </div>
            <p class="role-card-pages"><b>看得到：</b>{{ [...pagesOf(item.id), ...sharedPages].join('、') || '還沒有頁面' }}</p>
            <label class="required-check"><input type="checkbox" :checked="item.canOpenTables" :disabled="busy" @change="updateJobRole(item, { canOpenTables: $event.target.checked })"> <span>也能開「資料」區的資料表</span></label>
          </li>
        </ul>
        <p v-else class="members-card-hint">還沒有職務。新增後，頁面可以設定「給哪些職務看」。</p>
        <form class="d-flex gap-2 mt-2" @submit.prevent="addJobRole">
          <input v-model="newRoleName" class="form-control w-auto" maxlength="50" placeholder="例如：倉管" aria-label="新職務名稱">
          <button class="btn btn-outline-secondary" type="submit" :disabled="busy || !newRoleName.trim()">新增職務</button>
        </form>
      </section>
      </div>

      <section v-if="isAdmin" class="members-card mt-3" aria-label="邀請">
        <h2 class="members-card-title">邀請新成員</h2>
        <div class="d-flex gap-2 align-items-center flex-wrap">
          <input v-model="inviteNote" class="form-control w-auto" maxlength="60" placeholder="備註名稱，例如：小陳" aria-label="備註名稱">
          <select v-model="role" class="form-select w-auto" aria-label="邀請的角色">
            <option v-for="item in roles" :key="item" :value="item">{{ roleNames[item] }}（{{ roleHints[item] }}）</option>
          </select>
          <div v-if="store.jobRoles.length" class="member-jobs" role="group" aria-label="加入後的職務">
            <button v-for="item in store.jobRoles" :key="item.id" type="button" class="job-chip" :class="{ on: inviteJobs.includes(item.id) }"
              :aria-pressed="String(inviteJobs.includes(item.id))" :disabled="busy" @click="toggleInviteJob(item.id)">{{ item.name }}</button>
          </div>
          <button class="btn btn-mint" type="button" :disabled="busy" @click="createInvite">產生邀請連結</button>
        </div>
        <div v-if="invite" class="mt-2">
          <p class="mb-1"><b>複製連結，貼到 LINE 給{{ invite.note || '他' }}</b>：打開就會加入，直接看到自己的頁面。</p>
          <div class="input-group">
            <input class="form-control" :value="invite.url" readonly aria-label="邀請連結">
            <button class="btn btn-outline-secondary" type="button" @click="copyLink">複製</button>
          </div>
          <small class="text-secondary">{{ inviteText(invite) }}，{{ dateText(invite.expiresAt) }} 前有效，用一次就失效。</small>
        </div>
        <ul v-if="invitations.length" class="member-list mt-2" aria-label="還沒接受的邀請">
          <li v-for="item in invitations" :key="item.id">
            <span class="member-name">{{ item.note || '（沒有備註）' }}<small>{{ dateText(item.createdAt) }} 產生，{{ dateText(item.expiresAt) }} 到期</small></span>
            <span class="small">{{ inviteText(item) }}</span>
            <button class="btn btn-sm btn-outline-secondary" type="button" :disabled="busy" @click="renew(item)">重新產生</button>
            <button class="btn btn-sm btn-outline-secondary" type="button" :disabled="busy" @click="revoke(item)">作廢</button>
          </li>
        </ul>
      </section>
    </template>
  </div>
</template>
