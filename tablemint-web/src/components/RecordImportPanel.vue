<script setup>
import { computed, ref, watch } from 'vue';
import { api, apiUpload } from '../api';
import { fieldTypeLabel, showToast } from '../store';
import { autoMatch, errorLines, importableFields } from '../rowImport';
import { createTransferRetry } from '../transferRetry';
import SidePanel from './SidePanel.vue';

// 把 Excel／CSV 的資料加到這張表：選檔 → 依名稱自動對欄位（可改）→ 後端先檢查全部列 → 匯入（同一交易）。
const props = defineProps({ table: { type: Object, required: true } });
const emit = defineEmits(['close', 'imported']);
const sheets = ref([]), sheetIndex = ref(0), mapping = ref([]);
const reading = ref(false), checking = ref(false), busy = ref(false);
const error = ref(''), problems = ref([]), ready = ref(0);
const retry = createTransferRetry(), uncertain = ref(false);
const fields = computed(() => importableFields(props.table));
const sheet = computed(() => sheets.value[sheetIndex.value] || null);
const headers = computed(() => sheet.value?.fields.map(field => field.label) || []);
const mappedCount = computed(() => mapping.value.filter(Boolean).length);
const sample = index => sheet.value?.rows.find(row => String(row[index] ?? '').trim())?.[index] ?? '';
const missingRequired = computed(() => fields.value.filter(field => field.required && !mapping.value.includes(field.id)).map(field => field.label));

async function choose(event) {
  const file = event.target.files?.[0];
  event.target.value = '';
  if (!file || reading.value || busy.value) return;
  reading.value = true; error.value = ''; problems.value = []; ready.value = 0;
  try {
    sheets.value = await apiUpload(`/api/tables/${props.table.id}/import-rows/file`, file);
    sheetIndex.value = 0;
    mapping.value = autoMatch(headers.value, fields.value);
  } catch (caught) { error.value = caught.message; sheets.value = []; }
  finally { reading.value = false; }
}
watch(sheetIndex, () => { mapping.value = autoMatch(headers.value, fields.value); });

function body(dryRun) {
  return { fieldIds: mapping.value.map(id => id || null), rows: sheet.value.rows, dryRun };
}
// 對應改了就重新檢查（不寫入）；序號排除舊回應。
let seq = 0, timer = 0;
async function check() {
  const current = ++seq;
  problems.value = []; ready.value = 0; error.value = '';
  if (!sheet.value || !mappedCount.value) return;
  checking.value = true;
  try {
    const result = await api(`/api/tables/${props.table.id}/import-rows`, { method: 'POST', body: body(true) });
    if (current === seq) ready.value = result.rows;
  } catch (caught) {
    if (current !== seq) return;
    if (caught.body?.rows) problems.value = errorLines(caught.body.rows);
    else error.value = caught.message;
  } finally { if (current === seq) checking.value = false; }
}
watch([mapping, sheet], () => { window.clearTimeout(timer); timer = window.setTimeout(check, 200); }, { deep: true });

async function submit() {
  if (busy.value || (!ready.value && !uncertain.value)) return;
  busy.value = true; error.value = '';
  try {
    const result = await api(`/api/tables/${props.table.id}/import-rows`, { method: 'POST', body: retry.body || retry.prepare(body(false)) });
    retry.success(); uncertain.value = false;
    showToast(result.created == null ? '這次匯入先前已完成' : `已匯入 ${result.created} 筆`);
    emit('imported');
    emit('close');
  } catch (caught) {
    uncertain.value = retry.failure(caught);
    if (caught.body?.rows) problems.value = errorLines(caught.body.rows);
    error.value = caught.message;
  } finally { busy.value = false; }
}
function used(fieldId, index) { return mapping.value.some((id, other) => other !== index && id === fieldId); }
</script>

<template>
  <SidePanel :title="`匯入資料到「${table.name}」`" wide @close="!busy && emit('close')">
    <fieldset :disabled="busy || uncertain">
      <label class="file-picker">
        <input type="file" accept=".xlsx,.csv" :disabled="reading" aria-label="選擇 Excel 或 CSV 檔" @change="choose">
        <span class="file-picker-button">選擇檔案</span>
        <span class="file-picker-name" :class="{ chosen: sheet }">{{ sheet ? `${sheet.suggestedName}（${sheet.rows.length} 列）` : 'Excel（.xlsx）或 CSV' }}</span>
      </label>
      <p v-if="reading" role="status">讀取檔案中…</p>
      <label v-if="sheets.length > 1" class="field-inline-row mt-2">
        <span class="small text-secondary">工作表</span>
        <select v-model="sheetIndex" class="form-select form-select-sm" aria-label="工作表">
          <option v-for="(item, index) in sheets" :key="index" :value="index">{{ item.suggestedName }}</option>
        </select>
      </label>

      <table v-if="sheet" class="import-map mt-3">
        <thead><tr><th>檔案裡的欄</th><th>例如</th><th>放進</th></tr></thead>
        <tbody>
          <tr v-for="(header, index) in headers" :key="index">
            <td>{{ header }}</td>
            <td class="text-secondary">{{ sample(index) }}</td>
            <td>
              <select v-model="mapping[index]" class="form-select form-select-sm" :aria-label="`「${header}」放進哪個欄位`">
                <option :value="null">不匯入</option>
                <option v-for="field in fields" :key="field.id" :value="field.id" :disabled="used(field.id, index)">{{ field.label }}（{{ fieldTypeLabel(field) }}）</option>
              </select>
            </td>
          </tr>
        </tbody>
      </table>
    </fieldset>

    <template v-if="sheet">
      <p v-if="!mappedCount" class="small text-secondary mt-2">至少選一欄要放進哪個欄位。</p>
      <p v-else-if="checking" class="small text-secondary mt-2" role="status">檢查資料中…</p>
      <p v-else-if="missingRequired.length && !problems.length && !ready" class="small text-danger mt-2">{{ missingRequired.join('、') }}是必填，沒有對應的欄。</p>
      <div v-if="problems.length" class="alert alert-danger mt-2" role="alert">
        <p class="mb-1">{{ problems.length }} 個格子要先改，改好檔案再選一次：</p>
        <ul class="mb-0"><li v-for="line in problems.slice(0, 10)" :key="line">{{ line }}</li></ul>
        <p v-if="problems.length > 10" class="mb-0">還有 {{ problems.length - 10 }} 個。</p>
      </div>
      <p v-else-if="ready" class="mt-2" role="status">{{ ready }} 筆可以匯入</p>
    </template>
    <p v-if="error" class="text-danger" role="alert">{{ error }}</p>
    <div v-if="uncertain" class="alert alert-warning" role="alert">
      <p>不確定有沒有匯入成功。按「重試」會用同一份內容確認，不會重複匯入。</p>
    </div>

    <div class="d-flex justify-content-end gap-2 mt-3">
      <button class="btn btn-link" type="button" :disabled="busy" @click="emit('close')">取消</button>
      <button class="btn btn-mint" type="button" :disabled="busy || (!uncertain && (!ready || checking || problems.length > 0))" @click="submit">
        {{ busy ? '匯入中…' : uncertain ? '重試' : ready ? `匯入 ${ready} 筆` : '匯入' }}
      </button>
    </div>
  </SidePanel>
</template>
