<script setup>
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue';
import { api } from '../api';
import { useDraftGuard } from '../useDraftGuard';
import { canManageSchema, store } from '../store';
import { operators, operatorNames } from '../viewQuery';
import RuleValueInput from './RuleValueInput.vue';
import { approvalFlow, approvalTriggers, createPayload, describeRule, enabledCount, friendlyError, logStats, mappingSources, ruleNotes, sortRules, sourceFieldsFor, suggestMappings, writableTarget } from '../flowDiagram';
const props = defineProps({ active: Boolean, table: { type: Object, required: true } });
const emit = defineEmits(['open-table']);
const rules = ref([]), logs = ref([]), busy = ref(false), loading = ref(false), loadError = ref(''), error = ref(''), message = ref(''), conflict = ref(false);
const pending = ref(null), warning = ref(null), nameInput = ref(null);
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
const isApproval = computed(() => approvalTriggers.includes(trigger.value));
const linksBackWhileLocked = computed(() => ['submit','approve'].includes(trigger.value) && creates.value.some(c => c.values.some(m => m.source === 'record')));
const flowRules = computed(() => {
  const notes = ruleNotes(rules.value, props.table.fields, allTables.value);
  return sortRules(rules.value).map((rule, index) => ({ rule, order: index + 1, ...describeRule(rule, props.table.fields, allTables.value), notes: notes.get(rule.id), stats: logStats(logs.value, rule.id) }));
});
const pipeline = computed(() => [
  { title: '檢查欄位', detail: '格式、必填與連結' },
  { title: '自動化規則', detail: `新增時 ${enabledCount(rules.value, 'create')} 條 · 修改時 ${enabledCount(rules.value, 'update')} 條`, current: true },
  { title: '計算', detail: '帶入與公式' },
  { title: '簽核鎖定', detail: '待審、已核准不能改' },
  { title: '寫入', detail: '版本不同會提示衝突' },
  { title: '新增其他表資料', detail: '規則要求時，本筆寫入後才新增' },
  { title: '更新母表', detail: '子表格加總與筆數' },
]);
const approvalSteps = computed(() => {
  const lanes = approvalFlow(rules.value);
  return [
    { trigger: 'submit', title: '草稿或已退回 → 待審', who: '編輯者或管理者在資料詳情「提交已儲存版本」。', rules: lanes.submit },
    { trigger: 'approve', title: '待審 → 已核准', who: '管理者核准（可審自己提交的資料），核准後不能重新編輯。', rules: lanes.approve },
    { trigger: 'reject', title: '待審 → 已退回', who: '管理者退回，必須填寫意見；退回後可修改再提交。', rules: lanes.reject },
  ];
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
async function requestEdit(rule) {
  if (busy.value) return;
  if (draftGuard.hasDraft()) { pending.value = {rule};await nextTick();warning.value?.querySelector('button')?.focus(); }
  else { rule ? applyRule(rule) : reset(); await nextTick(); nameInput.value?.focus(); }
}
async function discard() { const next = pending.value; pending.value=null;next.rule ? applyRule(next.rule) : reset();await nextTick();nameInput.value?.focus(); }
async function keepDraft() { pending.value=null;await nextTick();nameInput.value?.focus(); }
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
  if (busy.value || pending.value || conflict.value) return;
  const problem = draftProblem();
  if (problem) { error.value = problem; return; }
  busy.value=true;error.value='';message.value='';
  try {
    await api(`/api/tables/${props.table.id}/automations${id.value ? '/'+id.value : ''}`, { method:id.value ? 'PUT':'POST', body:{
      name:name.value,enabled:enabled.value,expectedVersion:version.value,definition:{trigger:trigger.value,triggerFieldId:trigger.value==='update'?triggerField.value:null,
        conditions:conditions.value.map(c => c.operator==='empty'?{fieldId:c.fieldId,operator:c.operator}:{...c}),
        actions:filledActions.value.map(a=>a.source==='today'?{fieldId:a.fieldId,source:'today'}:{fieldId:a.fieldId,value:a.value}),
        creates:creates.value.map(createPayload)},
    } });
    reset();message.value='規則已儲存';await load();
  } catch(caught) { conflict.value=caught.status===409;error.value=saveError(caught); }
  finally { busy.value=false; }
}
async function toggle(rule) {
  if (busy.value) return;
  busy.value=true;error.value='';message.value='';
  try {
    await api(`/api/tables/${props.table.id}/automations/${rule.id}`, {method:'PUT',body:{name:rule.name,enabled:!rule.enabled,definition:rule.definition,expectedVersion:rule.version}});
    message.value=rule.enabled?'規則已停用':'規則已啟用';await load();
  } catch(caught) { error.value=caught.status===409?'規則已變更，請重新載入規則與紀錄，確認後再啟停。':caught.status===403?'你目前沒有管理規則的權限。':friendlyError(caught.message); }
  finally { busy.value=false; }
}
function scrollToRule(ruleId) { document.getElementById(`flow-rule-${ruleId}`)?.focus(); }
watch(() => props.active, active => { if (active && !busy.value) load(); });
watch(()=>props.table.id,()=>{reset();pending.value=null;rules.value=[];logs.value=[];load();},{immediate:true});
onBeforeUnmount(()=>{++loadSeq;});
</script>
<template>
  <section class="p-3 automation-panel">
    <div class="flow-head">
      <button type="button" class="btn btn-outline-secondary" :disabled="busy || loading" @click="load">重新載入規則與紀錄</button>
      <button v-if="canManageSchema()" type="button" class="btn btn-mint ms-auto" :disabled="busy" @click="requestEdit(null)">＋ 新增規則</button>
    </div>
    <p v-if="busy" role="status">處理中…</p><p v-if="loading" role="status">載入流程中…</p><p v-if="loadError" role="alert" class="text-danger">{{loadError}}</p><p v-if="error" class="text-danger" role="alert">{{error}}</p><p v-if="message" role="status">{{message}}</p>
    <section class="flow-block" aria-labelledby="flow-pipeline-title">
      <h4 id="flow-pipeline-title" class="h6">儲存一筆資料時，依序處理</h4>
      <ol class="flow-pipeline">
        <li v-for="(step, i) in pipeline" :key="step.title" :class="{ current: step.current }"><span class="flow-no" aria-hidden="true">{{i+1}}</span><span><b>{{step.title}}</b><small>{{step.detail}}</small></span></li>
      </ol>
      <p class="flow-hint">任一步失敗整筆不寫入；規則本身失敗（包括要新增的資料不合格）則略過該規則並記錄錯誤，資料照常儲存。</p>
    </section>
    <section class="flow-block" aria-labelledby="flow-approval-title">
      <h4 id="flow-approval-title" class="h6">簽核流程與連動規則</h4>
      <ol class="flow-transitions flow-approval-lane">
        <li v-for="step in approvalSteps" :key="step.trigger" :data-trigger="step.trigger">
          <div><b>{{step.title}}</b>：{{step.who}}</div>
          <div class="flow-lane-rules">
            <span class="flow-lane-label">{{ {submit:'送審時',approve:'核准時',reject:'退回時'}[step.trigger] }}執行：</span>
            <template v-if="step.rules.length"><button v-for="r in step.rules" :key="r.id" type="button" class="flow-chip flow-chip-rule" @click="scrollToRule(r.id)">{{r.order}}. {{r.name}}</button></template>
            <span v-else class="text-secondary">沒有規則</span>
          </div>
        </li>
      </ol>
      <p class="flow-hint">待審與已核准的資料及其子表格都不能修改。送審、核准、退回時觸發的規則屬於那一步，會在同一次處理中寫入（例如核准日期、新增出貨紀錄），之後照常鎖定。目前每張表都可送審，沒有指定審核人或多關卡。</p>
    </section>
    <section v-if="!loadError" class="flow-block" aria-labelledby="flow-rules-title">
      <h4 id="flow-rules-title" class="h6">自動化規則（依執行順序）</h4>
      <p v-if="!rules.length && !loading" class="text-secondary">尚未建立規則。</p>
      <ol class="flow-rules">
        <li v-for="item in flowRules" :key="item.rule.id">
          <article :id="`flow-rule-${item.rule.id}`" tabindex="-1" class="flow-rule" :class="{ off: !item.rule.enabled, editing: id === item.rule.id }" :aria-label="`第 ${item.order} 條規則：${item.rule.name}`">
            <header class="flow-rule-head">
              <span class="flow-no" aria-hidden="true">{{item.order}}</span><b class="flow-rule-name">{{item.rule.name}}</b>
              <span class="flow-state" :class="{ on: item.rule.enabled }">{{item.rule.enabled ? '啟用' : '停用（不執行）'}}</span>
              <span v-if="id === item.rule.id" class="flow-state">編輯中</span>
              <span v-if="canManageSchema()" class="flow-rule-actions"><button type="button" class="btn btn-sm btn-link" :disabled="busy" @click="requestEdit(item.rule)">編輯規則</button><button type="button" class="btn btn-sm btn-outline-secondary" :disabled="busy" @click="toggle(item.rule)">{{item.rule.enabled?'停用':'啟用'}}</button></span>
            </header>
            <ol class="flow-steps">
              <li><span class="flow-step-tag">當</span><span>{{item.trigger}}</span></li>
              <li><span class="flow-step-tag">如果</span><span v-if="!item.conditions.length">不設條件，每次都執行</span><span v-else><template v-for="(text, i) in item.conditions" :key="i"><template v-if="i">，且 </template>{{text}}</template></span></li>
              <li><span class="flow-step-tag">就</span><span>
                <template v-for="(text, i) in item.actions" :key="i"><template v-if="i">、</template>{{text}}</template>
                <span v-for="(create, i) in item.creates" :key="'c'+i" class="flow-create">
                  在「{{create.tableName}}」新增一筆：{{create.values.join('、')}}
                  <button v-if="create.exists" type="button" class="btn btn-sm btn-link p-0 align-baseline" @click="emit('open-table', create.tableId)">開啟「{{create.tableName}}」</button>
                </span>
              </span></li>
            </ol>
            <p v-for="issue in item.issues" :key="issue" class="flow-issue" role="note">⚠ {{issue}}<template v-if="item.rule.enabled">；執行時會記錄錯誤，請編輯或停用此規則。</template><template v-else>；目前停用不影響資料。</template></p>
            <ul v-if="item.notes.length" class="flow-notes"><li v-for="note in item.notes" :key="note">{{note}}</li></ul>
            <p class="flow-stats">最近紀錄：<template v-if="item.stats.lastAt">成功 {{item.stats.success}} · 條件不符 {{item.stats.skipped}} · <span :class="{ 'text-danger': item.stats.error }">錯誤 {{item.stats.error}}</span> · 最後執行 {{new Date(item.stats.lastAt).toLocaleString()}}</template><template v-else>尚未執行</template>
              <span v-if="item.stats.lastError" class="d-block text-danger">最近錯誤：{{friendlyError(item.stats.lastError)}}</span></p>
          </article>
        </li>
      </ol>
      <details class="context-help"><summary>規則說明</summary><p>新增資料、指定欄位改變，或送審／核准／退回時，依條件更新同一筆資料，或在另一張表新增一筆。啟用的規則依上方編號依序執行，後面的規則可覆蓋前面設定的同一欄位；新增與修改的條件只看使用者輸入的值，簽核時的條件看當下已儲存的資料。規則改的值與新增的資料都不會再觸發其他規則。待審或已核准資料只有該次簽核觸發的規則能寫入。統計只計最近 100 筆執行紀錄。</p></details>
    </section>
    <div v-if="pending" ref="warning" class="alert alert-warning" role="alert" @keydown.esc.prevent="keepDraft">
      <p>目前規則有未儲存修改，是否放棄？</p><button type="button" class="btn btn-outline-secondary me-2" @click="keepDraft">繼續編輯</button><button type="button" class="btn btn-outline-danger" @click="discard">放棄草稿</button>
    </div>
    <div v-if="conflict" class="alert alert-warning"><button type="button" class="btn btn-outline-secondary" :disabled="busy" @click="recover">載入最新規則並保留草稿</button></div>
    <form v-if="canManageSchema()" @submit.prevent="save">
      <fieldset :disabled="busy || !!pending"><h4 class="h6">{{id?'編輯規則':'新增規則'}}</h4>
        <label class="form-field">規則名稱<input ref="nameInput" v-model="name" aria-label="規則名稱" class="form-control" maxlength="200" required></label>
        <label class="me-3"><input v-model="enabled" type="checkbox"> 啟用規則</label>
        <div class="d-flex gap-2 my-2 automation-row"><select v-model="trigger" aria-label="觸發方式" class="form-select"><option value="create">資料新增</option><option value="update">一般欄位修改</option><option value="submit">送審時</option><option value="approve">核准時</option><option value="reject">退回時</option></select>
          <select v-if="trigger==='update'" v-model="triggerField" aria-label="觸發欄位" class="form-select"><option v-for="f in fields" :key="f.id" :value="f.id">{{f.label}}</option></select></div>
        <p v-if="isApproval" class="flow-hint">在簽核的同一步執行；條件看的是當下已儲存的資料。</p>
        <h4 class="h6 mt-3">條件（全部符合；無條件代表每次執行）</h4>
        <div v-for="(condition,i) in conditions" :key="i" class="d-flex gap-2 mb-2 automation-row"><select v-model="condition.fieldId" aria-label="規則條件欄位" class="form-select" @change="condition.operator='eq';condition.value=''"><option v-for="f in fields" :key="f.id" :value="f.id">{{f.label}}</option></select>
          <select v-model="condition.operator" aria-label="規則比較" class="form-select"><option v-for="op in operators(field(condition.fieldId)).filter(o=>['eq','gt','lt','empty'].includes(o))" :key="op" :value="op">{{operatorNames[op]}}</option></select>
          <RuleValueInput v-if="condition.operator!=='empty'" v-model="condition.value" :field="field(condition.fieldId)" label="規則條件值"/><button type="button" class="btn btn-outline-secondary" @click="conditions.splice(i,1)">移除</button></div>
        <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!fields.length || conditions.length>=10" @click="conditions.push({fieldId:fields[0].id,operator:'eq',value:''})">新增規則條件</button>
        <h4 class="h6 mt-3">動作：更新同筆一般欄位</h4>
        <div v-for="(action,i) in actions" :key="i" class="d-flex gap-2 mb-2 automation-row"><select v-model="action.fieldId" aria-label="動作欄位" class="form-select" @change="changeActionField(action)"><option value="" disabled>請選擇要設定的欄位</option><option v-for="f in fields" :key="f.id" :value="f.id">{{f.label}}</option></select>
          <RuleValueInput v-if="action.fieldId && action.value!==null && action.source!=='today'" v-model="action.value" :field="field(action.fieldId)" label="動作值"/>
          <label v-if="field(action.fieldId)?.type==='date'" class="automation-check"><input type="checkbox" :checked="action.source==='today'" @change="setToday(action, $event.target.checked)">今天</label>
          <label v-if="action.fieldId && action.source!=='today'" class="automation-check"><input type="checkbox" :checked="action.value===null" @change="action.value=$event.target.checked?null:''">清空</label>
          <button type="button" class="btn btn-outline-secondary" @click="actions.splice(i,1)">移除</button></div>
        <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!fields.length || actions.length>=10" @click="actions.push({fieldId:fields[0].id,value:''})">新增動作</button>
        <h4 class="h6 mt-3">動作：在另一張表新增一筆</h4>
        <p v-if="!creates.length" class="flow-hint">例如核准後在「出貨紀錄」新增一筆，帶入本筆的品項並連回本筆。</p>
        <fieldset v-for="(create, ci) in creates" :key="ci" class="flow-create-editor" :aria-label="`新增資料動作 ${ci+1}`">
          <div class="d-flex gap-2 mb-2 automation-row">
            <select :value="create.tableId" :aria-label="`新增到哪張表 ${ci+1}`" class="form-select" @change="chooseTarget(create, $event.target.value)"><option value="" disabled>選擇資料表</option><option v-for="t in otherTables" :key="t.id" :value="t.id">{{t.name}}</option></select>
            <button type="button" class="btn btn-outline-secondary" @click="creates.splice(ci,1)">移除新增動作</button>
          </div>
          <p v-if="create.tableId && !tableById(create.tableId)" class="text-danger">目標資料表已刪除，請改選或移除。</p>
          <template v-if="create.tableId && tableById(create.tableId)">
            <p class="flow-hint">已依欄位名稱自動帶入建議；沒有設定的欄位會用表單預設值或留空。</p>
            <div v-for="(mapping, mi) in create.values" :key="mi" class="d-flex gap-2 mb-2 automation-row flow-mapping">
              <select v-model="mapping.fieldId" aria-label="目標欄位" class="form-select" @change="changeTargetField(mapping)"><option v-for="f in targetFields(create)" :key="f.id" :value="f.id">{{f.label}}{{f.required ? '（必填）' : ''}}</option></select>
              <span class="flow-mapping-eq" aria-hidden="true">＝</span>
              <select v-if="targetField(create, mapping.fieldId)" v-model="mapping.source" aria-label="值的來源" class="form-select" @change="changeSource(create, mapping)"><option v-for="s in mappingSources(table, targetField(create, mapping.fieldId))" :key="s.value" :value="s.value">{{s.label}}</option></select>
              <RuleValueInput v-if="mapping.source==='value'" v-model="mapping.value" :field="targetField(create, mapping.fieldId)" label="新增的值"/>
              <select v-else-if="mapping.source==='field'" v-model="mapping.sourceFieldId" aria-label="來源欄位" class="form-select"><option v-for="f in sourceFieldsFor(table, targetField(create, mapping.fieldId))" :key="f.id" :value="f.id">本筆「{{f.label}}」</option></select>
              <button type="button" class="btn btn-outline-secondary" @click="create.values.splice(mi,1)">移除</button>
            </div>
            <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="create.values.length>=20 || create.values.length>=targetFields(create).length" @click="addMapping(create)">新增欄位值</button>
          </template>
        </fieldset>
        <p v-if="linksBackWhileLocked" class="flow-issue" role="note">⚠ 新增的資料連到本筆；本筆待審或已核准期間，它也會跟著鎖定、不能修改。若之後還要修改，請改用文字欄位記錄來源，不要用連結。</p>
        <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="creates.length>=3 || !otherTables.length" @click="addCreate">新增「在另一張表新增一筆」動作</button>
        <div class="d-flex gap-2 mt-3"><button type="submit" class="btn btn-mint" :disabled="(!filledActions.length && !creates.length) || conflict">儲存規則</button><button type="button" class="btn btn-link" @click="requestEdit(null)">清空草稿</button></div>
      </fieldset>
    </form>
    <h4 class="h6 mt-4">最近 100 筆執行紀錄</h4><p v-if="!logs.length && !loading && !loadError">尚無執行紀錄。</p>
    <ul v-if="!loadError" class="automation-logs"><li v-for="log in logs" :key="log.id">{{new Date(log.at).toLocaleString()}} · {{rules.find(r=>r.id===log.ruleId)?.name || log.ruleId}} · {{({success:'成功',skipped:'條件不符',error:'錯誤'})[log.outcome]}} · 資料 {{log.recordId}} <span v-if="log.error" class="text-danger">{{friendlyError(log.error)}}</span></li></ul>
  </section>
</template>
