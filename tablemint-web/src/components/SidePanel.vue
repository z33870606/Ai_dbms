<script setup>
import { nextTick, onBeforeUnmount, onMounted, ref, useId } from 'vue';

const props = defineProps({ title: { type: String, required: true }, wide: Boolean, suspended: Boolean });
const expanded = ref(false);
const emit = defineEmits(['close']);
const panel = ref(null);
const titleId = useId();
let opener;
let previousOverflow;
const focusable = () => [...panel.value.querySelectorAll('button, input, select, textarea, summary, a[href], [tabindex="0"]')]
  .filter(element => !element.matches(':disabled') && element.getClientRects().length);
function keydown(event) {
  if (event.isComposing || props.suspended) return;
  // 正在改表格的一格時，Esc 只取消那一格，不關面板。
  if (event.key === 'Escape' && event.target.closest?.('.grid-editor, .inline-editor')) return;
  if (event.key === 'Escape') {
    event.preventDefault(); event.stopImmediatePropagation(); emit('close');
  } else if (event.key === 'Tab') {
    const elements = focusable(), first = elements[0], last = elements.at(-1);
    if (!first) { event.preventDefault(); panel.value.focus(); }
    else if (event.shiftKey && (document.activeElement === first || document.activeElement === panel.value)) {
      event.preventDefault(); last.focus();
    } else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first.focus(); }
  }
}
function containFocus(event) {
  if (props.suspended) return;
  if (!panel.value?.contains(event.target)) (focusable()[0] || panel.value)?.focus();
}
onMounted(async () => {
  opener = document.activeElement;
  previousOverflow = document.body.style.overflow;
  document.body.style.overflow = 'hidden';
  await nextTick();
  // 內容已經把焦點放在第一個輸入框時不要搶走。
  if (!panel.value?.contains(document.activeElement)) panel.value?.focus();
  document.addEventListener('keydown', keydown, true);
  document.addEventListener('focusin', containFocus);
});
onBeforeUnmount(() => {
  document.body.style.overflow = previousOverflow;
  document.removeEventListener('keydown', keydown, true);
  document.removeEventListener('focusin', containFocus);
  if (opener?.isConnected) opener.focus();
});
</script>

<template>
  <Teleport to="body">
    <div class="side-panel-backdrop" @mousedown.self="emit('close')">
      <section ref="panel" class="side-panel" :class="{ 'side-panel-wide': wide, 'side-panel-expanded': expanded }" role="dialog" aria-modal="true" :aria-labelledby="titleId" tabindex="-1">
        <header class="side-panel-header">
          <h2 :id="titleId">{{ title }}</h2>
          <button v-if="wide" type="button" class="btn btn-outline-secondary btn-sm" :aria-pressed="expanded" @click="expanded = !expanded">{{ expanded ? '還原寬度' : '展開全幅' }}</button>
          <button type="button" class="btn btn-outline-secondary btn-sm" :aria-label="`關閉${title}`" @click="emit('close')">關閉</button>
        </header>
        <div class="side-panel-body"><slot /></div>
      </section>
    </div>
  </Teleport>
</template>
