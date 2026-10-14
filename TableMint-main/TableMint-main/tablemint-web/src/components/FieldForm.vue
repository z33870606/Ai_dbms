<script setup>
import { computed, onMounted, reactive, ref, watch } from 'vue';
import { api } from '../api';
import LinkPicker from './LinkPicker.vue';
import {
  allocateFieldKey,
  emptyFieldDraft,
  parseOptions,
  showToast,
  store,
  toFieldPayload,
} from '../store';

const props = defineProps({
  table: { type: Object, required: true },
  hasRecords: { type: Boolean, default: false },
});
const emit = defineEmits(['save', 'close']);
const draft = reactive(emptyFieldDraft());
const presets = ref([]);
const presetId = ref('');
const others = store.tables.filter(item => item.id !== props.table.id);
const needsDefault = computed(() => props.hasRecords && draft.required);
const selectOptions = computed(() => parseOptions(draft.optionsText || ''));

onMounted(async () => {
  try {
    presets.value = await api('/api/field-presets');
  } catch {
    presets.value = [];
  }
});

function applyPreset() {
  const preset = presets.value.find(item => item.id === presetId.value);
  if (!preset) return;
  draft.label = preset.label;
  draft.type = preset.type;
  draft.required = Boolean(preset.required);
  draft.numberMode = preset.numberMode || 'decimal';
  draft.optionsText = (preset.options || []).join(',');
  draft.defaultValue = '';
}

watch(() => draft.type, () => { draft.defaultValue = ''; });
watch(selectOptions, (options) => {
  if (draft.type !== 'singleSelect') return;
  if (!options.some(option => option.value === draft.defaultValue)) draft.defaultValue = '';
});

function submit() {
  const fieldKey = allocateFieldKey(props.table.fields.map(field => field.fieldKey));
  const payload = toFieldPayload(
    { ...draft, fieldKey, includeDefault: needsDefault.value },
    props.table.version,
  );
  if (payload.type === 'singleSelect' && !payload.options?.length) return;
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
      <label v-if="presets.length" class="form-field wide">
        <span>匯入常用欄位</span>
        <select v-model="presetId" class="form-select" @change="applyPreset">
          <option value="">選擇後帶入這次的欄位</option>
          <option v-for="preset in presets" :key="preset.id" :value="preset.id">{{ preset.label }}</option>
        </select>
      </label>
      <label class="form-field wide">
        <span>顯示名稱 <b>*</b></span>
        <input v-model="draft.label" class="form-control" required maxlength="200" placeholder="例如：電子郵件">
      </label>
      <label class="form-field wide">
        <span>欄位型態 <b>*</b></span>
        <select v-model="draft.type" class="form-select">
          <option value="text">文字</option>
          <option value="number">數字</option>
          <option value="date">日期</option>
          <option value="singleSelect">單選</option>
          <option value="link">連結</option>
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
        <span>單選選項 <b>*</b></span>
        <input v-model="draft.optionsText" class="form-control" required placeholder="例如：待處理,進行中,已完成">
      </label>
      <label v-if="draft.type === 'link'" class="form-field wide">
        <span>連結到 <b>*</b></span>
        <select v-model="draft.linkedTableId" class="form-select" required>
          <option value="" disabled>請選擇 Table</option>
          <option v-for="item in others" :key="item.id" :value="item.id">{{ item.name }}</option>
        </select>
      </label>
      <label class="required-check wide">
        <input v-model="draft.required" type="checkbox"> 設為必填欄位
      </label>
      <small v-if="hasRecords" class="field-note wide">已有資料。設成必填時要填預設值，系統會補進每一筆既有資料。</small>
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
        <small v-else class="field-note">請先選擇要連結的 Table。</small>
      </div>
      <label v-else-if="needsDefault" class="form-field wide">
        <span>預設值 <b>*</b></span>
        <input
          v-model="draft.defaultValue"
          class="form-control"
          required
          :type="draft.type === 'date' ? 'date' : draft.type === 'number' ? 'number' : 'text'"
          :step="draft.type === 'number' ? (draft.numberMode === 'integer' ? '1' : 'any') : undefined"
          :placeholder="draft.type === 'text' ? '例如：未填' : undefined">
      </label>
    </div>
    <div class="d-flex justify-content-end gap-2 mt-3">
      <button class="btn btn-link" type="button" @click="$emit('close')">取消</button>
      <button class="btn btn-mint" type="submit">新增欄位</button>
    </div>
  </form>
</template>
