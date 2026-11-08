<script setup>
import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { api } from '../api';
import { confirmAction, store } from '../store';
import { operators, operatorNames } from '../viewQuery';
import { filterFields, groupFields, newWidget, sizeNames, suggestTitle, valueFields, widgetPayload } from '../dashboard';
import SidePanel from './SidePanel.vue';
import DashboardWidget from './DashboardWidget.vue';

// 新增或修改一個元件。這裡只改儀表板草稿，按「儲存儀表板」才會寫入伺服器。
const props = defineProps({ widget: { type: Object, default: null }, defaultTableId: { type: String, default: '' } });
const emit = defineEmits(['apply', 'close']);
// 新元件預設沿用上一個元件的資料表，連續加同一張表的數字時不必每次重選。
const initial = props.widget ? JSON.parse(JSON.stringify(props.widget)) : newWidget('kpi', store.tables.find(t => t.id === props.defaultTableId) || store.tables[0]);
const draft = ref(initial);
const baseline = JSON.stringify(initial);
const table = computed(() => store.tables.find(t => t.id === draft.value.tableId) || null);
const fields = computed(() => filterFields(table.value));
const field = id => fields.value.find(f => f.id === id);
const numeric = computed(() => valueFields(table.value));
const groups = computed(() => groupFields(table.value));
const check = computed(() => { try { return { payload: widgetPayload(draft.value, table.value) }; } catch (error) { return { error: error.message }; } });
const preview = ref(null), previewBusy = ref(false), previewError = ref('');
let seq = 0, timer;

function changeTable() {
  draft.value.filters = []; draft.value.valueFieldId = null;
  draft.value.groupFieldId = draft.value.type === 'bar' ? newWidget('bar', table.value).groupFieldId : null;
  if (draft.value.metric !== 'count' && !numeric.value.length) draft.value.metric = 'count';
}
function changeType(type) {
  draft.value.type = type;
  draft.value.groupFieldId = type === 'bar' ? newWidget('bar', table.value).groupFieldId : null;
  draft.value.size = type === 'bar' ? 'medium' : 'small';
}
function changeMetric() {
  if (draft.value.metric === 'count') draft.value.valueFieldId = null;
  else if (!numeric.value.some(f => f.id === draft.value.valueFieldId)) draft.value.valueFieldId = numeric.value[0]?.id || null;
}

watch(() => JSON.stringify(check.value.payload || null), key => {
  ++seq; clearTimeout(timer); preview.value = null; previewError.value = '';
  if (key === 'null') { previewBusy.value = false; return; }
  previewBusy.value = true;
  const current = seq;
  timer = setTimeout(async () => {
    try {
      const [result] = await api('/api/dashboards/data', { method: 'POST', body: { widgets: [JSON.parse(key)] } });
      if (current === seq) preview.value = result;
    } catch (error) { if (current === seq) previewError.value = error.message; }
    finally { if (current === seq) previewBusy.value = false; }
  }, 250);
}, { immediate: true });
onBeforeUnmount(() => { ++seq; clearTimeout(timer); });

function apply() {
  if (check.value.error) return;
  emit('apply', check.value.payload);
}
async function requestClose() {
  if (JSON.stringify(draft.value) !== baseline && !await confirmAction('放棄這個元件的修改？', '儀表板上的其他內容不受影響。', '放棄修改')) return;
  emit('close');
}
defineExpose({ requestClose });
</script>
<template>
  <SidePanel :title="widget ? '修改元件' : '新增元件'" wide :suspended="!!store.confirm" @close="requestClose">
    <form class="dash-editor" @submit.prevent="apply">
      <fieldset class="dash-editor-type">
        <legend>元件類型</legend>
        <label for="dash-type-kpi"><input id="dash-type-kpi" type="radio" name="dash-type" value="kpi" :checked="draft.type === 'kpi'" @change="changeType('kpi')"> 數字卡（一個總數）</label>
        <label for="dash-type-bar"><input id="dash-type-bar" type="radio" name="dash-type" value="bar" :checked="draft.type === 'bar'" @change="changeType('bar')"> 長條圖（依欄位分組比較）</label>
      </fieldset>
      <label class="form-field">資料表
        <select v-model="draft.tableId" class="form-select" @change="changeTable">
          <option value="" disabled>請選擇</option>
          <option v-for="t in store.tables" :key="t.id" :value="t.id">{{ t.name }}</option>
        </select>
      </label>
      <div class="dash-editor-row">
        <label class="form-field">計算方式
          <select v-model="draft.metric" class="form-select" @change="changeMetric">
            <option value="count">筆數</option>
            <option value="sum" :disabled="!numeric.length">加總</option>
            <option value="avg" :disabled="!numeric.length">平均</option>
          </select>
        </label>
        <label v-if="draft.metric !== 'count'" class="form-field">數值欄位
          <select v-model="draft.valueFieldId" class="form-select"><option v-for="f in numeric" :key="f.id" :value="f.id">{{ f.label }}</option></select>
        </label>
        <label v-if="draft.type === 'bar'" class="form-field">分組欄位
          <select v-model="draft.groupFieldId" class="form-select">
            <option :value="null" disabled>請選擇</option>
            <option v-for="f in groups" :key="f.id" :value="f.id">{{ f.label }}</option>
          </select>
        </label>
      </div>
      <p v-if="table && !numeric.length" class="small text-secondary mb-0">這張表沒有數字或公式欄位，只能計算筆數。</p>
      <p v-if="draft.type === 'bar' && table && !groups.length" class="small text-danger mb-0">這張表沒有可分組的文字、單選、日期或連結欄位。</p>

      <fieldset class="dash-editor-filters">
        <legend>只計算符合這些條件的資料（全部都要符合）</legend>
        <div v-for="(filter, i) in draft.filters" :key="i" class="d-flex gap-2 mb-2 view-filter">
          <select v-model="filter.fieldId" aria-label="篩選欄位" class="form-select" @change="filter.operator = 'eq'; filter.value = ''"><option v-for="f in fields" :key="f.id" :value="f.id">{{ f.label }}</option></select>
          <select v-model="filter.operator" aria-label="比較方式" class="form-select"><option v-for="op in operators(field(filter.fieldId))" :key="op" :value="op">{{ operatorNames[op] }}</option></select>
          <template v-if="!['empty', 'notEmpty'].includes(filter.operator)">
            <select v-if="field(filter.fieldId)?.type === 'singleSelect'" v-model="filter.value" aria-label="篩選值" class="form-select"><option v-for="o in field(filter.fieldId).options" :key="o.value" :value="o.value">{{ o.label }}</option></select>
            <input v-else v-model="filter.value" aria-label="篩選值" class="form-control" :type="field(filter.fieldId)?.type === 'date' ? 'date' : ['number','formula'].includes(field(filter.fieldId)?.type) ? 'number' : 'text'" :placeholder="field(filter.fieldId)?.type === 'link' ? '連結資料的 Id' : '比較值'">
          </template>
          <button class="btn btn-outline-secondary flex-shrink-0 text-nowrap" type="button" :aria-label="`移除第 ${i + 1} 個條件`" @click="draft.filters.splice(i, 1)">移除</button>
        </div>
        <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!fields.length || draft.filters.length >= 20" @click="draft.filters.push({ fieldId: fields[0].id, operator: 'eq', value: '' })">新增篩選條件</button>
      </fieldset>

      <div class="dash-editor-row">
        <label class="form-field dash-editor-title">標題
          <input v-model="draft.title" class="form-control" maxlength="100" :placeholder="suggestTitle(draft, table) || '例如：未完成工單'">
        </label>
        <label class="form-field">大小
          <select v-model="draft.size" class="form-select"><option v-for="(name, key) in sizeNames" :key="key" :value="key">{{ name }}</option></select>
        </label>
      </div>

      <section class="dash-editor-preview" aria-label="預覽">
        <h3 class="h6">預覽（目前全部資料的計算結果）</h3>
        <p v-if="check.error" class="text-danger small mb-0" role="alert">{{ check.error }}</p>
        <p v-else-if="previewError" class="text-danger small mb-0" role="alert">預覽失敗：{{ previewError }}</p>
        <DashboardWidget v-else :widget="check.payload" :table="table" :result="preview" :loading="previewBusy" />
      </section>

      <div class="dash-editor-footer">
        <button type="button" class="btn btn-link" @click="requestClose">取消</button>
        <button type="submit" class="btn btn-mint" :disabled="!!check.error">{{ widget ? '套用修改' : '加到儀表板' }}</button>
      </div>
      <p class="small text-secondary mb-0">套用後還需要按「儲存儀表板」，其他成員才會看到。</p>
    </form>
  </SidePanel>
</template>
