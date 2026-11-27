<script setup>
import { nextTick, onBeforeUnmount, onMounted, ref } from 'vue';

// 就近彈出的小視窗（篩選、排序、顯示欄位）：貼在工具列下方，不遮住整個畫面。
// 點外面或按 Esc 關閉；打開時焦點移到第一個可操作的元件，關閉時回到原本的按鈕。
const props = defineProps({ title: { type: String, required: true } });
const emit = defineEmits(['close']);
const panel = ref(null);
let opener = null;
function outside(event) {
  // 下拉選單、確認框等浮在外面的元件不算「點外面」。
  if (panel.value?.contains(event.target) || event.target.closest?.('.modal, .link-picker-menu, .toast')) return;
  emit('close');
}
function keydown(event) {
  if (event.key === 'Escape' && !event.isComposing) { event.stopPropagation(); emit('close'); }
}
onMounted(async () => {
  opener = document.activeElement;
  window.addEventListener('mousedown', outside);
  await nextTick();
  panel.value?.querySelector('select, input, button:not(.popover-close)')?.focus();
});
onBeforeUnmount(() => {
  window.removeEventListener('mousedown', outside);
  if (opener?.isConnected) opener.focus();
});
</script>

<template>
  <div ref="panel" class="popover-panel" role="dialog" :aria-label="props.title" @keydown="keydown">
    <header class="popover-head">
      <h3>{{ props.title }}</h3>
      <button type="button" class="popover-close" aria-label="關閉" @click="emit('close')">×</button>
    </header>
    <slot />
  </div>
</template>
