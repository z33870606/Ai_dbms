<script setup>
import { computed, ref } from 'vue';
import { api, apiUpload } from '../api';
import { fieldTypeNames, showToast } from '../store';
import { createTransferRetry } from '../transferRetry';

const props = defineProps({ preview: Object });
const deduplicate = ref(false);
const fieldTypes = ['text', 'number', 'date', 'singleSelect'];
const previewLimit = 100;

const emit = defineEmits(['imported', 'close', 'failed']);
const fileInput = ref(null);
const fileName = ref('');
const name = ref('');
const fields = ref([]);
const rows = ref([]);
const busy = ref(false), error = ref('');
const retry = createTransferRetry(), uncertain = ref(false);
defineExpose({ hasDraft: () => !!fileName.value, isBusy: () => busy.value, submit });

if (props.preview) {
  fileName.value = props.preview.suggestedName;
  name.value = props.preview.suggestedName;
  fields.value = props.preview.fields.map(field => ({ ...field, required: false, numberMode: field.numberMode || 'decimal', optionsText: '' }));
  rows.value = props.preview.rows.map(row => [...row]);
}
const uniqueRows = computed(() => [...new Map(rows.value.map(row => [JSON.stringify(row), row])).values()]);
const issues = computed(() => {
  const found = [];
  fields.value.forEach((field, index) => {
    const label = field.label.trim() || `第 ${index + 1} 欄`;
    const options = field.optionsText.split(',').map(option => option.trim()).filter(Boolean);
    if (field.type === 'singleSelect' && !options.length) {
      found.push(`「${label}」是單選，要先填選項。`);
    }
    rows.value.forEach((row, rowIndex) => {
      const raw = `${row[index] ?? ''}`.trim();
      const where = `第 ${rowIndex + 1} 列「${label}」`;
      if (!raw) {
        if (field.required) found.push(`${where}是必填，現在是空的。`);
        return;
      }
      if (field.type === 'number') {
        const value = Number(raw.replace(/,/g, ''));
        if (!Number.isFinite(value)) found.push(`${where}不是數字。`);
        else if (field.numberMode === 'integer' && !Number.isInteger(value)) found.push(`${where}要是整數。`);
      } else if (field.type === 'date' && !/^\d{4}-\d{2}-\d{2}$/.test(raw)) {
        found.push(`${where}要是 yyyy-MM-dd。`);
      } else if (field.type === 'singleSelect' && options.length && !options.includes(raw)) {
        found.push(`${where}不在選項裡。`);
      }
    });
  });
  return found;
});

async function onFile(event) {
  const file = event.target.files?.[0];
  if (!file) return;
  const selectedName = file.name;
  if (busy.value) return;
  busy.value = true; error.value = '';
  try {
    const preview = await apiUpload('/api/imports/xlsx', file);
    fileName.value = selectedName;
    name.value = preview.suggestedName || '';
    fields.value = preview.fields.map(field => ({
      label: field.label,
      type: field.type,
      required: false,
      numberMode: field.numberMode || 'decimal',
      optionsText: '',
    }));
    rows.value = preview.rows.map(row => [...row]);
  } catch (caught) {
    error.value = caught.message;
  } finally {
    busy.value = false;
    if (fileInput.value) fileInput.value.value = '';
  }
}

function removeField(index) {
  fields.value.splice(index, 1);
  rows.value.forEach(row => row.splice(index, 1));
}

function removeRow(index) {
  rows.value.splice(index, 1);
}

function addRow() {
  rows.value.push(fields.value.map(() => ''));
}

function useDistinctOptions(field, index) {
  if (field.type !== 'singleSelect' || field.optionsText.trim()) return;
  const values = [...new Set(rows.value.map(row => `${row[index] ?? ''}`.trim()).filter(Boolean))];
  field.optionsText = values.join(',');
}

async function submit() {
  if (busy.value) return false;
  if (retry.body) return sendImport(retry.body);
  if (!name.value.trim() || issues.value.length) {
    error.value = '請填寫資料表名稱並修正預覽中的格式錯誤。';
    emit('failed', error.value);
    return false;
  }
  if (!fields.value.length) {
    showToast('至少要留下一個欄位。', 'error');
    emit('failed', '至少要留下一個欄位。');
    return false;
  }
  const payloadFields = fields.value.map(field => {
    const item = {
      label: field.label.trim(),
      type: field.type,
      required: Boolean(field.required),
    };
    if (field.type === 'number') item.numberMode = field.numberMode === 'integer' ? 'integer' : 'decimal';
    if (field.type === 'singleSelect') {
      item.options = field.optionsText.split(',').map(option => option.trim()).filter(Boolean);
    }
    return item;
  });
  if (payloadFields.some(field => !field.label)) {
    showToast('每個欄位都要有顯示名稱。', 'error');
    emit('failed', '每個欄位都要有顯示名稱。');
    return false;
  }
  if (payloadFields.some(field => field.type === 'singleSelect' && !field.options.length)) {
    showToast('單選欄位至少要有一個選項。', 'error');
    return;
  }
  return sendImport(retry.prepare({ name: name.value.trim(), fields: payloadFields, rows: deduplicate.value ? uniqueRows.value : rows.value }));
}

async function sendImport(body) {
  busy.value = true; error.value = '';
  try {
    const table = await api('/api/tables/import', {
      method: 'POST',
      body,
    });
    if (!table?.id) throw new Error('伺服器回應不完整，請重試確認。');
    retry.success(); uncertain.value = false;
    emit('imported', table);
    return true;
  } catch (caught) {
    uncertain.value = retry.failure(caught);
    error.value = caught.message;
    emit('failed', error.value);
    return false;
  } finally {
    busy.value = false;
  }
}
</script>

<template>
  <form @submit.prevent="submit">
    <p v-if="busy" role="status">建立資料表中…</p><p v-if="error" role="alert" class="text-danger">{{error}}</p>
    <fieldset :disabled="busy || uncertain">
    <div v-if="!preview" class="form-field">
      <span>Excel 檔 <b>*</b></span>
      <label class="file-picker">
        <input ref="fileInput" type="file" accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" :disabled="busy" @change="onFile">
        <span class="file-picker-button">選擇檔案</span>
        <span class="file-picker-name" :class="{ chosen: fileName }">{{ fileName || '未選擇任何檔案' }}</span>
      </label>
    </div>
    <template v-if="fields.length">
      <label class="form-field mt-3">
        <span>資料表名稱 <b>*</b></span>
        <input v-model="name" class="form-control" required maxlength="200">
      </label>

      <label><input v-model="deduplicate" type="checkbox"> 整列完全相同才去重（{{ rows.length - uniqueRows.length }} 筆重複）</label>
      <section class="import-block">
        <header>欄位</header>
        <div class="import-fields">
          <div v-for="(field, index) in fields" :key="index" class="import-field">
            <input v-model="field.label" class="form-control form-control-sm" required maxlength="200" aria-label="顯示名稱">
            <select v-model="field.type" class="form-select form-select-sm" aria-label="類型" @change="useDistinctOptions(field, index)">
              <option v-for="type in fieldTypes" :key="type" :value="type">{{ fieldTypeNames[type] }}</option>
            </select>
            <label class="required-check"><input v-model="field.required" type="checkbox"> 必填</label>
            <button class="btn btn-sm btn-outline-danger" type="button" @click="removeField(index)">刪除</button>
            <select v-if="field.type === 'number'" v-model="field.numberMode" class="form-select form-select-sm wide" aria-label="數字格式">
              <option value="decimal">小數</option>
              <option value="integer">整數</option>
            </select>
            <input v-if="field.type === 'singleSelect'" v-model="field.optionsText" class="form-control form-control-sm wide" placeholder="選項，逗號分隔" aria-label="選項" required>
          </div>
        </div>
      </section>

      <section class="import-block">
        <header>
          資料列預覽
          <span class="import-check" :class="{ bad: issues.length }">格式檢查 {{ issues.length ? '未通過' : '通過' }}</span>
        </header>
        <ul v-if="issues.length" class="import-issues">
          <li v-for="(issue, index) in issues.slice(0, 4)" :key="index">{{ issue }}</li>
          <li v-if="issues.length > 4">還有 {{ issues.length - 4 }} 項。</li>
        </ul>
        <div class="import-grid">
          <table>
            <thead>
              <tr>
                <th v-for="(field, index) in fields" :key="index">{{ field.label || '未命名' }}</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="(row, rowIndex) in rows.slice(0, previewLimit)" :key="rowIndex">
                <td v-for="(_, columnIndex) in fields" :key="columnIndex">
                  <input v-model="row[columnIndex]" class="form-control form-control-sm" :aria-label="fields[columnIndex].label || '儲存格'">
                </td>
                <td>
                  <button class="btn btn-sm btn-outline-danger" type="button" :aria-label="`移除第 ${rowIndex + 1} 列`" @click="removeRow(rowIndex)">移除列</button>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
        <p v-if="rows.length > previewLimit" class="small text-secondary mt-2 mb-0">只列出前 {{ previewLimit }} 列，其餘 {{ rows.length - previewLimit }} 列照檔案匯入。</p>
        <button v-else class="btn btn-outline-secondary btn-sm mt-2" type="button" @click="addRow">＋ 新增一列</button>
      </section>
    </template>
    <div class="d-flex justify-content-end gap-2 mt-3">
      <button class="btn btn-link" type="button" @click="$emit('close')">取消</button>
      <button class="btn btn-mint" type="submit" :disabled="busy || !fields.length || issues.length > 0">建立資料表</button>
    </div>
  </fieldset>
  <div v-if="uncertain" class="alert alert-warning" role="alert">
    <p>尚未確認這次匯入結果。原送出內容已保留，請先重試確認，避免重複建立；關閉或重新整理會失去這份重試資料。</p>
    <button type="button" class="btn btn-mint" :disabled="busy" @click="submit">重試確認匯入結果</button>
  </div>
  </form>
</template>
