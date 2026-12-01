<script setup>
import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { api } from '../api';
import { confirmAction, store } from '../store';
import { operators, operatorNames } from '../viewQuery';
import LinkPicker from './LinkPicker.vue';
import {
  actionFields, chartTypes, columnKey, defaultColumnLabel, detailLinks, filterFields, followLinks, groupFields, linkedChoices, linkedColumnDefs, listColumns, listEntries,
  approvalStateNames, INBOX_SOURCE, MAX_UNIT, MONTH_START, MAX_ACTION_LABEL, MAX_ACTIONS, MAX_HIGHLIGHTS, MAX_LABEL, MAX_LINKED_COLUMNS, newId, newWidget, numericEntries, sizeNames, suggestTitle, TODAY, typeNames, valueFields, widgetPayload,
} from '../dashboard';
import SidePanel from './SidePanel.vue';
import RuleValueInput from './RuleValueInput.vue';
import { mappingSources, sourceFieldsFor, suggestMappings, writableTarget } from '../flowDiagram';
import DashboardWidget from './DashboardWidget.vue';
import ListBlock from './ListBlock.vue';

// 新增或修改一個區塊；按下後由頁面直接保存。widgets：同頁的其他區塊（選「跟著哪個清單」）。
const props = defineProps({
  widget: { type: Object, default: null }, widgets: { type: Array, default: () => [] },
  defaultTableId: { type: String, default: '' }, saving: Boolean,
});
const emit = defineEmits(['apply', 'close']);
// 新區塊預設沿用上一個區塊的資料表，連續加同一張表時不必每次重選。
const copy = props.widget ? JSON.parse(JSON.stringify(props.widget)) : null;
const initial = copy
  ? { ...copy, filters: copy.filters || [], sorts: copy.sorts || [], visibleFieldIds: copy.visibleFieldIds || [], followWidgetId: copy.followWidgetId || null, followFieldId: copy.followFieldId || null, alert: !!copy.alert,
    detailMode: copy.type === 'detail' ? copy.detailMode || 'form' : null, labels: copy.labels || [],
    highlights: (copy.highlights || []).map(h => ({ ...h, threshold: h.threshold ?? '' })),
    actions: (copy.actions || []).map(a => a.kind === 'create' ? { ...a, create: { tableId: a.create?.tableId || '', values: (a.create?.values || []).map(m => ({ value: '', sourceFieldId: '', ...m })) } } : a),
    source: copy.source || null, unit: copy.unit || '', newestFirst: !!copy.newestFirst, emptyText: copy.emptyText || '', rowLimit: copy.rowLimit || '', groupBy: copy.groupBy || null, approvalStates: copy.approvalStates || [],
    // 已刪除的連結欄或對方欄位不留在草稿裡（畫面上也勾不掉它）。
    linkedColumns: linkedColumnDefs(copy, store.tables.find(t => t.id === copy.tableId), store.tables).map(d => ({ linkFieldId: d.link.id, fieldId: d.field.id })) }
  : newWidget('kpi', store.tables.find(t => t.id === props.defaultTableId) || store.tables[0]);
const draft = ref(initial);
const baseline = JSON.stringify(initial);
const table = computed(() => store.tables.find(t => t.id === draft.value.tableId) || null);
const fields = computed(() => filterFields(table.value));
const activeFields = computed(() => (table.value?.fields || []).filter(f => f.isActive));
const field = id => fields.value.find(f => f.id === id);
const numeric = computed(() => valueFields(table.value));
const groups = computed(() => groupFields(table.value));
const isChart = computed(() => chartTypes.includes(draft.value.type));

// 可以跟著的清單：同頁、不是自己、也不是跟著自己的（避免繞一圈）。
function followersOf(id) {
  const direct = props.widgets.filter(w => w.followWidgetId === id);
  return direct.flatMap(w => [w.id, ...followersOf(w.id)]);
}
const lists = computed(() => {
  const excluded = new Set([draft.value.id, ...followersOf(draft.value.id)]);
  return props.widgets.filter(w => w.type === 'list' && !excluded.has(w.id));
});
const followed = computed(() => props.widgets.find(w => w.id === draft.value.followWidgetId) || null);
const followedTable = computed(() => store.tables.find(t => t.id === followed.value?.tableId) || null);
const links = computed(() => followLinks(table.value, followed.value?.tableId));
const forPayload = computed(() => ({ ...draft.value, followTableId: followed.value?.tableId }));
const check = computed(() => { try { return { payload: widgetPayload(forPayload.value, table.value, store.tables) }; } catch (error) { return { error: error.message }; } });
// 這個區塊目前顯示的欄（欄名可以改短；清單的數字欄可以標色）。
const summary = computed(() => draft.value.type === 'detail' && draft.value.detailMode === 'summary');
const shownEntries = computed(() => {
  if (draft.value.type === 'list') return listEntries(draft.value, table.value, store.tables);
  if (summary.value) return (draft.value.visibleFieldIds || []).map(id => activeFields.value.find(f => f.id === id)).filter(Boolean).map(field => ({ key: field.id, field }));
  return [];
});
const numberEntries = computed(() => numericEntries(shownEntries.value));
// 標色可以選數字欄，或日期欄（和今天比）。
const ruleEntries = computed(() => [...numberEntries.value, ...shownEntries.value.filter(entry => entry.field.type === 'date')]);
const isDateKey = key => shownEntries.value.some(entry => columnKey(entry) === key && entry.field.type === 'date');
const labelOf = key => (draft.value.labels || []).find(l => l.key === key)?.label || '';
function setLabel(key, value) {
  const rest = (draft.value.labels || []).filter(l => l.key !== key);
  draft.value.labels = value ? [...rest, { key, label: value }] : rest;
}
function addHighlight() {
  const [first, second] = numberEntries.value;
  const rule = first ? { key: columnKey(first), operator: 'gt', compareKey: second ? columnKey(second) : null, threshold: second ? '' : 0 }
    : { key: columnKey(ruleEntries.value[0]), operator: 'lt', compareKey: null, threshold: '' };
  draft.value.highlights = [...(draft.value.highlights || []), rule];
}
function setCompare(rule, value) { if (value === '') { rule.compareKey = null; rule.threshold = 0; } else { rule.compareKey = value; rule.threshold = ''; } }
const selectFields = computed(() => actionFields(table.value));
const optionsOf = fieldId => (selectFields.value.find(f => f.id === fieldId)?.options || []).filter(o => o.isActive);
function addAction() {
  const field = selectFields.value[0];
  draft.value.actions = [...(draft.value.actions || []), { id: newId(), label: '', fieldId: field?.id || '', value: optionsOf(field?.id)[0]?.value || '' }];
}
function changeActionField(action) { action.value = optionsOf(action.fieldId)[0]?.value || ''; }
// 新增一筆〔另一張表〕的按鈕：對應同規則的跨表新增（固定值、這筆的欄位、今天、連到這筆）。
const otherTables = computed(() => store.tables.filter(t => t.id !== draft.value.tableId));
const tableById = id => store.tables.find(t => t.id === id) || null;
const targetFields = create => (tableById(create.tableId)?.fields || []).filter(writableTarget);
const targetField = (create, id) => targetFields(create).find(f => f.id === id) || null;
function addCreateAction() {
  draft.value.actions = [...(draft.value.actions || []), { id: newId(), label: '', kind: 'create', fieldId: '', value: '', create: { tableId: '', values: [] } }];
}
function changeCreateTable(action) {
  const target = tableById(action.create.tableId);
  action.create.values = target && table.value ? suggestMappings(table.value, target).map(m => ({ value: '', sourceFieldId: '', ...m })) : [];
}
function addMapping(create) {
  const used = new Set(create.values.map(m => m.fieldId));
  const field = targetFields(create).find(f => !used.has(f.id));
  if (field) create.values.push({ fieldId: field.id, source: 'value', value: '', sourceFieldId: '' });
}
function changeSource(create, mapping) {
  mapping.value = '';
  mapping.sourceFieldId = mapping.source === 'field' ? sourceFieldsFor(table.value, targetField(create, mapping.fieldId))[0]?.id || '' : '';
}
// 數字卡的來源：資料表，或收件匣待確認的訊息數。
const inboxSource = computed(() => draft.value.type === 'kpi' && draft.value.source === INBOX_SOURCE);
const sourceValue = computed(() => inboxSource.value ? INBOX_SOURCE : draft.value.tableId);
function changeSourceTable(value) {
  if (value === INBOX_SOURCE) { draft.value.source = INBOX_SOURCE; draft.value.filters = []; draft.value.metric = 'count'; draft.value.valueFieldId = null; return; }
  draft.value.source = null; draft.value.tableId = value; changeTable();
}
const preview = ref(null), previewBusy = ref(false), previewError = ref('');
let seq = 0, timer;

function changeTable() {
  draft.value.filters = []; draft.value.valueFieldId = null; draft.value.sorts = [];
  draft.value.groupFieldId = draft.value.type === 'bar' ? newWidget('bar', table.value).groupFieldId : null;
  draft.value.visibleFieldIds = draft.value.type === 'list' ? listColumns(null, table.value).map(f => f.id) : [];
  draft.value.followFieldId = links.value[0]?.id || null;
  draft.value.linkedColumns = [];
  draft.value.labels = []; draft.value.highlights = []; draft.value.actions = [];
  if (draft.value.metric !== 'count' && !numeric.value.length) draft.value.metric = 'count';
  loadViews();
}
function changeType(type) {
  const fresh = newWidget(type, table.value);
  draft.value.type = type;
  draft.value.groupFieldId = fresh.groupFieldId;
  draft.value.size = fresh.size;
  if (type === 'list' && !draft.value.visibleFieldIds?.length) draft.value.visibleFieldIds = fresh.visibleFieldIds;
  if (chartTypes.includes(type)) { draft.value.followWidgetId = null; draft.value.followFieldId = null; draft.value.sorts = []; }
  else draft.value.metric = 'count';
  if (type !== 'kpi' && draft.value.source) { draft.value.source = null; if (!table.value) draft.value.tableId = store.tables[0]?.id || ''; }
  if (type === 'detail') {
    draft.value.filters = []; draft.value.sorts = []; draft.value.followFieldId = null; draft.value.linkedColumns = []; draft.value.highlights = [];
    draft.value.detailMode = draft.value.detailMode || 'summary';
    if (!draft.value.followWidgetId && lists.value.length) changeFollow(lists.value[0].id); else if (followed.value) { draft.value.tableId = followed.value.tableId; resetDetailFields(); }
  } else { draft.value.detailMode = null; if (type !== 'list') draft.value.actions = []; }
  if (type !== 'kpi') draft.value.unit = '';
}
// 明細換了要顯示的表：摘要的欄位回到預設（前幾個欄位），欄名與按鈕清掉。
function resetDetailFields() {
  draft.value.visibleFieldIds = listColumns(null, table.value).map(f => f.id);
  draft.value.labels = []; draft.value.actions = [];
}
function changeFollow(id) {
  draft.value.followWidgetId = id || null;
  if (draft.value.type === 'detail') {
    // 換清單時先回到「選的那筆」；要看那筆連到的資料再從下面選。
    if (followed.value) draft.value.tableId = followed.value.tableId;
    draft.value.followFieldId = null;
    resetDetailFields();
    return;
  }
  draft.value.followFieldId = id ? links.value[0]?.id || null : null;
}
// 明細顯示哪一筆：選的那筆，或那筆的某個連結欄連到的資料（例如品項的商品）。
const detailTargets = computed(() => detailLinks(followedTable.value));
function changeDetailTarget(linkId) {
  const link = detailTargets.value.find(f => f.id === linkId);
  draft.value.followFieldId = link?.id || null;
  draft.value.tableId = link ? link.linkedTableId : followed.value?.tableId || draft.value.tableId;
  resetDetailFields();
}
// 清單：連結帶來的欄位（不必先在資料表加帶入欄）。
const linkChoices = computed(() => linkedChoices(table.value, store.tables));
const hasLinked = (linkId, fieldId) => (draft.value.linkedColumns || []).some(c => c.linkFieldId === linkId && c.fieldId === fieldId);
function toggleLinked(linkId, fieldId, on) {
  const rest = (draft.value.linkedColumns || []).filter(c => !(c.linkFieldId === linkId && c.fieldId === fieldId));
  draft.value.linkedColumns = on ? [...rest, { linkFieldId: linkId, fieldId }] : rest;
}
function changeMetric() {
  if (draft.value.metric === 'count') draft.value.valueFieldId = null;
  else if (!numeric.value.some(f => f.id === draft.value.valueFieldId)) draft.value.valueFieldId = numeric.value[0]?.id || null;
}
// 勾選保留原本的順序（例如範本排好的撿貨單），新勾的接在最後；已刪除的欄位順便拿掉。
function toggleColumn(id, on) {
  const kept = (draft.value.visibleFieldIds || []).filter(item => item !== id && activeFields.value.some(f => f.id === item));
  draft.value.visibleFieldIds = on ? [...kept, id] : kept;
}

// 清單可以從這張表的共用檢視帶入篩選、排序與顯示欄位，之後仍可再改。
const views = ref([]);
async function loadViews() {
  views.value = [];
  if (draft.value.type !== 'list' || !draft.value.tableId) return;
  const tableId = draft.value.tableId;
  try { const list = await api(`/api/tables/${tableId}/views`); if (draft.value.tableId === tableId) views.value = list; } catch { /* 沒有檢視也能設定 */ }
}
watch(() => draft.value.type, loadViews, { immediate: true });
function useView(event) {
  const view = views.value.find(v => v.id === event.target.value);
  event.target.value = '';
  if (!view) return;
  const d = view.definition || {};
  draft.value.filters = (d.filters || []).map(f => ({ fieldId: f.fieldId, operator: f.operator, value: f.value ?? '' }));
  draft.value.sorts = (d.sorts || []).map(s => ({ ...s }));
  if (d.visibleFieldIds?.length) draft.value.visibleFieldIds = [...d.visibleFieldIds];
  if (!draft.value.title) draft.value.title = view.name;
}

watch(() => JSON.stringify(check.value.payload || null), key => {
  ++seq; clearTimeout(timer); preview.value = null; previewError.value = '';
  const payload = JSON.parse(key);
  if (!payload || !chartTypes.includes(payload.type)) { previewBusy.value = false; return; }
  previewBusy.value = true;
  const current = seq;
  timer = setTimeout(async () => {
    try {
      const [result] = await api('/api/dashboards/data', { method: 'POST', body: { widgets: [payload] } });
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
  if (JSON.stringify(draft.value) !== baseline && !await confirmAction('放棄這個區塊的修改？', '', '放棄修改')) return;
  emit('close');
}
defineExpose({ requestClose });
</script>
<template>
  <SidePanel :title="widget ? '修改區塊' : '新增區塊'" wide :suspended="!!store.confirm" @close="requestClose">
    <form class="dash-editor" @submit.prevent="apply">
      <fieldset class="dash-editor-type">
        <legend>類型</legend>
        <label v-for="(name, key) in typeNames" :key="key" :for="`dash-type-${key}`">
          <input :id="`dash-type-${key}`" type="radio" name="dash-type" :value="key" :checked="draft.type === key" @change="changeType(key)"> {{ name }}
        </label>
      </fieldset>

      <template v-if="draft.type === 'detail'">
        <p v-if="!lists.length" class="small text-danger mb-0">先在這頁加一個清單，明細會顯示清單選的那筆。</p>
        <label v-else class="form-field">跟著哪個清單
          <select class="form-select" :value="draft.followWidgetId || ''" @change="changeFollow($event.target.value)">
            <option v-for="w in lists" :key="w.id" :value="w.id">{{ w.title }}</option>
          </select>
        </label>
        <label v-if="lists.length && detailTargets.length" class="form-field">顯示
          <select class="form-select" :value="draft.followFieldId || ''" @change="changeDetailTarget($event.target.value)">
            <option value="">選的那筆{{ followedTable ? `（${followedTable.name}）` : '' }}</option>
            <option v-for="f in detailTargets" :key="f.id" :value="f.id">選的那筆的「{{ f.label }}」（{{ store.tables.find(t => t.id === f.linkedTableId)?.name || '' }}）</option>
          </select>
        </label>
        <fieldset v-if="lists.length" class="dash-editor-type">
          <legend>顯示方式</legend>
          <label for="dash-detail-summary"><input id="dash-detail-summary" v-model="draft.detailMode" type="radio" name="dash-detail-mode" value="summary"> 唯讀摘要（只顯示選定欄位，要改再點「修改」）</label>
          <label for="dash-detail-form"><input id="dash-detail-form" v-model="draft.detailMode" type="radio" name="dash-detail-mode" value="form"> 表單（直接修改）</label>
        </fieldset>
        <template v-if="summary">
          <fieldset class="dash-editor-columns">
            <legend>顯示欄位</legend>
            <label v-for="f in activeFields" :key="f.id" class="required-check">
              <input type="checkbox" :checked="draft.visibleFieldIds?.includes(f.id)" @change="toggleColumn(f.id, $event.target.checked)"> <span>{{ f.label }}</span>
            </label>
          </fieldset>
        </template>
      </template>

      <template v-else>
        <label class="form-field">{{ draft.type === 'kpi' ? '算什麼' : '資料表' }}
          <select class="form-select" :value="sourceValue" @change="changeSourceTable($event.target.value)">
            <option value="" disabled>請選擇</option>
            <option v-for="t in store.tables" :key="t.id" :value="t.id">{{ t.name }}</option>
            <option v-if="draft.type === 'kpi'" :value="INBOX_SOURCE">收件匣（待確認的訊息）</option>
          </select>
        </label>

        <div v-if="isChart && !inboxSource" class="dash-editor-row">
          <label class="form-field">計算方式
            <select v-model="draft.metric" class="form-select" @change="changeMetric">
              <option value="count">筆數</option>
              <option value="sum" :disabled="!numeric.length">合計</option>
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
          <label v-if="draft.type === 'bar' && groups.find(f => f.id === draft.groupFieldId)?.type === 'date'" class="required-check align-self-end">
            <input type="checkbox" :checked="draft.groupBy === 'month'" @change="draft.groupBy = $event.target.checked ? 'month' : null"> <span>依月份（趨勢）</span></label>
        </div>
        <p v-if="draft.type === 'bar' && table && !groups.length" class="small text-danger mb-0">這張表沒有可分組的欄位。</p>
        <div v-if="draft.type === 'kpi'" class="dash-editor-row">
          <label class="form-field">單位（數字後面的字）
            <input v-model="draft.unit" class="form-control" :maxlength="MAX_UNIT" placeholder="例如：項低於最低庫存（沒填＝筆數）">
          </label>
        </div>
        <label v-if="draft.type === 'kpi'" class="required-check"><input v-model="draft.alert" type="checkbox"> <span>大於 0 時標示為提醒</span></label>

        <div v-if="draft.type === 'list'" class="dash-editor-row">
          <label class="form-field">跟著
            <select class="form-select" :value="draft.followWidgetId || ''" @change="changeFollow($event.target.value)">
              <option value="">不跟著（列出全部符合的）</option>
              <option v-for="w in lists" :key="w.id" :value="w.id">「{{ w.title }}」選的那筆</option>
            </select>
          </label>
          <label v-if="draft.followWidgetId && links.length" class="form-field">用哪個連結欄
            <select v-model="draft.followFieldId" class="form-select"><option v-for="f in links" :key="f.id" :value="f.id">{{ f.label }}</option></select>
          </label>
        </div>
        <p v-if="draft.type === 'list' && draft.followWidgetId && !links.length" class="small text-danger mb-0">這張表沒有連到「{{ followedTable?.name }}」的欄位。</p>

        <fieldset v-if="!inboxSource" class="dash-editor-filters">
          <legend>{{ isChart ? '只算符合條件的資料' : '只列符合條件的資料' }}</legend>
          <select v-if="draft.type === 'list' && views.length" class="form-select form-select-sm w-auto mb-2" aria-label="從檢視帶入" @change="useView">
            <option value="">從檢視帶入…</option>
            <option v-for="v in views" :key="v.id" :value="v.id">{{ v.name }}</option>
          </select>
          <div v-for="(filter, i) in draft.filters" :key="i" class="d-flex gap-2 mb-2 view-filter">
            <select v-model="filter.fieldId" aria-label="篩選欄位" class="form-select" @change="filter.operator = 'eq'; filter.value = ''"><option v-for="f in fields" :key="f.id" :value="f.id">{{ f.label }}</option></select>
            <select v-model="filter.operator" aria-label="比較方式" class="form-select"><option v-for="op in operators(field(filter.fieldId))" :key="op" :value="op">{{ operatorNames[op] }}</option></select>
            <template v-if="!['empty', 'notEmpty'].includes(filter.operator)">
              <select v-if="field(filter.fieldId)?.type === 'singleSelect'" v-model="filter.value" aria-label="篩選值" class="form-select"><option v-for="o in field(filter.fieldId).options" :key="o.value" :value="o.value">{{ o.label }}</option></select>
              <LinkPicker v-else-if="field(filter.fieldId)?.type === 'link'" v-model="filter.value" class="flex-grow-1" :linked-table-id="field(filter.fieldId).linkedTableId" />
              <template v-else-if="field(filter.fieldId)?.type === 'date'">
                <select class="form-select" aria-label="日期" :value="[TODAY, MONTH_START].includes(filter.value) ? filter.value : 'date'" @change="filter.value = $event.target.value === 'date' ? '' : $event.target.value">
                  <option :value="TODAY">今天</option><option :value="MONTH_START">本月 1 日</option><option value="date">指定日期</option>
                </select>
                <input v-if="![TODAY, MONTH_START].includes(filter.value)" v-model="filter.value" aria-label="篩選值" class="form-control" type="date">
              </template>
              <input v-else v-model="filter.value" aria-label="篩選值" class="form-control" :type="['number','formula'].includes(field(filter.fieldId)?.type) ? 'number' : 'text'" placeholder="比較值">
            </template>
            <button class="btn btn-outline-secondary flex-shrink-0 text-nowrap" type="button" :aria-label="`移除第 ${i + 1} 個條件`" @click="draft.filters.splice(i, 1)">移除</button>
          </div>
          <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!fields.length || draft.filters.length >= 20" @click="draft.filters.push({ fieldId: fields[0].id, operator: 'eq', value: fields[0].type === 'date' ? TODAY : '' })">＋ 篩選</button>
          <label v-if="table?.approvalEnabled && draft.type !== 'detail'" class="form-field mt-2">
            <span>簽核狀態</span>
            <select class="form-select w-auto" aria-label="簽核狀態" :value="draft.approvalStates?.[0] || ''" @change="draft.approvalStates = $event.target.value ? [$event.target.value] : []">
              <option value="">不限</option>
              <option v-for="(label, state) in approvalStateNames" :key="state" :value="state">{{ label }}</option>
            </select>
          </label>
        </fieldset>

        <template v-if="draft.type === 'list'">
          <fieldset class="dash-editor-filters">
            <legend>排序</legend>
            <div v-for="(sort, i) in draft.sorts" :key="i" class="d-flex gap-2 mb-2">
              <select v-model="sort.fieldId" aria-label="排序欄位" class="form-select"><option v-for="f in fields" :key="f.id" :value="f.id">{{ f.label }}</option></select>
              <select v-model="sort.direction" aria-label="排序方向" class="form-select w-auto"><option value="asc">小到大</option><option value="desc">大到小</option></select>
              <button class="btn btn-outline-secondary flex-shrink-0 text-nowrap" type="button" :aria-label="`移除第 ${i + 1} 個排序`" @click="draft.sorts.splice(i, 1)">移除</button>
            </div>
            <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!fields.length || draft.sorts.length >= 3" @click="draft.sorts.push({ fieldId: fields[0].id, direction: 'asc' })">＋ 排序</button>
            <label class="required-check mt-2"><input v-model="draft.newestFirst" type="checkbox"> <span>其餘依建立時間，新的排前面（例如「最近出貨」）</span></label>
            <label class="form-field mt-2">先只列幾筆（1–20，旁邊有「看全部」；空白＝每頁 20 筆）
              <input v-model="draft.rowLimit" class="form-control" type="number" min="1" max="20" placeholder="例如：5">
            </label>
            <label class="form-field mt-2">沒有資料時顯示
              <input v-model="draft.emptyText" class="form-control" :maxlength="MAX_LABEL" placeholder="例如：今天沒有要進的貨（沒填＝沒有符合條件的資料）">
            </label>
          </fieldset>
          <fieldset class="dash-editor-columns">
            <legend>顯示欄位</legend>
            <label v-for="f in activeFields" :key="f.id" class="required-check">
              <input type="checkbox" :checked="draft.visibleFieldIds?.includes(f.id)" @change="toggleColumn(f.id, $event.target.checked)"> <span>{{ f.label }}</span>
            </label>
          </fieldset>
          <fieldset v-for="choice in linkChoices" :key="choice.link.id" class="dash-editor-columns">
            <legend>從「{{ choice.link.label }}」帶來</legend>
            <label v-for="f in choice.fields" :key="f.id" class="required-check">
              <input type="checkbox" :checked="hasLinked(choice.link.id, f.id)"
                :disabled="!hasLinked(choice.link.id, f.id) && (draft.linkedColumns || []).length >= MAX_LINKED_COLUMNS"
                @change="toggleLinked(choice.link.id, f.id, $event.target.checked)"> <span>{{ f.label }}</span>
            </label>
          </fieldset>
          <fieldset class="dash-editor-filters">
            <legend>標色</legend>
            <div v-for="(rule, i) in draft.highlights" :key="i" class="d-flex gap-2 mb-2 align-items-center">
              <select v-model="rule.key" class="form-select" aria-label="哪一欄"><option v-for="e in ruleEntries" :key="columnKey(e)" :value="columnKey(e)">{{ labelOf(columnKey(e)) || defaultColumnLabel(e) }}</option></select>
              <select v-model="rule.operator" class="form-select w-auto" aria-label="比較方式"><option value="gt">{{ isDateKey(rule.key) ? '晚於' : '大於' }}</option><option value="lt">{{ isDateKey(rule.key) ? '早於' : '小於' }}</option></select>
              <span v-if="isDateKey(rule.key)" class="text-nowrap">今天</span>
              <select v-else class="form-select" aria-label="和什麼比" :value="rule.compareKey || ''" @change="setCompare(rule, $event.target.value)">
                <option value="">數字</option>
                <option v-for="e in numberEntries.filter(e => columnKey(e) !== rule.key)" :key="columnKey(e)" :value="columnKey(e)">{{ labelOf(columnKey(e)) || defaultColumnLabel(e) }}</option>
              </select>
              <input v-if="!rule.compareKey && !isDateKey(rule.key)" v-model="rule.threshold" class="form-control" type="number" aria-label="比較值">
              <span class="text-nowrap small text-danger">標紅</span>
              <button class="btn btn-outline-secondary flex-shrink-0 text-nowrap" type="button" :aria-label="`移除第 ${i + 1} 條標色`" @click="draft.highlights.splice(i, 1)">移除</button>
            </div>
            <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!ruleEntries.length || draft.highlights.length >= MAX_HIGHLIGHTS" @click="addHighlight">＋ 標色</button>
            <p v-if="!numberEntries.length" class="small text-secondary mb-0 mt-1">先顯示數字欄（例如數量、庫存）才能標色。</p>
            <p v-else-if="draft.highlights.length" class="small text-secondary mb-0 mt-1">存好後才會標紅（預覽不顯示）。</p>
          </fieldset>
        </template>
      </template>

          <fieldset v-if="summary || draft.type === 'list'" class="dash-editor-filters">
            <legend>{{ draft.type === 'list' ? '每一列的按鈕' : '按鈕' }}</legend>
            <template v-for="(action, i) in draft.actions" :key="action.id">
              <div v-if="action.kind !== 'create'" class="d-flex gap-2 mb-2">
                <input v-model="action.label" class="form-control" :maxlength="MAX_ACTION_LABEL" aria-label="按鈕文字" placeholder="例如：標為已出貨">
                <select v-model="action.fieldId" class="form-select" aria-label="改哪個欄位" @change="changeActionField(action)"><option v-for="f in selectFields" :key="f.id" :value="f.id">{{ f.label }}</option></select>
                <select v-model="action.value" class="form-select" aria-label="改成"><option v-for="o in optionsOf(action.fieldId)" :key="o.value" :value="o.value">改成「{{ o.label }}」</option></select>
                <button class="btn btn-outline-secondary flex-shrink-0 text-nowrap" type="button" :aria-label="`移除第 ${i + 1} 個按鈕`" @click="draft.actions.splice(i, 1)">移除</button>
              </div>
              <div v-else class="flow-create-editor mb-2">
                <div class="d-flex gap-2 mb-2">
                  <input v-model="action.label" class="form-control" :maxlength="MAX_ACTION_LABEL" aria-label="按鈕文字" placeholder="例如：請購">
                  <select v-model="action.create.tableId" class="form-select" aria-label="新增到哪張表" @change="changeCreateTable(action)">
                    <option value="" disabled>新增一筆到…</option>
                    <option v-for="t in otherTables" :key="t.id" :value="t.id">新增一筆「{{ t.name }}」</option>
                  </select>
                  <button class="btn btn-outline-secondary flex-shrink-0 text-nowrap" type="button" :aria-label="`移除第 ${i + 1} 個按鈕`" @click="draft.actions.splice(i, 1)">移除</button>
                </div>
                <div v-for="(mapping, mi) in action.create.values" :key="mi" class="d-flex gap-2 mb-2 flow-mapping">
                  <select v-model="mapping.fieldId" class="form-select" aria-label="帶入哪個欄位" @change="mapping.source = 'value'; mapping.value = ''; mapping.sourceFieldId = ''"><option v-for="f in targetFields(action.create)" :key="f.id" :value="f.id">{{ f.label }}{{ f.required ? '（必填）' : '' }}</option></select>
                  <span class="flow-mapping-eq" aria-hidden="true">＝</span>
                  <select v-if="targetField(action.create, mapping.fieldId) && table" v-model="mapping.source" class="form-select" aria-label="值的來源" @change="changeSource(action.create, mapping)"><option v-for="src in mappingSources(table, targetField(action.create, mapping.fieldId))" :key="src.value" :value="src.value">{{ src.value === 'record' ? '連到這筆' : src.value === 'field' ? '這筆的欄位' : src.label }}</option></select>
                  <RuleValueInput v-if="mapping.source === 'value' && targetField(action.create, mapping.fieldId)" v-model="mapping.value" :field="targetField(action.create, mapping.fieldId)" label="帶入的值" />
                  <select v-else-if="mapping.source === 'field'" v-model="mapping.sourceFieldId" class="form-select" aria-label="這筆的哪個欄位"><option v-for="f in sourceFieldsFor(table, targetField(action.create, mapping.fieldId))" :key="f.id" :value="f.id">這筆「{{ f.label }}」</option></select>
                  <button class="btn btn-outline-secondary flex-shrink-0" type="button" :aria-label="`移除第 ${mi + 1} 個欄位`" @click="action.create.values.splice(mi, 1)">×</button>
                </div>
                <button v-if="action.create.tableId" type="button" class="btn btn-sm btn-outline-secondary" :disabled="action.create.values.length >= 20 || action.create.values.length >= targetFields(action.create).length" @click="addMapping(action.create)">＋ 帶入欄位</button>
              </div>
            </template>
            <div class="d-flex gap-2">
              <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!selectFields.length || draft.actions.length >= MAX_ACTIONS" @click="addAction">＋ 改欄位的按鈕</button>
              <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!otherTables.length || draft.actions.length >= MAX_ACTIONS" @click="addCreateAction">＋ 新增一筆的按鈕</button>
            </div>
            <p class="small text-secondary mb-0 mt-1">改欄位：把這筆的單選欄改成某個選項（例如標為已出貨）。新增一筆：在另一張表新增一筆並帶入這筆的資料（例如請購），建好後打開那筆。</p>
          </fieldset>
      <fieldset v-if="shownEntries.length" class="dash-editor-filters">
        <legend>欄名（可改短）</legend>
        <div class="dash-editor-labels">
          <label v-for="e in shownEntries" :key="columnKey(e)" class="dash-label-row">
            <span>{{ defaultColumnLabel(e) }}</span>
            <input class="form-control form-control-sm" :maxlength="MAX_LABEL" :value="labelOf(columnKey(e))" :placeholder="defaultColumnLabel(e)"
              :aria-label="`「${defaultColumnLabel(e)}」的欄名`" @input="setLabel(columnKey(e), $event.target.value)">
          </label>
        </div>
      </fieldset>


      <div class="dash-editor-row">
        <label class="form-field dash-editor-title">標題
          <input v-model="draft.title" class="form-control" maxlength="100" :placeholder="suggestTitle(draft, table) || '例如：需要補貨'">
        </label>
        <label class="form-field">寬度
          <select v-model="draft.size" class="form-select"><option v-for="(name, key) in sizeNames" :key="key" :value="key">{{ name }}</option></select>
        </label>
      </div>

      <section v-if="draft.type !== 'detail'" class="dash-editor-preview" aria-label="預覽">
        <h3 class="h6">預覽</h3>
        <p v-if="check.error" class="text-danger small mb-0" role="alert">{{ check.error }}</p>
        <p v-else-if="previewError" class="text-danger small mb-0" role="alert">預覽失敗：{{ previewError }}</p>
        <ListBlock v-else-if="draft.type === 'list'" preview :widget="check.payload" :table="table" />
        <DashboardWidget v-else :widget="check.payload" :table="table" :result="preview" :loading="previewBusy" />
      </section>
      <p v-else-if="check.error" class="text-danger small mb-0" role="alert">{{ check.error }}</p>

      <div class="dash-editor-footer">
        <button type="button" class="btn btn-link" @click="requestClose">取消</button>
        <button type="submit" class="btn btn-mint" :disabled="!!check.error || saving">{{ saving ? '儲存中…' : widget ? '儲存' : '加到頁面' }}</button>
      </div>
    </form>
  </SidePanel>
</template>
