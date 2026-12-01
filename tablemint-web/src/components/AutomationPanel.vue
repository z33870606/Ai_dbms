<script setup>
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue';
import { api } from '../api';
import { useDraftGuard } from '../useDraftGuard';
import { canManageSchema, confirmAction, showToast, store } from '../store';
import { fetchRecordNames } from '../linkNames';
import RuleValueInput from './RuleValueInput.vue';
import SidePanel from './SidePanel.vue';
import { suggestRules } from '../flowMap';
import { approvalTriggers, conditionNames, conditionOperators, createPayload, describeRule, friendlyError, logStats, mappingSources, ruleNotes, sortRules, sourceFieldsFor, suggestMappings, valuelessConditions, writableTarget } from '../flowDiagram';
const props = defineProps({ active: Boolean, table: { type: Object, required: true } });
const emit = defineEmits(['open-table', 'table-updated', 'rules-changed']);
// 還沒有規則時，從這張表的結構建議 2–3 條，一鍵加入（走一般的新增規則 API 與驗證）。
const suggestions = computed(() => rules.value.length ? [] : suggestRules(props.table));
async function addSuggestion(item) {
  if (busy.value) return;
  busy.value = true; error.value = ''; message.value = '';
  try {
    await api(`/api/tables/${props.table.id}/automations`, { method: 'POST', body: { name: item.name, enabled: true, expectedVersion: 0, definition: item.definition } });
    message.value = `已加入規則「${item.name}」`; await load(); emit('rules-changed');
  } catch (caught) { error.value = caught.status === 403 ? '你目前沒有管理規則的權限。' : friendlyError(caught.message); }
  finally { busy.value = false; }
}
const rules = ref([]), logs = ref([]), busy = ref(false), loading = ref(false), loadError = ref(''), error = ref(''), message = ref(''), conflict = ref(false);
const approvalBusy = ref(false);
// 送審／核准／退回時的觸發只在這張表需要簽核時列出（已存的舊規則照樣顯示）。
const triggerOptions = computed(() => [['create', '新增資料時'], ['update', '某個欄位被修改時'], ...(props.table.approvalEnabled || approvalTriggers.includes(trigger.value) ? [['submit', '送審時'], ['approve', '核准時'], ['reject', '退回時']] : [])]);
async function setApproval(on, input) {
  if (approvalBusy.value) return;
  if (!on && !await confirmAction('關閉這張表的簽核？', '已在待審的資料仍可核准或撤回。', '關閉簽核')) { input.checked = true; return; }
  approvalBusy.value = true;
  try {
    const updated = await api(`/api/tables/${props.table.id}`, { method: 'PATCH', body: { expectedVersion: props.table.version, approvalEnabled: on } });
    emit('table-updated', updated);
    showToast(on ? '已開啟簽核' : '已關閉簽核');
  } catch (caught) {
    input.checked = props.table.approvalEnabled;
    if (caught.status === 409) { emit('table-updated', await api(`/api/tables/${props.table.id}`)); showToast('資料表剛被改過，已重新載入，請再試一次。', 'error'); }
    else showToast(caught.message, 'error');
  } finally { approvalBusy.value = false; }
}
const editorOpen = ref(false), nameInput = ref(null), openLogs = ref(''), recordNames = ref({});
const id = ref(''), version = ref(0), name = ref(''), enabled = ref(true), trigger = ref('create'), triggerField = ref(''), conditions = ref([]), actions = ref([]), creates = ref([]);
const snapshot = () => ({ name:name.value, enabled:enabled.value, trigger:trigger.value, triggerField:triggerField.value, conditions:conditions.value, actions:actions.value, creates:creates.value });
const clone = value => JSON.parse(JSON.stringify(value));
const draftGuard = useDraftGuard(() => JSON.stringify({ id:id.value, ...snapshot() }), busy);
defineExpose(draftGuard);
const fields = computed(() => props.table.fields.filter(f => f.isActive && !['formula','lookup'].includes(f.type)));
const field = id => fields.value.find(f => f.id === id);
const allTables = computed(() => store.tables.map(t => t.id === props.table.id ? props.table : t));
const otherTables = computed(() => store.tables.filter(t => t.id !== props.table.id));
const tableById = id => allTables.value.find(t => t.id === id);
const targetFields = create => (tableById(create.tableId)?.fields || []).filter(writableTarget);
const targetField = (create, fieldId) => tableById(create.tableId)?.fields.find(f => f.id === fieldId);
const linksBackWhileLocked = computed(() => ['submit','approve'].includes(trigger.value) && creates.value.some(c => c.values.some(m => m.source === 'record')));
const flowRules = computed(() => {
  const notes = ruleNotes(rules.value, props.table.fields, allTables.value);
  return sortRules(rules.value).map((rule, index) => ({ rule, order: index + 1, ...describeRule(rule, props.table.fields, allTables.value), notes: notes.get(rule.id), stats: logStats(logs.value, rule.id) }));
});
let original, loadSeq = 0;
function markSaved() { original = clone(snapshot()); draftGuard.markSaved(); }
function reset() { id.value='';version.value=0;name.value='';enabled.value=true;trigger.value='create';triggerField.value=fields.value[0]?.id || '';conditions.value=[];actions.value=fields.value.length ? [{fieldId:'',value:''}] : [];creates.value=[];error.value='';conflict.value=false;markSaved(); }
async function load() {
  const current = ++loadSeq, tableId = props.table.id;
  loading.value=true;loadError.value='';
  try {
    const values = await Promise.all([api(`/api/tables/${tableId}/automations`), api(`/api/tables/${tableId}/automations/logs`)]);
    if (current === loadSeq) [rules.value, logs.value] = values;
  } catch(caught) { if (current === loadSeq) loadError.value=caught.status===403?'你目前沒有讀取流程的權限。':caught.message; }
  finally { if (current === loadSeq) loading.value=false; }
}
function editableCreates(list) {
  return clone(list || []).map(c => ({ tableId: c.tableId, values: (c.values || []).map(m => ({ fieldId: m.fieldId, source: m.source, value: m.value ?? '', sourceFieldId: m.sourceFieldId ?? '' })) }));
}
function applyRule(rule) {
  id.value=rule.id;version.value=rule.version;name.value=rule.name;enabled.value=rule.enabled;
  trigger.value=rule.definition.trigger;triggerField.value=rule.definition.triggerFieldId || fields.value[0]?.id || '';
  conditions.value=clone(rule.definition.conditions || []);
  actions.value=clone(rule.definition.actions || []).map(a => a.source === 'today' ? { fieldId:a.fieldId, value:'', source:'today' } : a);
  creates.value=editableCreates(rule.definition.creates);
  error.value='';conflict.value=false;markSaved();
}
// 規則在側面板裡新增或修改；頁面只放規則卡片。
async function requestEdit(rule) {
  if (busy.value) return;
  if (editorOpen.value && draftGuard.hasDraft() && !await confirmAction('放棄這條規則的修改？', '', '放棄修改')) return;
  rule ? applyRule(rule) : reset();
  editorOpen.value = true;
  await nextTick(); nameInput.value?.focus();
}
async function closeEditor() {
  if (busy.value) return;
  if (draftGuard.hasDraft() && !await confirmAction('放棄這條規則的修改？', '', '放棄修改')) return;
  editorOpen.value = false; reset();
}
async function recover() {
  if (busy.value || !id.value) return;
  busy.value=true;error.value='';
  try {
    const latestRules=await api(`/api/tables/${props.table.id}/automations`);
    const latest=latestRules.find(rule=>rule.id===id.value);
    if (!latest) { error.value='這份規則已不存在；草稿仍保留。';return; }
    const draft=clone(snapshot()), previous=original;
    applyRule(latest);rules.value=latestRules;
    // Keep edited sections; take the latest value for sections this editor never changed.
    if (draft.name!==previous.name) name.value=draft.name;
    if (draft.enabled!==previous.enabled) enabled.value=draft.enabled;
    if (draft.trigger!==previous.trigger || draft.triggerField!==previous.triggerField) {trigger.value=draft.trigger;triggerField.value=draft.triggerField;}
    if (JSON.stringify(draft.conditions)!==JSON.stringify(previous.conditions)) conditions.value=draft.conditions;
    if (JSON.stringify(draft.actions)!==JSON.stringify(previous.actions)) actions.value=draft.actions;
    if (JSON.stringify(draft.creates)!==JSON.stringify(previous.creates)) creates.value=draft.creates;
    message.value='已載入最新版本並保留修改。請檢查後再儲存；雙方修改同一區段時採用你的草稿。';
  } catch(caught) { error.value=caught.message; }
  finally { busy.value=false; }
}
// 只有選了欄位的列才算動作；新規則預設留一列「請選擇要設定的欄位」，不會誤存成把第一個欄位清空。
const filledActions = computed(() => actions.value.filter(a => a.fieldId));
function changeActionField(action) { action.value = ''; delete action.source; }
function setToday(action, on) { if (on) { action.source = 'today'; action.value = ''; } else delete action.source; }
function addCreate() { creates.value.push({ tableId: '', values: [] }); }
function chooseTarget(create, tableId) {
  create.tableId = tableId;
  if (error.value && !conflict.value) error.value = '';
  const target = tableById(tableId);
  create.values = target ? suggestMappings(props.table, target).map(m => ({ value: '', sourceFieldId: '', ...m })) : [];
  if (target && !create.values.length) addMapping(create);
}
function addMapping(create) {
  const used = new Set(create.values.map(m => m.fieldId));
  const next = targetFields(create).find(f => !used.has(f.id));
  if (next) create.values.push({ fieldId: next.id, source: 'value', value: '', sourceFieldId: '' });
}
function changeTargetField(mapping) { mapping.source = 'value'; mapping.value = ''; mapping.sourceFieldId = ''; }
function changeSource(create, mapping) {
  mapping.value = '';
  mapping.sourceFieldId = mapping.source === 'field' ? sourceFieldsFor(props.table, targetField(create, mapping.fieldId))[0]?.id || '' : '';
}
function draftProblem() {
  for (const create of creates.value) {
    if (!create.tableId) return '請為每個「新增資料」動作選擇資料表。';
    if (!create.values.length) return `請至少設定一個「${tableById(create.tableId)?.name || '目標表'}」的欄位值。`;
    if (create.values.some(m => m.source === 'field' && !m.sourceFieldId)) return '請為「本筆欄位」選擇來源欄位。';
  }
  return '';
}
const saveError = caught => {
  if (caught.status === 409) return '規則已被其他人修改，草稿仍保留。';
  if (caught.status === 403) return '你目前沒有管理規則的權限。';
  if (/1 to 20 field values/.test(caught.message || '')) return '每個「新增資料」動作需要 1 到 20 個欄位值。';
  if (/cannot create records in its own table/.test(caught.message || '')) return '不能新增到規則所在的同一張表。';
  if (/Each target field can be set once/.test(caught.message || '')) return '同一個目標欄位只能設定一次。';
  return friendlyError(caught.message);
};
async function save() {
  if (busy.value || conflict.value) return;
  const problem = draftProblem();
  if (problem) { error.value = problem; return; }
  busy.value=true;error.value='';message.value='';
  try {
    await api(`/api/tables/${props.table.id}/automations${id.value ? '/'+id.value : ''}`, { method:id.value ? 'PUT':'POST', body:{
      name:name.value,enabled:enabled.value,expectedVersion:version.value,definition:{trigger:trigger.value,triggerFieldId:trigger.value==='update'?triggerField.value:null,
        conditions:conditions.value.map(c => valuelessConditions.includes(c.operator)?{fieldId:c.fieldId,operator:c.operator}:{...c}),
        actions:filledActions.value.map(a=>a.source==='today'?{fieldId:a.fieldId,source:'today'}:{fieldId:a.fieldId,value:a.value}),
        creates:creates.value.map(createPayload)},
    } });
    editorOpen.value=false;reset();message.value='規則已儲存';await load();emit('rules-changed');
  } catch(caught) { conflict.value=caught.status===409;error.value=saveError(caught); }
  finally { busy.value=false; }
}
async function toggle(rule) {
  if (busy.value) return;
  busy.value=true;error.value='';message.value='';
  try {
    await api(`/api/tables/${props.table.id}/automations/${rule.id}`, {method:'PUT',body:{name:rule.name,enabled:!rule.enabled,definition:rule.definition,expectedVersion:rule.version}});
    message.value=rule.enabled?'規則已停用':'規則已啟用';await load();emit('rules-changed');
  } catch(caught) { if (caught.status===409) load(); error.value=caught.status===409?'規則剛被別人改過，已重新載入，請再試一次。':caught.status===403?'你目前沒有管理規則的權限。':friendlyError(caught.message); }
  finally { busy.value=false; }
}
const ruleLogs = ruleId => logs.value.filter(log => log.ruleId === ruleId).slice(0, 20);
async function toggleLogs(ruleId) {
  openLogs.value = openLogs.value === ruleId ? '' : ruleId;
  if (!openLogs.value) return;
  const ids = ruleLogs(ruleId).map(log => log.recordId).filter(id => !recordNames.value[id]);
  if (ids.length) recordNames.value = { ...recordNames.value, ...await fetchRecordNames(props.table.id, ids).catch(() => ({})) };
}
const outcomeNames = { success: '成功', skipped: '條件不符', error: '錯誤' };
function addCondition() { conditions.value.push({ fieldId: fields.value[0].id, operator: 'eq', value: '' }); }
function changeConditionField(condition) { condition.operator = 'eq'; condition.value = ''; }
watch(() => props.active, active => { if (active && !busy.value) load(); });
watch(()=>props.table.id,()=>{reset();editorOpen.value=false;openLogs.value='';recordNames.value={};rules.value=[];logs.value=[];load();},{immediate:true});
onBeforeUnmount(()=>{++loadSeq;});
</script>
<template>
  <section class="p-3 automation-panel">
    <label class="flow-approval-switch form-check form-switch">
      <input class="form-check-input" type="checkbox" role="switch" :checked="table.approvalEnabled" :disabled="!canManageSchema() || approvalBusy"
        @change="setApproval($event.target.checked, $event.target)">
      <span class="form-check-label">需要簽核</span>
    </label>
    <div class="flow-head">
      <h4 class="h6 mb-0">規則</h4>
      <button v-if="canManageSchema()" type="button" class="btn btn-mint ms-auto" :disabled="busy" @click="requestEdit(null)">＋ 新增規則</button>
    </div>
    <p v-if="loading && !rules.length" role="status">載入中…</p><p v-if="loadError" role="alert" class="text-danger">{{loadError}} <button type="button" class="btn btn-sm btn-link p-0 align-baseline" @click="load">重試</button></p>
    <p v-if="error && !editorOpen" class="text-danger" role="alert">{{error}}</p><p v-if="message" role="status">{{message}}</p>
    <section v-if="!loadError" aria-label="規則">
      <div v-if="!rules.length && !loading" class="flow-suggest">
        <p class="text-secondary mb-2">還沒有規則。{{ suggestions.length && canManageSchema() ? '可以從這幾條開始，加入後還能編輯：' : '' }}</p>
        <ul v-if="canManageSchema() && suggestions.length" class="flow-suggest-list">
          <li v-for="item in suggestions" :key="item.name">
            <span><b>{{ item.name }}</b><small>{{ item.text }}</small></span>
            <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="busy" @click="addSuggestion(item)">加入</button>
          </li>
        </ul>
      </div>
      <ol class="flow-rules">
        <li v-for="item in flowRules" :key="item.rule.id">
          <article :id="`flow-rule-${item.rule.id}`" tabindex="-1" class="flow-rule" :class="{ off: !item.rule.enabled, editing: editorOpen && id === item.rule.id }" :aria-label="`第 ${item.order} 條規則：${item.rule.name}`">
            <header class="flow-rule-head">
              <span class="flow-no" aria-hidden="true">{{item.order}}</span><b class="flow-rule-name">{{item.rule.name}}</b>
              <span class="flow-state" :class="{ on: item.rule.enabled }">{{item.rule.enabled ? '啟用' : '停用'}}</span>
              <span v-if="canManageSchema()" class="flow-rule-actions"><button type="button" class="btn btn-sm btn-link" :disabled="busy" @click="requestEdit(item.rule)">編輯規則</button><button type="button" class="btn btn-sm btn-outline-secondary" :disabled="busy" @click="toggle(item.rule)">{{item.rule.enabled?'停用':'啟用'}}</button></span>
            </header>
            <ol class="flow-steps">
              <li><span class="flow-step-tag">當</span><span>{{item.trigger}}</span></li>
              <li><span class="flow-step-tag">如果</span><span v-if="!item.conditions.length">每次都執行</span><span v-else><template v-for="(text, i) in item.conditions" :key="i"><template v-if="i">，且 </template>{{text}}</template></span></li>
              <li><span class="flow-step-tag">就</span><span>
                <template v-for="(text, i) in item.actions" :key="i"><template v-if="i">、</template>{{text}}</template>
                <span v-for="(create, i) in item.creates" :key="'c'+i" class="flow-create">
                  在「{{create.tableName}}」新增一筆：{{create.values.join('、')}}
                  <button v-if="create.exists" type="button" class="btn btn-sm btn-link p-0 align-baseline" @click="emit('open-table', create.tableId)">開啟「{{create.tableName}}」</button>
                </span>
              </span></li>
            </ol>
            <p v-for="issue in item.issues" :key="issue" class="flow-issue" role="note">⚠ {{issue}}<template v-if="item.rule.enabled">，請編輯或停用這條規則。</template></p>
            <ul v-if="item.notes.length" class="flow-notes"><li v-for="note in item.notes" :key="note">{{note}}</li></ul>
            <p class="flow-stats">
              <template v-if="item.stats.lastAt">成功 {{item.stats.success}} · 條件不符 {{item.stats.skipped}} · <span :class="{ 'text-danger': item.stats.error }">錯誤 {{item.stats.error}}</span>
                <button type="button" class="btn btn-sm btn-link p-0 ms-2 align-baseline" :aria-expanded="openLogs === item.rule.id" @click="toggleLogs(item.rule.id)">{{openLogs === item.rule.id ? '收起紀錄' : '查看紀錄'}}</button></template>
              <template v-else>還沒執行過</template>
              <span v-if="item.stats.lastError" class="d-block text-danger">最近錯誤：{{friendlyError(item.stats.lastError)}}</span></p>
            <ul v-if="openLogs === item.rule.id" class="automation-logs">
              <li v-for="log in ruleLogs(item.rule.id)" :key="log.id">{{new Date(log.at).toLocaleString()}} · {{recordNames[log.recordId] || '…'}} · {{outcomeNames[log.outcome]}} <span v-if="log.error" class="text-danger">{{friendlyError(log.error)}}</span></li>
            </ul>
          </article>
        </li>
      </ol>
    </section>
    <SidePanel v-if="editorOpen" :title="id ? '編輯規則' : '新增規則'" wide :suspended="!!store.confirm" @close="closeEditor">
      <form class="rule-editor" @submit.prevent="save">
        <fieldset :disabled="busy">
          <p v-if="error" class="text-danger" role="alert">{{error}}</p>
          <div v-if="conflict" class="alert alert-warning"><button type="button" class="btn btn-outline-secondary" :disabled="busy" @click="recover">載入最新規則並保留草稿</button></div>
          <label class="form-field">規則名稱<input ref="nameInput" v-model="name" aria-label="規則名稱" class="form-control" maxlength="200" required></label>
          <div class="rule-step"><span class="flow-step-tag">當</span>
            <div class="rule-step-body d-flex gap-2 flex-wrap automation-row">
              <select v-model="trigger" aria-label="什麼時候執行" class="form-select"><option v-for="[value, label] in triggerOptions" :key="value" :value="value">{{ label }}</option></select>
              <select v-if="trigger==='update'" v-model="triggerField" aria-label="被修改的欄位" class="form-select"><option v-for="f in fields" :key="f.id" :value="f.id">{{f.label}}</option></select>
            </div>
          </div>
          <div class="rule-step"><span class="flow-step-tag">如果</span>
            <div class="rule-step-body">
              <p v-if="!conditions.length" class="text-secondary mb-2">每次都執行</p>
              <div v-for="(condition,i) in conditions" :key="i" class="d-flex gap-2 mb-2 automation-row"><span v-if="i" class="rule-word">且</span>
                <select v-model="condition.fieldId" aria-label="條件欄位" class="form-select" @change="changeConditionField(condition)"><option v-for="f in fields" :key="f.id" :value="f.id">{{f.label}}</option></select>
                <select v-model="condition.operator" aria-label="條件" class="form-select"><option v-for="op in conditionOperators(field(condition.fieldId))" :key="op" :value="op">{{conditionNames[op]}}</option></select>
                <RuleValueInput v-if="!valuelessConditions.includes(condition.operator)" v-model="condition.value" :field="field(condition.fieldId)" label="條件值"/>
                <button type="button" class="btn btn-outline-secondary" :aria-label="`移除第 ${i+1} 個條件`" @click="conditions.splice(i,1)">×</button></div>
              <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!fields.length || conditions.length>=10" @click="addCondition">＋ 條件</button>
            </div>
          </div>
          <div class="rule-step"><span class="flow-step-tag">就</span>
            <div class="rule-step-body">
              <div v-for="(action,i) in actions" :key="i" class="d-flex gap-2 mb-2 automation-row"><span class="rule-word">把</span>
                <select v-model="action.fieldId" aria-label="要設定的欄位" class="form-select" @change="changeActionField(action)"><option value="" disabled>選擇欄位</option><option v-for="f in fields" :key="f.id" :value="f.id">{{f.label}}</option></select>
                <span class="rule-word">設為</span>
                <RuleValueInput v-if="action.fieldId && action.value!==null && action.source!=='today'" v-model="action.value" :field="field(action.fieldId)" label="設定的值"/>
                <label v-if="field(action.fieldId)?.type==='date'" class="automation-check"><input type="checkbox" :checked="action.source==='today'" @change="setToday(action, $event.target.checked)">今天</label>
                <label v-if="action.fieldId && action.source!=='today'" class="automation-check"><input type="checkbox" :checked="action.value===null" @change="action.value=$event.target.checked?null:''">清空</label>
                <button type="button" class="btn btn-outline-secondary" :aria-label="`移除第 ${i+1} 個設定`" @click="actions.splice(i,1)">×</button></div>
              <fieldset v-for="(create, ci) in creates" :key="ci" class="flow-create-editor" :aria-label="`在另一張表新增一筆 ${ci+1}`">
                <div class="d-flex gap-2 mb-2 automation-row"><span class="rule-word">在</span>
                  <select :value="create.tableId" :aria-label="`新增到哪張表 ${ci+1}`" class="form-select" @change="chooseTarget(create, $event.target.value)"><option value="" disabled>選擇資料表</option><option v-for="t in otherTables" :key="t.id" :value="t.id">{{t.name}}</option></select>
                  <span class="rule-word">新增一筆</span>
                  <button type="button" class="btn btn-outline-secondary" :aria-label="`移除第 ${ci+1} 個新增`" @click="creates.splice(ci,1)">×</button>
                </div>
                <p v-if="create.tableId && !tableById(create.tableId)" class="text-danger">目標資料表已刪除，請改選或移除。</p>
                <template v-if="create.tableId && tableById(create.tableId)">
                  <div v-for="(mapping, mi) in create.values" :key="mi" class="d-flex gap-2 mb-2 automation-row flow-mapping">
                    <select v-model="mapping.fieldId" aria-label="目標欄位" class="form-select" @change="changeTargetField(mapping)"><option v-for="f in targetFields(create)" :key="f.id" :value="f.id">{{f.label}}{{f.required ? '（必填）' : ''}}</option></select>
                    <span class="flow-mapping-eq" aria-hidden="true">＝</span>
                    <select v-if="targetField(create, mapping.fieldId)" v-model="mapping.source" aria-label="值的來源" class="form-select" @change="changeSource(create, mapping)"><option v-for="s in mappingSources(table, targetField(create, mapping.fieldId), creates.slice(0, ci).map(c => c.tableId))" :key="s.value" :value="s.value">{{s.label}}</option></select>
                    <RuleValueInput v-if="mapping.source==='value'" v-model="mapping.value" :field="targetField(create, mapping.fieldId)" label="新增的值"/>
                    <select v-else-if="mapping.source==='field'" v-model="mapping.sourceFieldId" aria-label="來源欄位" class="form-select"><option v-for="f in sourceFieldsFor(table, targetField(create, mapping.fieldId))" :key="f.id" :value="f.id">本筆「{{f.label}}」</option></select>
                    <button type="button" class="btn btn-outline-secondary" aria-label="移除這個欄位值" @click="create.values.splice(mi,1)">×</button>
                  </div>
                  <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="create.values.length>=20 || create.values.length>=targetFields(create).length" @click="addMapping(create)">＋ 欄位值</button>
                </template>
              </fieldset>
              <p v-if="linksBackWhileLocked" class="flow-issue" role="note">⚠ 新增的資料連到本筆，本筆待審或已核准時它也會跟著鎖定。</p>
              <div class="d-flex gap-2 flex-wrap">
                <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!fields.length || actions.length>=10" @click="actions.push({fieldId:'',value:''})">＋ 設定欄位</button>
                <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="creates.length>=3 || !otherTables.length" @click="addCreate">＋ 在另一張表新增一筆</button>
              </div>
            </div>
          </div>
          <label class="d-block mt-3"><input v-model="enabled" type="checkbox"> 啟用</label>
          <div class="d-flex gap-2 mt-3"><button type="submit" class="btn btn-mint" :disabled="(!filledActions.length && !creates.length) || conflict">{{ busy ? '儲存中…' : '儲存規則' }}</button><button type="button" class="btn btn-link" @click="closeEditor">取消</button></div>
        </fieldset>
      </form>
    </SidePanel>
  </section>
</template>
