<script setup>
import { nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { store } from '../store';
import SidePanel from './SidePanel.vue';
import RecordDetailEntry from './RecordDetailEntry.vue';
const props = defineProps({ target: { type: Object, required: true } });
const emit = defineEmits(['close', 'changed']);
let sequence = 0;
const entries = ref([{ ...props.target, key: sequence++ }]);
const refs = new Map(), openers = new Map();
const pending = ref(''), message = ref(''), navigation = ref(null);
const current = () => refs.get(entries.value.at(-1).key);
const allDirty = () => [...refs.values()].some(entry => entry?.hasDraft());
const anyBusy = () => [...refs.values()].some(entry => entry?.isBusy());
let confirmationOpener;
watch(() => store.confirm, async confirmation => {
  if (confirmation) confirmationOpener = document.activeElement;
  await nextTick();
  if (confirmation) document.querySelector('.modal .btn-link')?.focus();
  else if (confirmationOpener?.isConnected) confirmationOpener.focus();
});
function confirmationKeys(event) {
  if (!store.confirm || event.isComposing) return;
  if (event.key === 'Escape') {
    event.preventDefault(); event.stopImmediatePropagation();
    store.confirm.resolve(false); store.confirm = null;
  } else if (event.key === 'Tab') {
    const buttons = [...document.querySelectorAll('.modal button')];
    const index = buttons.indexOf(document.activeElement);
    event.preventDefault();
    buttons[(index + (event.shiftKey ? -1 : 1) + buttons.length) % buttons.length]?.focus();
  }
}
async function openSource(target) {
  if (anyBusy()) { message.value = '儲存中，請稍候。'; return; }
  openers.set(entries.value.at(-1).key, document.activeElement);
  entries.value.push({ ...target, key: sequence++ });
  message.value = ''; pending.value = '';
  await nextTick(); navigation.value?.focus();
}
async function finish(action) {
  if (anyBusy()) { message.value = '儲存中，請稍候。'; return; }
  pending.value = ''; message.value = '';
  if (action === 'close') { emit('close'); return; }
  refs.delete(entries.value.pop().key);
  await nextTick();
  const opener = openers.get(entries.value.at(-1).key);
  if (opener?.isConnected) opener.focus(); else navigation.value?.focus();
}
async function request(action) {
  if (anyBusy()) { message.value = '儲存中，請稍候。'; return; }
  if (action === 'close' ? allDirty() : current()?.hasDraft()) {
    pending.value = action;
    await nextTick();
    navigation.value?.querySelector('.alert button')?.focus();
  }
  else finish(action);
}
function beforeUnload(event) {
  if (allDirty() || anyBusy()) { event.preventDefault(); event.returnValue = ''; }
}
onMounted(() => { window.addEventListener('beforeunload', beforeUnload); document.addEventListener('keydown', confirmationKeys, true); });
onBeforeUnmount(() => { window.removeEventListener('beforeunload', beforeUnload); document.removeEventListener('keydown', confirmationKeys, true); });
defineExpose({ hasDraft: allDirty, isBusy: anyBusy });
</script>

<template>
  <SidePanel title="資料詳情" wide :suspended="!!store.confirm" @close="request('close')">
    <div ref="navigation" class="record-detail-navigation" tabindex="-1">
      <button v-if="entries.length > 1" type="button" class="btn btn-sm btn-outline-secondary mb-3" @click="request('back')">← 返回 {{ entries.at(-2).title || '上一筆' }}</button>
      <p v-if="message" role="status">{{ message }}</p>
      <section v-if="pending" class="alert alert-warning" role="alert" aria-label="放棄未儲存內容">
        <p>還沒儲存，確定{{ pending === 'close' ? '關閉' : '返回' }}？</p>
        <button type="button" class="btn btn-outline-secondary me-2" @click="pending = ''">繼續編輯</button>
        <button type="button" class="btn btn-danger" @click="finish(pending)">不儲存，{{ pending === 'close' ? '關閉' : '返回' }}</button>
      </section>
    </div>
    <RecordDetailEntry v-for="(entry, index) in entries" v-show="index === entries.length - 1" :key="entry.key"
      :ref="element => element ? refs.set(entry.key, element) : refs.delete(entry.key)" :target="entry" @titled="entry.title = $event"
      @open-source="openSource" @close="request(entries.length > 1 ? 'back' : 'close')" @changed="emit('changed')" />
  </SidePanel>
</template>
