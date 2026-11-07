<script setup>
import { onMounted, reactive, ref } from 'vue';
import { api } from '../api';
import { allocateFieldKey, emptyFieldDraft, fieldTypeNames, showToast, store, toFieldPayload } from '../store';

const props = defineProps({ busy: Boolean });
const emit = defineEmits(['save', 'close']);
const fieldTypes = ['text', 'number', 'date', 'singleSelect', 'link', 'formula'];
const name = ref('');
const drafts = reactive([emptyFieldDraft()]);
const otherTables = store.tables;
const presets = ref([]);
const applied = ref({});
const presetError = ref(''), presetsLoading = ref(false);
const initial = JSON.stringify(drafts);
defineExpose({ hasDraft: () => !!name.value || JSON.stringify(drafts) !== initial });

async function loadPresets() {
  presetsLoading.value = true; presetError.value = '';
  try {
    presets.value = await api('/api/field-presets');
  } catch { presetError.value = '無法讀取常用欄位。'; }
  finally { presetsLoading.value = false; }
}

onMounted(loadPresets);

function draftFromPreset(preset) {
  return {
    ...emptyFieldDraft(),
    presetId: preset.id,
    label: preset.label,
    type: preset.type,
    required: Boolean(preset.required),
    numberMode: preset.numberMode || 'decimal',
    optionsText: (preset.options || []).join(','),
  };
}

function importPreset(preset) {
  if (applied.value[preset.id]) return;
  const draft = draftFromPreset(preset);
  const onlyBlank = drafts.length === 1 && !drafts[0].label.trim() && !drafts[0].presetId;
  if (onlyBlank) drafts.splice(0, 1, draft);
  else drafts.push(draft);
  applied.value = { ...applied.value, [preset.id]: true };
}

function addRow() { drafts.push(emptyFieldDraft()); }
function removeRow(index) {
  const draft = drafts[index];
  if (draft?.presetId) {
    const next = { ...applied.value };
    delete next[draft.presetId];
    applied.value = next;
  }
  drafts.splice(index, 1);
  if (!drafts.length) drafts.push(emptyFieldDraft());
}

function submit() {
  if (props.busy) return;
  const taken = [];
  const fields = drafts
    .filter(draft => draft.label.trim())
    .map(draft => {
      const fieldKey = allocateFieldKey(taken);
      taken.push(fieldKey);
      return toFieldPayload({ ...draft, fieldKey }, 1);
    });
  if (!fields.length) {
    showToast('至少要有一個欄位。', 'error');
    return;
  }
  if (fields.some(field => field.type === 'singleSelect' && !field.options?.length)) {
    return;
  }
  if (fields.some(field => field.type === 'formula' && !field.expression)) {
    showToast('公式欄位要填運算式，例如 {quantity} * {unit_price}', 'error');
    return;
  }
  emit('save', { name: name.value.trim(), fields });
}
</script>

<template>
  <form @submit.prevent="submit"><fieldset :disabled="busy">
    <label class="form-field mb-3">
      <span>資料表名稱 <b>*</b></span>
      <input v-model="name" class="form-control" required maxlength="200" placeholder="例如：客戶名單">
    </label>
    <p v-if="presetsLoading" role="status">載入常用欄位中…</p>
    <p v-if="presetError" role="alert">{{presetError}} <button type="button" class="btn btn-link" @click="loadPresets">重試常用欄位</button></p>
    <details v-if="presets.length" class="preset-import mb-3"><summary>套用常用欄位</summary>

      <ul>
        <li v-for="preset in presets" :key="preset.id">
          <span>{{ preset.label }}<small>{{ fieldTypeNames[preset.type] || preset.type }}</small></span>
          <button class="btn btn-outline-secondary" type="button" :disabled="Boolean(applied[preset.id])" @click="importPreset(preset)">
            {{ applied[preset.id] ? '已匯入' : '匯入' }}
          </button>
        </li>
      </ul>
    </details>
    <div class="d-flex justify-content-between align-items-center mb-2">
      <strong>欄位</strong>
      <button class="btn btn-outline-secondary btn-sm" type="button" @click="addRow">＋ 新增欄位</button>
    </div>
    <div class="field-builder">
      <div v-for="(draft, index) in drafts" :key="index" class="field-builder-row">
        <label class="compact-field">欄位名稱
          <input v-model="draft.label" class="form-control form-control-sm" maxlength="200" placeholder="例如：專案名稱">
        </label>
        <label class="compact-field">類型
          <select v-model="draft.type" class="form-select form-select-sm">
            <option v-for="type in fieldTypes" :key="type" :value="type">{{ fieldTypeNames[type] }}</option>
          </select>
        </label>
        <button class="btn btn-sm btn-outline-danger" type="button" @click="removeRow(index)">×</button>
        <label v-if="draft.type === 'number'" class="compact-field" style="grid-column:1/-1">數字格式
          <select v-model="draft.numberMode" class="form-select form-select-sm">
            <option value="decimal">小數</option>
            <option value="integer">整數</option>
          </select>
        </label>
        <label v-if="draft.type === 'singleSelect'" class="compact-field" style="grid-column:1/-1">選項（逗號分隔）
          <input v-model="draft.optionsText" class="form-control form-control-sm" required placeholder="待處理,進行中,已完成">
        </label>
        <label v-if="draft.type === 'link'" class="compact-field" style="grid-column:1/-1">對應到
          <select v-model="draft.linkedTableId" class="form-select form-select-sm" required>
            <option value="" disabled>請選擇資料表</option>
            <option v-for="table in otherTables" :key="table.id" :value="table.id">{{ table.name }}</option>
          </select>
        </label>
        <label v-if="draft.type === 'formula'" class="compact-field" style="grid-column:1/-1">運算式
          <input v-model="draft.expression" class="form-control form-control-sm" required placeholder="{quantity} * {unit_price}">
        </label>
        <label v-if="draft.type !== 'formula'" class="required-check"><input v-model="draft.required" type="checkbox"> 必填欄位</label>
      </div>
    </div>
    <div class="d-flex justify-content-end gap-2 mt-3">
      <button class="btn btn-link" type="button" @click="$emit('close')">取消</button>
      <button class="btn btn-mint" type="submit">建立資料表</button>
    </div>
  </fieldset></form>
</template>
