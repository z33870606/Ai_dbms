<script setup>
import { onBeforeUnmount, onMounted } from 'vue';

const props = defineProps({
  title: { type: String, required: true },
  kicker: { type: String, default: '' },
  size: { type: String, default: '' },
  stacked: { type: Boolean, default: false },
});
const emit = defineEmits(['close']);
// 對話框以標題命名，螢幕閱讀器與測試都能用名稱找到。
const titleId = `modal-title-${Math.random().toString(36).slice(2, 9)}`;

function onKeydown(event) {
  if (event.key !== 'Escape') return;
  if (props.stacked) event.stopPropagation();
  emit('close');
}
onMounted(() => document.addEventListener('keydown', onKeydown, props.stacked));
onBeforeUnmount(() => document.removeEventListener('keydown', onKeydown, props.stacked));
</script>

<template>
  <div class="modal d-block" :class="{ 'modal-stack': stacked }" tabindex="-1" role="dialog" aria-modal="true" :aria-labelledby="titleId" @mousedown.self="emit('close')">
    <div class="modal-dialog modal-dialog-scrollable" :class="size ? `modal-${size}` : ''">
      <div class="modal-content">
        <div class="modal-header">
          <div>
            <div v-if="kicker" class="text-uppercase small text-success fw-semibold">{{ kicker }}</div>
            <h2 :id="titleId" class="modal-title fs-5">{{ title }}</h2>
          </div>
          <button type="button" class="btn-close" aria-label="關閉" @click="emit('close')"></button>
        </div>
        <div class="modal-body"><slot /></div>
        <div v-if="$slots.footer" class="modal-footer"><slot name="footer" /></div>
      </div>
    </div>
  </div>
  <div class="modal-backdrop show" :class="{ 'modal-stack': stacked }"></div>
</template>
