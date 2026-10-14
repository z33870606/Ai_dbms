<script setup>
import { onMounted, ref } from 'vue';
import { api } from '../api';
import { fieldTypeNames, showToast } from '../store';

defineProps({
  showTitle: { type: Boolean, default: true },
});

const presets = ref([]);
const label = ref('');
const type = ref('text');
const required = ref(false);
const numberMode = ref('decimal');
const optionsText = ref('');
const busy = ref(false);
const fieldTypes = ['text', 'number', 'date', 'singleSelect'];

async function load() {
  presets.value = await api('/api/field-presets');
}

async function add() {
  const options = optionsText.value.split(',').map(option => option.trim()).filter(Boolean);
  if (type.value === 'singleSelect' && !options.length) {
    showToast('單選欄位至少要有一個選項。', 'error');
    return;
  }
  busy.value = true;
  try {
    const body = { label: label.value.trim(), type: type.value, required: required.value };
    if (type.value === 'number') body.numberMode = numberMode.value;
    if (type.value === 'singleSelect') body.options = options;
    await api('/api/field-presets', { method: 'POST', body });
    label.value = '';
    required.value = false;
    optionsText.value = '';
    showToast('已加入常用欄位');
    await load();
  } catch (error) {
    showToast(error.message, 'error');
  } finally {
    busy.value = false;
  }
}

async function remove(preset) {
  try {
    await api(`/api/field-presets/${preset.id}`, { method: 'DELETE' });
    showToast(`已刪除「${preset.label}」`);
    await load();
  } catch (error) {
    showToast(error.message, 'error');
  }
}

onMounted(load);
</script>

<template>
  <div class="preset-panel">
    <h2 v-if="showTitle">常用欄位</h2>
    <ul v-if="presets.length" class="preset-list">
      <li v-for="preset in presets" :key="preset.id">
        <span>
          <b>{{ preset.label }}</b>
          <small>{{ fieldTypeNames[preset.type] || preset.type }}<template v-if="preset.required"> · 必填</template></small>
        </span>
        <button class="btn btn-sm btn-outline-danger" type="button" @click="remove(preset)">刪除</button>
      </li>
    </ul>
    <p v-else class="preset-empty">還沒有常用欄位。</p>
    <form class="preset-form" @submit.prevent="add">
      <label>顯示名稱
        <input v-model="label" class="form-control" required maxlength="200" placeholder="例如：電話">
      </label>
      <label>型態
        <select v-model="type" class="form-select">
          <option v-for="fieldType in fieldTypes" :key="fieldType" :value="fieldType">{{ fieldTypeNames[fieldType] }}</option>
        </select>
      </label>
      <label v-if="type === 'number'">數字格式
        <select v-model="numberMode" class="form-select">
          <option value="decimal">小數</option>
          <option value="integer">整數</option>
        </select>
      </label>
      <label v-if="type === 'singleSelect'">選項（逗號分隔）
        <input v-model="optionsText" class="form-control" required placeholder="待處理,完成">
      </label>
      <label class="required-check"><input v-model="required" type="checkbox"> 必填欄位</label>
      <button class="btn btn-mint" type="submit" :disabled="busy">加入常用欄位</button>
    </form>
  </div>
</template>
