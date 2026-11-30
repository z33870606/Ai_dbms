<script setup>
import { nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { confirmAction } from '../store';
import RecordDetailEntry from './RecordDetailEntry.vue';

// 單筆永遠只有一層（2026-11-29）：表單裡點連結，在同一欄換成那一筆，上方麵包屑可以點回去；不疊側欄。
// 資料區右欄（清單＋表單）與頁面、收件匣的「打開這筆」（整頁切換，backLabel＝回到哪裡）共用。
// 前面幾層保持掛著（看不到），回去時表單裡還沒存的內容還在；離開有未存內容的那一層先確認。
const props = defineProps({
  target: { type: Object, default: null }, // { tableId, recordId }（recordId 空＝新增）
  backLabel: { type: String, default: '' }, // 有值時最前面有「← 回到…」（頁面、收件匣）
  previous: { type: String, default: '' }, // 第一層的上一筆、下一筆（清單目前這頁的順序）
  next: { type: String, default: '' },
  listLabel: { type: String, default: '' }, // 窄螢幕資料區：「← 清單」
});
const emit = defineEmits(['back', 'move', 'changed', 'saved', 'cancel', 'titled']);
let sequence = 0;
const entries = ref([]);
const refs = new Map();
const pane = ref(null), message = ref('');
function reset(target) {
  refs.clear();
  entries.value = target ? [{ ...target, key: sequence++, title: '' }] : [];
}
watch(() => props.target, target => reset(target), { immediate: true });
const current = () => refs.get(entries.value.at(-1)?.key);
const anyBusy = () => [...refs.values()].some(entry => entry?.isBusy());
const draftAfter = index => entries.value.slice(index + 1).some(entry => refs.get(entry.key)?.hasDraft());

async function focusTop() { await nextTick(); pane.value?.querySelector('.record-pane-crumbs')?.focus(); }
function open(target) {
  if (anyBusy()) { message.value = '儲存中，請稍候。'; return; }
  message.value = '';
  entries.value.push({ ...target, key: sequence++, title: '' });
  focusTop();
}
// 點麵包屑回到某一層：後面幾層有沒存的內容先確認。
async function goTo(index) {
  if (index >= entries.value.length - 1) return;
  if (anyBusy()) { message.value = '儲存中，請稍候。'; return; }
  if (draftAfter(index) && !await confirmAction('還沒儲存，確定離開？', '這一層的修改會放棄。', '不儲存，離開')) return;
  for (const entry of entries.value.splice(index + 1)) refs.delete(entry.key);
  message.value = '';
  focusTop();
}
async function leave(action) {
  if (anyBusy()) { message.value = '儲存中，請稍候。'; return; }
  if (hasDraft() && !await confirmAction('還沒儲存，確定離開？', '修改會放棄。', '不儲存，離開')) return;
  emit(action.type, action.value);
}
function hasDraft() { return [...refs.values()].some(entry => entry?.hasDraft()); }
function onClose(index) {
  // 表單的「取消」：在第一層＝離開這筆（新增時回到清單），在後面幾層＝回上一層。
  if (index > 0) goTo(index - 1);
  else leave({ type: 'cancel' });
}
function beforeUnload(event) { if (hasDraft() || anyBusy()) { event.preventDefault(); event.returnValue = ''; } }
onMounted(() => window.addEventListener('beforeunload', beforeUnload));
onBeforeUnmount(() => window.removeEventListener('beforeunload', beforeUnload));
defineExpose({ hasDraft, isBusy: anyBusy, open, depth: () => entries.value.length });
</script>

<template>
  <section ref="pane" class="record-pane" aria-label="單筆資料">
    <header class="record-pane-head">
      <nav class="record-pane-crumbs" tabindex="-1" aria-label="目前位置">
        <button v-if="listLabel" type="button" class="btn btn-sm btn-outline-secondary record-pane-list" @click="leave({ type: 'back' })">← {{ listLabel }}</button>
        <button v-if="backLabel" type="button" class="btn btn-sm btn-outline-secondary" @click="leave({ type: 'back' })">← {{ backLabel }}</button>
        <ol>
          <li v-for="(entry, index) in entries" :key="entry.key">
            <button v-if="index < entries.length - 1" type="button" class="btn btn-link btn-sm p-0" @click="goTo(index)">{{ entry.title || '…' }}</button>
            <span v-else aria-current="page">{{ entry.title || '…' }}</span>
          </li>
        </ol>
      </nav>
      <div v-if="entries.length === 1 && (previous || next)" class="record-pane-step">
        <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!previous" aria-label="上一筆" @click="leave({ type: 'move', value: previous })">‹ 上一筆</button>
        <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!next" aria-label="下一筆" @click="leave({ type: 'move', value: next })">下一筆 ›</button>
      </div>
    </header>
    <p v-if="message" class="small text-secondary" role="status">{{ message }}</p>
    <div class="record-pane-body">
      <RecordDetailEntry v-for="(entry, index) in entries" v-show="index === entries.length - 1" :key="entry.key"
        :ref="element => element ? refs.set(entry.key, element) : refs.delete(entry.key)" :target="entry"
        @titled="entry.title = $event; index === 0 && emit('titled', $event)" @open-source="open" @close="onClose(index)"
        @changed="emit('changed')" @saved="index === 0 && emit('saved', $event)" />
    </div>
  </section>
</template>
