<script setup>
import { computed, ref } from 'vue';
import { displayFieldTypes } from '../fieldBatch';
import { displayFieldOf, fieldTypeNames } from '../store';
import FormulaEditor from './FormulaEditor.vue';

const props = defineProps({
  table: { type: Object, required: true },
  field: { type: Object, required: true },
  busy: { type: Boolean, default: false },
});
defineEmits(['rename', 'set-display', 'move', 'remove', 'change-formula', 'close']);
const label = ref(props.field.label);
const expression = ref(props.field.expression || '');
const formulaValid = ref(false);
const ordered = computed(() => [...props.table.fields].sort((a, b) => a.position - b.position));
const index = computed(() => ordered.value.findIndex(item => item.id === props.field.id));
const isDisplay = computed(() => displayFieldOf(props.table)?.id === props.field.id);
const canBeDisplay = computed(() => props.field.isActive && displayFieldTypes.includes(props.field.type));
const typeName = computed(() => (fieldTypeNames[props.field.type] || props.field.type).replace(/\s*\(.*\)$/, ''));
</script>

<template>
  <div class="field-settings">
    <p class="small text-secondary">類型：{{ typeName }}（建立後不能更換類型）</p>
    <form class="d-flex gap-2" @submit.prevent="label.trim() && $emit('rename', label.trim())">
      <input v-model="label" class="form-control" required maxlength="200" aria-label="欄位名稱">
      <button class="btn btn-mint" type="submit" :disabled="busy || !label.trim() || label.trim() === field.label">改名稱</button>
    </form>

    <form v-if="field.type === 'formula' && field.expression" class="mt-3" @submit.prevent="formulaValid && expression !== field.expression && $emit('change-formula', expression)">
      <span class="small fw-semibold">修改公式</span>
      <FormulaEditor v-model="expression" :table="table" :field-id="field.id" @validity="formulaValid = $event" />
      <div class="d-flex justify-content-between align-items-center mt-2">
        <small class="text-secondary">儲存後所有既有資料會用新公式重算；若有任何一筆算不出來，就全部維持原狀。</small>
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
        @click="$emit('set-display')">{{ isDisplay ? '目前用來代表一筆資料' : '用這欄代表一筆資料' }}</button>
      <button class="btn btn-outline-danger btn-sm ms-auto" type="button" :disabled="busy" @click="$emit('remove')">刪除欄位</button>
    </div>
    <p v-if="canBeDisplay" class="small text-secondary mt-2 mb-0">
      「代表一筆資料」的欄位，會出現在其他表連到「{{ table.name }}」時的選單與名稱上。
    </p>
  </div>
</template>
