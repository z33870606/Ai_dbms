<script setup>
import { computed, reactive, ref, watch } from 'vue';
import FormulaEditor from './FormulaEditor.vue';
import LinkPicker from './LinkPicker.vue';
import {
  allocateFieldKey,
  emptyFieldDraft,
  getTable,
  fieldTypeNames,
  parseOptions,
  showToast,
  store,
  toFieldPayload,
} from '../store';

const readableTypes = ['text', 'number', 'date', 'singleSelect'];
const fieldTypes = ['text', 'number', 'date', 'singleSelect', 'link', 'formula'];
const props = defineProps({
  table: { type: Object, required: true },
  hasRecords: { type: Boolean, default: false },
});
const emit = defineEmits(['save', 'close']);
const draft = reactive(emptyFieldDraft());
const baseline = JSON.stringify(draft);
defineExpose({ hasDraft: () => baseline !== JSON.stringify(draft) });
const targetFields = ref([]);
const rollupChoices = ref([]);
const formulaValid = ref(false);
const others = computed(() => store.tables.filter(item => item.id !== props.table.id));
const linkFields = computed(() => props.table.fields.filter(field =>
  field.isActive && field.type === 'link' && field.linkedTableId));
const needsDefault = computed(() =>
  props.hasRecords && draft.required && draft.type !== 'lookup' && draft.type !== 'formula');
const rollupSources = computed(() =>
  rollupChoices.value.find(choice => choice.link.id === draft.rollupLinkFieldId)?.sources || []);
const selectOptions = computed(() => parseOptions(draft.optionsText || ''));

watch(() => draft.type, (type) => {
  draft.defaultValue = '';
  if (type === 'lookup' || type === 'formula') draft.required = false;
  if (type !== 'link') draft.linkedTableId = '';
  if (type !== 'lookup') {
    draft.lookupSourceFieldId = '';
    draft.lookupTargetFieldId = '';
    targetFields.value = [];
  }
  if (type !== 'formula') {
    draft.formulaMode = 'expression';
    draft.expression = '';
    draft.rollupLinkFieldId = '';
    draft.rollupSourceFieldId = '';
  }
});
watch(selectOptions, (options) => {
  if (draft.type !== 'singleSelect') return;
  if (!options.some(option => option.value === draft.defaultValue)) draft.defaultValue = '';
});

let targetGeneration = 0;
watch(() => draft.lookupSourceFieldId, async (fieldId) => {
  const generation = ++targetGeneration;
  draft.lookupTargetFieldId = '';
  targetFields.value = [];
  const source = linkFields.value.find(field => field.id === fieldId);
  if (!source?.linkedTableId) return;
  const linked = await getTable(source.linkedTableId);
  if (generation !== targetGeneration) return;
  targetFields.value = (linked.fields || []).filter(field =>
    field.isActive && readableTypes.includes(field.type));
});
watch(() => draft.lookupTargetFieldId, (fieldId) => {
  const field = targetFields.value.find(item => item.id === fieldId);
  if (field && !draft.label.trim()) draft.label = field.label;
});

watch(() => draft.formulaMode, () => {
  draft.expression = '';
  draft.rollupLinkFieldId = '';
  draft.rollupSourceFieldId = '';
});

let rollupGeneration = 0;
watch(() => draft.type === 'formula' && draft.formulaMode === 'rollup', async (active) => {
  const generation = ++rollupGeneration;
  rollupChoices.value = [];
  if (!active) return;
  const choices = [];
  for (const item of store.tables) {
    if (item.id === props.table.id) continue;
    const child = await getTable(item.id);
    if (generation !== rollupGeneration) return;
    for (const link of child.fields || []) {
      if (!link.isActive || link.type !== 'link' || link.linkedTableId !== props.table.id) continue;
      const sources = (child.fields || []).filter(field =>
        field.isActive && (field.type === 'number' || (field.type === 'formula' && field.expression)));
      choices.push({ link, tableName: child.name, sources });
    }
  }
  rollupChoices.value = choices;
}, { immediate: true });

function submit() {
  const fieldKey = allocateFieldKey(props.table.fields.map(field => field.fieldKey));
  const payload = toFieldPayload(
    { ...draft, fieldKey, includeDefault: needsDefault.value },
    props.table.version,
  );
  if (payload.type === 'singleSelect' && !payload.options?.length) return;
  if (payload.type === 'link' && !payload.linkedTableId) {
    showToast('請選擇目標資料表', 'error');
    return;
  }
  if (payload.type === 'lookup' && (!payload.lookupSourceFieldId || !payload.lookupTargetFieldId)) {
    showToast('請選擇連結與帶出欄位', 'error');
    return;
  }
  if (payload.type === 'formula' && draft.formulaMode === 'expression' && (!payload.expression || !formulaValid.value)) {
    showToast('公式還有問題，請看公式下方的提示', 'error');
    return;
  }
  if (payload.type === 'formula' && draft.formulaMode === 'rollup' &&
      (!payload.rollupLinkFieldId || !payload.rollupSourceFieldId)) {
    showToast('請選擇要加總的子表欄位', 'error');
    return;
  }
  if (needsDefault.value && payload.defaultValue === undefined) {
    showToast('已有資料時，必填欄位要填預設值', 'error');
    return;
  }
  emit('save', payload);
}
</script>

<template>
  <form @submit.prevent="submit">
    <div class="record-fields">
      <label class="form-field wide">
        <span>欄位名稱 <b>*</b></span>
        <input v-model="draft.label" class="form-control" required maxlength="200">
      </label>
      <label class="form-field wide">
        <span>欄位型態</span>
        <select v-model="draft.type" class="form-select">
          <option v-for="type in fieldTypes" :key="type" :value="type">{{ fieldTypeNames[type] }}</option>
          <option v-if="linkFields.length" value="lookup">{{ fieldTypeNames.lookup }}</option>
        </select>
      </label>
      <label v-if="draft.type === 'number'" class="form-field wide">
        <span>數字格式</span>
        <select v-model="draft.numberMode" class="form-select">
          <option value="decimal">小數</option>
          <option value="integer">整數</option>
        </select>
      </label>
      <label v-if="draft.type === 'singleSelect'" class="form-field wide">
        <span>選項 <b>*</b></span>
        <input v-model="draft.optionsText" class="form-control" required placeholder="待處理,進行中,已完成">
      </label>
      <label v-if="draft.type === 'link'" class="form-field wide">
        <span>目標資料表 <b>*</b></span>
        <select v-model="draft.linkedTableId" class="form-select" required>
          <option value="" disabled>請選擇</option>
          <option v-for="item in others" :key="item.id" :value="item.id">{{ item.name }}</option>
        </select>
      </label>
      <template v-if="draft.type === 'lookup'">
        <label class="form-field wide">
          <span>從連結 (Source Link) <b>*</b></span>
          <select v-model="draft.lookupSourceFieldId" class="form-select" required>
            <option value="" disabled>請選擇</option>
            <option v-for="field in linkFields" :key="field.id" :value="field.id">{{ field.label }}</option>
          </select>
        </label>
        <label class="form-field wide">
          <span>帶出欄位 (Target Field) <b>*</b></span>
          <select v-model="draft.lookupTargetFieldId" class="form-select" required :disabled="!targetFields.length">
            <option value="" disabled>請選擇</option>
            <option v-for="field in targetFields" :key="field.id" :value="field.id">{{ field.label }}</option>
          </select>
        </label>
      </template>
      <template v-if="draft.type === 'formula'">
        <label class="form-field wide">
          <span>計算方式</span>
          <select v-model="draft.formulaMode" class="form-select">
            <option value="expression">用這張表的欄位計算</option>
            <option value="rollup">統計明細表（加總或筆數）</option>
          </select>
        </label>
        <div v-if="draft.formulaMode === 'expression'" class="form-field wide">
          <span>公式 <b>*</b></span>
          <FormulaEditor v-model="draft.expression" :table="table" @validity="formulaValid = $event" />
        </div>
        <template v-else>
          <label class="form-field wide">
            <span>子表連結 <b>*</b></span>
            <select v-model="draft.rollupLinkFieldId" class="form-select" required>
              <option value="" disabled>請選擇</option>
              <option v-for="choice in rollupChoices" :key="choice.link.id" :value="choice.link.id">
                {{ choice.tableName }}／{{ choice.link.label }}
              </option>
            </select>
          </label>
          <label class="form-field wide">
            <span>要算什麼 <b>*</b></span>
            <select v-model="draft.rollupSourceFieldId" class="form-select" required :disabled="!draft.rollupLinkFieldId">
              <option value="" disabled>請選擇</option>
              <option :value="draft.rollupLinkFieldId">有幾筆明細（筆數）</option>
              <option v-for="field in rollupSources" :key="field.id" :value="field.id">加總「{{ field.label }}」</option>
            </select>
          </label>
        </template>
      </template>
      <label v-if="draft.type !== 'lookup' && draft.type !== 'formula'" class="required-check wide">
        <input v-model="draft.required" type="checkbox"> 設為必填欄位
      </label>
      <label v-if="needsDefault && draft.type === 'singleSelect'" class="form-field wide">
        <span>預設值 <b>*</b></span>
        <select v-model="draft.defaultValue" class="form-select" required>
          <option value="">請選擇</option>
          <option v-for="option in selectOptions" :key="option.value" :value="option.value">{{ option.label }}</option>
        </select>
      </label>
      <div v-else-if="needsDefault && draft.type === 'link'" class="form-field wide">
        <span>預設值 <b>*</b></span>
        <LinkPicker
          v-if="draft.linkedTableId"
          v-model="draft.defaultValue"
          :linked-table-id="draft.linkedTableId"
          required />
      </div>
      <label v-else-if="needsDefault" class="form-field wide">
        <span>預設值 <b>*</b></span>
        <input
          v-model="draft.defaultValue"
          class="form-control"
          required
          :type="draft.type === 'date' ? 'date' : draft.type === 'number' ? 'number' : 'text'"
          :step="draft.type === 'number' ? (draft.numberMode === 'integer' ? '1' : 'any') : undefined">
      </label>
    </div>
    <div class="d-flex justify-content-end gap-2 mt-3">
      <button class="btn btn-link" type="button" @click="$emit('close')">取消</button>
      <button class="btn btn-mint" type="submit">新增欄位</button>
    </div>
  </form>
</template>
