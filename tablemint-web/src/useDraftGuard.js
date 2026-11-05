import { onBeforeUnmount, onMounted, ref } from 'vue';

// A mode can stay mounted while hidden. Its unsaved work must still guard navigation.
export function useDraftGuard(snapshot, busy) {
  const baseline = ref('');
  let allowed = false;
  const hasDraft = () => baseline.value !== snapshot();
  const markSaved = () => { baseline.value = snapshot(); };
  function beforeUnload(event) {
    if (!allowed && (hasDraft() || busy.value)) { event.preventDefault(); event.returnValue = ''; }
  }
  onMounted(() => window.addEventListener('beforeunload', beforeUnload));
  onBeforeUnmount(() => window.removeEventListener('beforeunload', beforeUnload));
  return { hasDraft, markSaved, isBusy: () => busy.value, allowUnload: value => { allowed = value; } };
}
