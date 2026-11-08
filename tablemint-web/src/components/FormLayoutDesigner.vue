<script setup>
import { computed, ref, watch } from 'vue';
import { api } from '../api';
import { useDraftGuard } from '../useDraftGuard';
import {
  CONDITION_OPERATORS, canBeConditionSource, conditionText, layoutItems, layoutPayload, layoutProblems,
  moveLayout, needsValue, supportsDefault,
} from '../formLayout';
import RecordForm from './RecordForm.vue';

const props = defineProps({ table: { type: Object, required: true } });
const emit = defineEmits(['saved']);
const items = ref([]);
const version = ref(0);
const busy = ref(false);
const message = ref('');
const conflict = ref(false);
const dragged = ref(-1);
const openSettings = ref(null);
const draftGuard = useDraftGuard(() => JSON.stringify(layoutPayload(items.value)), busy);
defineExpose(draftGuard);
function load(table) {
  items.value = layoutItems(table);
  version.value = table.version;
  openSettings.value = null;
}
watch(() => props.table.id, () => {
  load(props.table);
  message.value = '';
  conflict.value = false;
  draftGuard.markSaved();
}, { immediate: true });
watch(() => props.table.version, () => {
  if (busy.value || draftGuard.hasDraft()) return;
  load(props.table);
  draftGuard.markSaved();
});
const payload = computed(() => layoutPayload(items.value));
const preview = computed(() => ({ ...props.table, formLayout: payload.value }));
// 預設值或群組預設收合改了就重建試填表單，讓預覽呈現開表單時的樣子。
const previewKey = computed(() => `${props.table.id}:${JSON.stringify(payload.value.map(i => [i.defaultValue, i.defaultToday, !!i.collapsed]))}`);
const problems = computed(() => layoutProblems(props.table, items.value));
function problemsAt(index) { return problems.value.filter(p => p.index === index); }

function itemKey(item, index) { return item.fieldId || `heading-${index}`; }
function move(from, to) {
  const key = openSettings.value;
  items.value = moveLayout(items.value, from, to);
  openSettings.value = key;
}
function drop(index) {
  if (dragged.value >= 0) move(dragged.value, index);
  dragged.value = -1;
}
function toggleSettings(item, index) {
  const key = itemKey(item, index);
  openSettings.value = openSettings.value === key ? null : key;
}
function addGroup() {
  items.value.push({ title: '新群組', width: 2, visibleWhen: null, collapsed: false });
  openSettings.value = null;
}
function removeGroup(index) {
  items.value.splice(index, 1);
  openSettings.value = null;
}

function sources(index) {
  return items.value.slice(0, index).filter(item => item.fieldId && canBeConditionSource(item.field)).map(item => item.field);
}
function sourceOf(item) { return props.table.fields.find(f => f.id === item.visibleWhen?.fieldId); }
function setSource(item, fieldId) {
  item.visibleWhen = fieldId ? { fieldId, operator: 'equals', value: '' } : null;
  const source = sourceOf(item);
  if (source?.type === 'link' && item.visibleWhen) item.visibleWhen.operator = 'filled';
}
function setOperator(item, operator) {
  item.visibleWhen = needsValue(operator)
    ? { fieldId: item.visibleWhen.fieldId, operator, value: item.visibleWhen.value ?? '' }
    : { fieldId: item.visibleWhen.fieldId, operator };
}
function operatorsFor(source) {
  return source?.type === 'link' ? CONDITION_OPERATORS.filter(o => !needsValue(o.value)) : CONDITION_OPERATORS;
}

function dateMode(item) { return item.defaultToday ? 'today' : item.defaultValue != null ? 'fixed' : ''; }
function setDateMode(item, mode) {
  item.defaultToday = mode === 'today';
  item.defaultValue = mode === 'fixed' ? (item.defaultValue || '') : null;
}
function defaultText(item) {
  if (item.defaultToday) return '今天';
  if (item.defaultValue === null || item.defaultValue === undefined || item.defaultValue === '') return '';
  if (item.field.type === 'singleSelect') return item.field.options?.find(o => o.value === item.defaultValue)?.label ?? item.defaultValue;
  return String(item.defaultValue);
}
function inputType(field) { return field.type === 'number' ? 'number' : field.type === 'date' ? 'date' : 'text'; }

async function reload() {
  busy.value = true;
  try {
    const latest = await api(`/api/tables/${props.table.id}`);
    load(latest);
    emit('saved', latest);
    conflict.value = false;
    draftGuard.markSaved();
    message.value = '已載入最新表單設定。';
  } catch (error) { message.value = error.message; }
  finally { busy.value = false; }
}
async function save() {
  if (busy.value || problems.value.length) return;
  busy.value = true;
  message.value = '';
  try {
    const table = await api(`/api/tables/${props.table.id}/form-layout`, {
      method: 'PUT', body: { items: payload.value, expectedVersion: version.value },
    });
    version.value = table.version;
    emit('saved', table);
    draftGuard.markSaved();
    message.value = '表單設定已儲存。';
    conflict.value = false;
  } catch (error) {
    conflict.value = error.status === 409;
    message.value = conflict.value ? '表單設定已被其他人修改。你的草稿仍保留；可先記下修改，再載入最新設定。' : error.message;
  } finally { busy.value = false; }
}
</script>

<template>
  <section class="layout-designer">
    <details class="context-help">
      <summary>表單設定說明</summary>
      <p>拖拉或用上下按鈕排序；每個欄位可選「半列」或「整列」寬，手機一律排成整列。按「設定」可讓欄位或群組只在條件成立時顯示，並設定新增資料時的預設值。</p>
      <p>群組是一個標題到下一個標題之間的欄位，可預設收合。被條件隱藏的欄位不檢查必填，已填的值會保留。預設值也會套用在格線新增列與子表格；匯入不套用。條件只能用排在前面的欄位。</p>
    </details>
    <div v-if="message" role="status" class="alert" :class="conflict ? 'alert-warning' : 'alert-info'">{{ message }}</div>
    <button v-if="conflict" type="button" class="btn btn-outline-secondary mb-3" :disabled="busy" @click="reload">放棄草稿並載入最新設定</button>
    <div class="layout-columns">
      <div>
        <h3 class="h6">編輯表單</h3>
        <fieldset :disabled="busy">
          <div class="layout-grid">
            <div v-for="(item, index) in items" :key="itemKey(item, index)"
              class="layout-card" :class="{ wide: item.width === 2, heading: !item.fieldId, invalid: problemsAt(index).length }"
              :draggable="!busy && openSettings !== itemKey(item, index)"
              @dragstart="dragged = index" @dragend="dragged = -1" @dragover.prevent @drop.prevent="drop(index)">
              <strong v-if="item.fieldId">{{ item.field.label }}</strong>
              <input v-else v-model="item.title" class="form-control" aria-label="群組名稱" maxlength="200" placeholder="群組名稱">
              <div class="d-flex flex-wrap gap-1 mt-2">
                <select v-if="item.fieldId" v-model.number="item.width" class="form-select form-select-sm w-auto" :aria-label="`${item.field.label}寬度`">
                  <option :value="1">半列</option><option :value="2">整列</option>
                </select>
                <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="index === 0" aria-label="往上移" @click="move(index, index - 1)">↑</button>
                <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="index === items.length - 1" aria-label="往下移" @click="move(index, index + 1)">↓</button>
                <button type="button" class="btn btn-sm btn-outline-secondary"
                  :aria-expanded="String(openSettings === itemKey(item, index))"
                  :aria-label="`${item.fieldId ? item.field.label : item.title || '群組'}設定`"
                  @click="toggleSettings(item, index)">設定</button>
                <button v-if="!item.fieldId" type="button" class="btn btn-sm btn-outline-danger" @click="removeGroup(index)">移除群組</button>
              </div>
              <ul v-if="item.visibleWhen || (item.fieldId && defaultText(item)) || item.collapsed" class="layout-tags">
                <li v-if="item.visibleWhen">顯示條件：{{ conditionText(table, item.visibleWhen) }}</li>
                <li v-if="item.fieldId && defaultText(item)">預設：{{ defaultText(item) }}</li>
                <li v-if="item.collapsed">預設收合</li>
              </ul>
              <p v-for="problem in problemsAt(index)" :key="problem.message" class="text-danger small mb-0 mt-1">⚠ {{ problem.message }}</p>

              <div v-if="openSettings === itemKey(item, index)" class="layout-settings">
                <div class="setting-row">
                  <label class="setting-label" :for="`cond-${index}`">何時顯示</label>
                  <select :id="`cond-${index}`" class="form-select form-select-sm" :value="item.visibleWhen?.fieldId || ''" @change="setSource(item, $event.target.value)">
                    <option value="">一律顯示</option>
                    <option v-for="source in sources(index)" :key="source.id" :value="source.id">當「{{ source.label }}」…</option>
                  </select>
                  <template v-if="item.visibleWhen && sourceOf(item)">
                    <select class="form-select form-select-sm" aria-label="條件" :value="item.visibleWhen.operator" @change="setOperator(item, $event.target.value)">
                      <option v-for="op in operatorsFor(sourceOf(item))" :key="op.value" :value="op.value">{{ op.label }}</option>
                    </select>
                    <template v-if="needsValue(item.visibleWhen.operator)">
                      <select v-if="sourceOf(item).type === 'singleSelect'" v-model="item.visibleWhen.value" class="form-select form-select-sm" aria-label="條件的值">
                        <option value="">請選擇</option>
                        <option v-for="option in sourceOf(item).options" :key="option.value" :value="option.value">{{ option.label }}</option>
                      </select>
                      <input v-else v-model="item.visibleWhen.value" class="form-control form-control-sm" :type="inputType(sourceOf(item))" aria-label="條件的值" maxlength="200">
                    </template>
                  </template>
                  <p v-if="!sources(index).length" class="small text-muted mb-0 w-100">前面還沒有可當條件的欄位；把條件欄位移到這個項目上方即可選擇。</p>
                </div>

                <div v-if="item.fieldId && supportsDefault(item.field)" class="setting-row">
                  <label class="setting-label" :for="`default-${index}`">新增時預設</label>
                  <template v-if="item.field.type === 'date'">
                    <select :id="`default-${index}`" class="form-select form-select-sm" :value="dateMode(item)" @change="setDateMode(item, $event.target.value)">
                      <option value="">不預設</option><option value="today">今天</option><option value="fixed">指定日期</option>
                    </select>
                    <input v-if="dateMode(item) === 'fixed'" v-model="item.defaultValue" type="date" class="form-control form-control-sm" aria-label="指定預設日期">
                  </template>
                  <select v-else-if="item.field.type === 'singleSelect'" :id="`default-${index}`" v-model="item.defaultValue" class="form-select form-select-sm">
                    <option :value="null">不預設</option>
                    <option v-for="option in item.field.options.filter(o => o.isActive || o.value === item.defaultValue)" :key="option.value" :value="option.value">{{ option.label }}</option>
                  </select>
                  <input v-else-if="item.field.type === 'number'" :id="`default-${index}`" v-model.number="item.defaultValue" type="number" step="any" class="form-control form-control-sm" placeholder="不預設">
                  <input v-else :id="`default-${index}`" v-model="item.defaultValue" class="form-control form-control-sm" placeholder="不預設" maxlength="10000">
                </div>
                <p v-else-if="item.fieldId" class="small text-muted mb-0">這種欄位不能設定預設值。</p>

                <div v-if="!item.fieldId" class="form-check">
                  <input :id="`collapsed-${index}`" v-model="item.collapsed" class="form-check-input" type="checkbox">
                  <label class="form-check-label" :for="`collapsed-${index}`">打開表單時先收合這個群組</label>
                </div>
              </div>
            </div>
          </div>
          <div class="d-flex flex-wrap align-items-center gap-2 mt-3">
            <button type="button" class="btn btn-outline-secondary" @click="addGroup">新增群組</button>
            <button type="button" class="btn btn-mint" :disabled="conflict || problems.length > 0" @click="save">{{ busy ? '儲存中…' : '儲存表單設定' }}</button>
            <span v-if="problems.length" class="small text-danger">有 {{ problems.length }} 個設定需要修正才能儲存</span>
          </div>
        </fieldset>
      </div>
      <div class="layout-preview">
        <h3 class="h6">即時預覽 <span class="small text-muted fw-normal">（可試填看看條件效果，不會儲存）</span></h3>
        <RecordForm :key="previewKey" :table="preview" preview />
      </div>
    </div>
  </section>
</template>

<style scoped>
.layout-columns { display: grid; grid-template-columns: 1fr 1fr; gap: 24px; }
.layout-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
.layout-card { padding: 12px; border: 1px solid var(--line, #cedbd6); border-radius: 8px; background: #fff; cursor: grab; min-width: 0; }
.layout-card.heading { background: var(--mint-soft, #eef7f3); }
.layout-card.invalid { border-color: var(--danger, #c0392b); }
.wide { grid-column: 1 / -1; }
.layout-tags { list-style: none; padding: 0; margin: 8px 0 0; display: flex; flex-wrap: wrap; gap: 4px; }
.layout-tags li { font-size: 12px; padding: 2px 8px; border-radius: 999px; background: #f1f4f3; color: var(--ink); }
.layout-settings { margin-top: 12px; padding-top: 12px; border-top: 1px dashed var(--line, #cedbd6); display: grid; gap: 12px; cursor: default; }
.setting-row { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; }
.setting-row .form-select, .setting-row .form-control { width: auto; max-width: 100%; flex: 1 1 140px; }
.setting-label { font-size: 14px; font-weight: 600; flex: 0 0 88px; }
/* 半列卡片展開設定時不改變寬度（避免卡片跳位），標籤改放在上一行。 */
.layout-card:not(.wide) .setting-label { flex-basis: 100%; }
.layout-preview { background: #f7faf8; padding: 16px; border-radius: 8px; min-width: 0; }
@media (max-width: 1000px) { .layout-columns { grid-template-columns: 1fr; } }
@media (max-width: 560px) { .layout-grid { grid-template-columns: 1fr; } .setting-label { flex-basis: 100%; } }
</style>
