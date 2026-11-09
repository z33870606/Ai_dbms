<script setup>
import { computed, nextTick, ref, watch } from 'vue';
import { displayFieldTypes, lookupPayloads, lookupReadableTypes } from '../fieldBatch';
import { displayFieldOf, fieldTypeLabel, getTable, store } from '../store';
import FormulaEditor from './FormulaEditor.vue';

const props = defineProps({
  table: { type: Object, required: true },
  field: { type: Object, required: true },
  busy: { type: Boolean, default: false },
});
const emit = defineEmits(['rename', 'set-display', 'remove', 'change-formula', 'add-lookups', 'open-table', 'close']);
const label = ref(props.field.label);
const expression = ref(props.field.expression || '');
const formulaValid = ref(false);
const picked = ref([]);
const baseline = JSON.stringify({ label:label.value, expression:expression.value });
const hasDraft = () => baseline !== JSON.stringify({ label:label.value, expression:expression.value }) || picked.value.length > 0;
const pending = ref(null), warning = ref(null);
async function request(action, value) {
  const otherDraft = picked.value.length > 0 ||
    (action === 'rename' ? expression.value !== (props.field.expression || '') :
      action === 'change-formula' ? label.value !== props.field.label :
        baseline !== JSON.stringify({ label:label.value, expression:expression.value }));
  if (otherDraft) { pending.value = { action, value }; await nextTick(); warning.value?.querySelector('button')?.focus(); }
  else emit(action, value);
}
function confirmAction() { const action = pending.value; pending.value = null; emit(action.action, action.value); }
defineExpose({ hasDraft });
// 代表一筆資料的欄位是整張表只有一個的設定：用下拉直接換，換回來也在這裡。
const canBeDisplay = computed(() => props.field.isActive && displayFieldTypes.includes(props.field.type));
const displayChoices = computed(() => props.table.fields.filter(item => item.isActive && displayFieldTypes.includes(item.type)));
const currentDisplayId = computed(() => displayFieldOf(props.table)?.id || '');
const displayPick = ref(currentDisplayId.value);
watch(currentDisplayId, id => { displayPick.value = id; });
function keepEditing() { pending.value = null; displayPick.value = currentDisplayId.value; }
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

// 連結欄：寫出連到哪張表（可直接開啟），並在這裡勾選要自動帶入的欄位。
const isLink = computed(() => props.field.type === 'link' && !!props.field.linkedTableId);
const target = ref(null), targetError = ref('');
const linkedName = computed(() => target.value?.name || store.tables.find(item => item.id === props.field.linkedTableId)?.name || '');
const existingTargets = computed(() => new Set(props.table.fields
  .filter(item => item.isActive && item.type === 'lookup' && item.lookupSourceFieldId === props.field.id)
  .map(item => item.lookupTargetFieldId)));
const lookupChoices = computed(() => (target.value?.fields || []).filter(item =>
  item.isActive && lookupReadableTypes.includes(item.type)));
async function loadTarget() {
  targetError.value = '';
  try { target.value = await getTable(props.field.linkedTableId); }
  catch (caught) { targetError.value = caught.message; }
}
watch(() => props.field.id, () => { picked.value = []; if (isLink.value) loadTarget(); }, { immediate: true });
function addLookups() {
  if (!picked.value.length || !target.value) return;
  emit('add-lookups', lookupPayloads({
    linkField: props.field,
    targetTable: target.value,
    fieldIds: picked.value,
    takenKeys: props.table.fields.map(item => item.fieldKey),
  }));
}
</script>

<template>
  <div class="field-settings"><fieldset :disabled="busy">
    <section v-if="pending" ref="warning" class="alert alert-warning" role="alert">
      <p>{{ picked.length ? '勾選的帶入欄位還沒加入，會被放棄。' : '名稱或算式還沒儲存，會被放棄。' }}</p>
      <button type="button" class="btn btn-outline-secondary me-2" @click="keepEditing">繼續編輯</button>
      <button type="button" class="btn btn-danger" @click="confirmAction">放棄其他草稿並繼續</button>
    </section>
    <p v-if="isLink" class="field-relation">
      <span class="text-secondary">{{ field.isDetail ? '上層' : '連到' }}</span>
      <button class="btn btn-link" type="button" @click="$emit('open-table', field.linkedTableId)">{{ linkedName || '已刪除的資料表' }} ↗</button>
      <span v-if="field.isDetail" class="text-secondary">（這張表是它的子表格）</span>
    </p>
    <p v-else class="small text-secondary">類型：{{ typeName }}</p>
    <p v-if="rollupText" class="field-rollup-summary">{{ rollupText }}</p>
    <form class="field-rename" @submit.prevent="label.trim() && request('rename', label.trim())">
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

    <fieldset v-if="isLink && !field.isDetail" class="field-lookups">
      <legend class="form-legend">自動帶入</legend>
      <div v-if="targetError" class="alert alert-danger" role="alert">{{ targetError }} <button type="button" class="btn btn-link" @click="loadTarget">重試</button></div>
      <p v-else-if="!target" class="small text-secondary" role="status">讀取中…</p>
      <p v-else-if="!lookupChoices.length" class="small text-secondary">「{{ linkedName }}」沒有可帶入的欄位</p>
      <template v-else>
        <div class="choice-list choice-inline">
          <label v-for="item in lookupChoices" :key="item.id" class="choice" :class="{ 'is-existing': existingTargets.has(item.id) }">
            <input v-if="existingTargets.has(item.id)" type="checkbox" checked disabled>
            <input v-else v-model="picked" type="checkbox" :value="item.id">
            <span>{{ item.label }}</span>
          </label>
        </div>
        <div class="d-flex justify-content-end mt-2">
          <button class="btn btn-mint btn-sm" type="button" :disabled="busy || !picked.length" @click="addLookups">{{ picked.length ? `加入 ${picked.length} 個帶入欄位` : '加入帶入欄位' }}</button>
        </div>
      </template>
    </fieldset>

    <div v-if="canBeDisplay" class="field-display mt-3">
      <label for="display-field">代表一筆資料的欄位</label>
      <select id="display-field" v-model="displayPick" class="form-select form-select-sm" @change="displayPick !== currentDisplayId && request('set-display', displayPick)">
        <option v-if="!currentDisplayId" value="" disabled>（未設定）</option>
        <option v-for="item in displayChoices" :key="item.id" :value="item.id">{{ item.label }}</option>
      </select>
      <small class="text-secondary">其他表連到這裡時，選單和格子顯示這欄</small>
    </div>
    <div class="field-settings-actions mt-3">
      <button class="btn btn-outline-danger btn-sm ms-auto" type="button" :disabled="busy" @click="request('remove')">刪除欄位</button>
    </div>
  </fieldset></div>
</template>
