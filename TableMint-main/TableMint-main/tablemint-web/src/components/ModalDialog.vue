<script setup>
import { onBeforeUnmount, onMounted } from 'vue';

defineProps({
  title: { type: String, required: true },
  kicker: { type: String, default: '' },
  size: { type: String, default: '' },
});
const emit = defineEmits(['close']);

function onKeydown(event) { if (event.key === 'Escape') emit('close'); }
onMounted(() => document.addEventListener('keydown', onKeydown));
onBeforeUnmount(() => document.removeEventListener('keydown', onKeydown));
</script>

<template>
  <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" @mousedown.self="emit('close')">
    <div class="modal-dialog modal-dialog-scrollable" :class="size ? `modal-${size}` : ''">
      <div class="modal-content">
        <div class="modal-header">
          <div>
            <div v-if="kicker" class="text-uppercase small text-success fw-semibold">{{ kicker }}</div>
            <h2 class="modal-title fs-5">{{ title }}</h2>
          </div>
          <button type="button" class="btn-close" aria-label="關閉" @click="emit('close')"></button>
        </div>
        <div class="modal-body"><slot /></div>
        <div v-if="$slots.footer" class="modal-footer"><slot name="footer" /></div>
      </div>
    </div>
  </div>
  <div class="modal-backdrop show"></div>
</template>
