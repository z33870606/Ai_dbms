<script setup>
import { nextTick, onBeforeUnmount, onMounted, ref } from 'vue';
import SidePanel from './SidePanel.vue';
const props = defineProps({ title: String, dirty: Boolean, busy: Boolean });
const emit = defineEmits(['close']);
const pending = ref(false), message = ref(''), warning = ref(null);
async function requestClose() {
  if (props.busy) { message.value = '處理中，請稍候。'; return; }
  if (!props.dirty) { emit('close'); return; }
  pending.value = true;
  await nextTick(); warning.value?.querySelector('button')?.focus();
}
function discard() { if (!props.busy) emit('close'); }
function beforeUnload(event) { if (props.dirty || props.busy) { event.preventDefault(); event.returnValue = ''; } }
onMounted(() => window.addEventListener('beforeunload', beforeUnload));
onBeforeUnmount(() => window.removeEventListener('beforeunload', beforeUnload));
defineExpose({ requestClose });
</script>
<template>
  <SidePanel :title="title" wide @close="requestClose">
    <p v-if="message && busy" role="status">{{ message }}</p>
    <section v-if="pending" ref="warning" class="alert alert-warning" role="alert">
      <p>尚有未儲存設定，關閉會放棄草稿。</p>
      <button type="button" class="btn btn-outline-secondary me-2" @click="pending = false">繼續編輯</button>
      <button type="button" class="btn btn-danger" :disabled="busy" @click="discard">放棄草稿並關閉</button>
    </section>
    <slot />
  </SidePanel>
</template>
