<script setup>
import { computed, nextTick, ref } from 'vue';
import { displayFieldTypes } from '../fieldBatch';
import { displayFieldOf, fieldTypeLabel, store } from '../store';
import FormulaEditor from './FormulaEditor.vue';

const props = defineProps({
  table: { type: Object, required: true },
  field: { type: Object, required: true },
  busy: { type: Boolean, default: false },
});
const emit = defineEmits(['rename', 'set-display', 'move', 'remove', 'change-formula', 'close']);
const label = ref(props.field.label);
const expression = ref(props.field.expression || '');
const formulaValid = ref(false);
const baseline = JSON.stringify({ label:label.value, expression:expression.value });
const hasDraft = () => baseline !== JSON.stringify({ label:label.value, expression:expression.value });
const pending = ref(null), warning = ref(null);
async function request(action, value) {
  const losesDraft = action === 'rename' ? expression.value !== (props.field.expression || '') :
    action === 'change-formula' ? label.value !== props.field.label : hasDraft();
  if (losesDraft) { pending.value = { action, value }; await nextTick(); warning.value?.querySelector('button')?.focus(); }
  else emit(action, value);
}
function confirmAction() { const action = pending.value; pending.value = null; emit(action.action, action.value); }
defineExpose({ hasDraft });
const ordered = computed(() => [...props.table.fields].sort((a, b) => a.position - b.position));
const index = computed(() => ordered.value.findIndex(item => item.id === props.field.id));
const isDisplay = computed(() => displayFieldOf(props.table)?.id === props.field.id);
const canBeDisplay = computed(() => props.field.isActive && displayFieldTypes.includes(props.field.type));
const typeName = computed(() => fieldTypeLabel(props.field).replace(/\s*\(.*\)$/, ''));
// 加總／筆數欄：說清楚統計哪張表的哪一欄。
const rollupText = computed(() => {
  if (props.field.type !== 'formula' || !props.field.rollupLinkFieldId) return '';
  const child = store.tables.find(item => item.fields?.some(field => field.id === props.field.rollupLinkFieldId));
  if (!child) return '統計的資料表已不存在';
  if (props.field.rollupSourceFieldId === props.field.rollupLinkFieldId) return `算底下有幾筆「${child.name}」`;
  const source = child.fields.find(field => field.id === props.field.rollupSourceFieldId);
  return `加總底下「${child.name}」的「${source?.label || '已刪除的欄位'}」`;
});
</script>

<template>
  <div class="field-settings"><fieldset :disabled="busy">
    <section v-if="pending" ref="warning" class="alert alert-warning" role="alert">
      <p>名稱或算式還沒儲存，會被放棄。</p>
      <button type="button" class="btn btn-outline-secondary me-2" @click="pending = null">繼續編輯</button>
      <button type="button" class="btn btn-danger" @click="confirmAction">放棄其他草稿並繼續</button>
    </section>
    <p class="small text-secondary">類型：{{ typeName }}</p>
    <p v-if="rollupText" class="field-rollup-summary">{{ rollupText }}</p>
    <form class="d-flex gap-2" @submit.prevent="label.trim() && request('rename', label.trim())">
      <input v-model="label" class="form-control" required maxlength="200" aria-label="欄位名稱">
      <button class="btn btn-mint" type="submit" :disabled="busy || !label.trim() || label.trim() === field.label">改名稱</button>
    </form>

    <form v-if="field.type === 'formula' && field.expression" class="mt-3" @submit.prevent="formulaValid && expression !== field.expression && request('change-formula', expression)">
      <span class="small fw-semibold">算式</span>
      <FormulaEditor v-model="expression" :table="table" :field-id="field.id" :name="label" @validity="formulaValid = $event" />
      <div class="d-flex justify-content-end align-items-center gap-2 mt-2">
        <button class="btn btn-mint btn-sm" type="submit" :disabled="busy || !formulaValid || expression === field.expression">儲存並重算</button>
      </div>
    </form>

    <div class="field-settings-actions mt-3">
      <button class="btn btn-outline-secondary btn-sm" type="button" :disabled="busy || index <= 0" @click="$emit('move', -1)">← 往左移</button>
      <button class="btn btn-outline-secondary btn-sm" type="button" :disabled="busy || index >= ordered.length - 1" @click="$emit('move', 1)">往右移 →</button>
      <button
        v-if="canBeDisplay"
        class="btn btn-outline-secondary btn-sm"
        type="button"
        :disabled="busy || isDisplay"
        @click="request('set-display')">{{ isDisplay ? '目前用來代表一筆資料' : '用這欄代表一筆資料' }}</button>
      <button class="btn btn-outline-danger btn-sm ms-auto" type="button" :disabled="busy" @click="request('remove')">刪除欄位</button>
    </div>
  </fieldset></div>
</template>
