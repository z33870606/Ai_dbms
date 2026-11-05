<script setup>
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue';
import { api } from '../api';
import { useDraftGuard } from '../useDraftGuard';
import { canManageSchema } from '../store';
import { operators, operatorNames } from '../viewQuery';
import RuleValueInput from './RuleValueInput.vue';
import { describeRule, enabledCount, friendlyError, logStats, ruleNotes, sortRules } from '../flowDiagram';
const props = defineProps({ active: Boolean, table: { type: Object, required: true } });
const rules = ref([]), logs = ref([]), busy = ref(false), loading = ref(false), loadError = ref(''), error = ref(''), message = ref(''), conflict = ref(false);
const pending = ref(null), warning = ref(null), nameInput = ref(null);
const id = ref(''), version = ref(0), name = ref(''), enabled = ref(true), trigger = ref('create'), triggerField = ref(''), conditions = ref([]), actions = ref([]);
const snapshot = () => ({ name:name.value, enabled:enabled.value, trigger:trigger.value, triggerField:triggerField.value, conditions:conditions.value, actions:actions.value });
const clone = value => JSON.parse(JSON.stringify(value));
const draftGuard = useDraftGuard(() => JSON.stringify({ id:id.value, ...snapshot() }), busy);
defineExpose(draftGuard);
const fields = computed(() => props.table.fields.filter(f => f.isActive && !['formula','lookup'].includes(f.type)));
const field = id => fields.value.find(f => f.id === id);
const flowRules = computed(() => {
  const notes = ruleNotes(rules.value, props.table.fields);
  return sortRules(rules.value).map((rule, index) => ({ rule, order: index + 1, ...describeRule(rule, props.table.fields), notes: notes.get(rule.id), stats: logStats(logs.value, rule.id) }));
});
const pipeline = computed(() => [
  { title: '檢查欄位', detail: '格式、必填與連結' },
  { title: '自動化規則', detail: `新增時 ${enabledCount(rules.value, 'create')} 條 · 修改時 ${enabledCount(rules.value, 'update')} 條`, current: true },
  { title: '計算', detail: '帶入與公式' },
  { title: '簽核鎖定', detail: '待審、已核准不能改' },
  { title: '寫入', detail: '版本不同會提示衝突' },
  { title: '更新母表', detail: '明細加總與計數' },
]);
let original, loadSeq = 0;
function markSaved() { original = clone(snapshot()); draftGuard.markSaved(); }
function reset() { id.value='';version.value=0;name.value='';enabled.value=true;trigger.value='create';triggerField.value=fields.value[0]?.id || '';conditions.value=[];actions.value=fields.value.length ? [{fieldId:fields.value[0].id,value:''}] : [];error.value='';conflict.value=false;markSaved(); }
async function load() {
  const current = ++loadSeq, tableId = props.table.id;
  loading.value=true;loadError.value='';
  try {
    const values = await Promise.all([api(`/api/tables/${tableId}/automations`), api(`/api/tables/${tableId}/automations/logs`)]);
    if (current === loadSeq) [rules.value, logs.value] = values;
  } catch(caught) { if (current === loadSeq) loadError.value=caught.status===403?'你目前沒有讀取流程的權限。':caught.message; }
  finally { if (current === loadSeq) loading.value=false; }
}
function applyRule(rule) {
  id.value=rule.id;version.value=rule.version;name.value=rule.name;enabled.value=rule.enabled;
  trigger.value=rule.definition.trigger;triggerField.value=rule.definition.triggerFieldId || fields.value[0]?.id || '';
  conditions.value=clone(rule.definition.conditions || []);actions.value=clone(rule.definition.actions || []);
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
    message.value='已載入最新版本並保留修改。請檢查後再儲存；雙方修改同一區段時採用你的草稿。';
  } catch(caught) { error.value=caught.message; }
  finally { busy.value=false; }
}
async function save() {
  if (busy.value || pending.value || conflict.value) return;
  busy.value=true;error.value='';message.value='';
  try {
    await api(`/api/tables/${props.table.id}/automations${id.value ? '/'+id.value : ''}`, { method:id.value ? 'PUT':'POST', body:{
      name:name.value,enabled:enabled.value,expectedVersion:version.value,definition:{trigger:trigger.value,triggerFieldId:trigger.value==='update'?triggerField.value:null,
        conditions:conditions.value.map(c => c.operator==='empty'?{fieldId:c.fieldId,operator:c.operator}:{...c}),actions:actions.value.map(a=>({...a}))},
    } });
    reset();message.value='規則已儲存';await load();
  } catch(caught) { conflict.value=caught.status===409;error.value=conflict.value?'規則已被其他人修改，草稿仍保留。':caught.status===403?'你目前沒有管理規則的權限。':caught.message; }
  finally { busy.value=false; }
}
async function toggle(rule) {
  if (busy.value) return;
  busy.value=true;error.value='';message.value='';
  try {
    await api(`/api/tables/${props.table.id}/automations/${rule.id}`, {method:'PUT',body:{name:rule.name,enabled:!rule.enabled,definition:rule.definition,expectedVersion:rule.version}});
    message.value=rule.enabled?'規則已停用':'規則已啟用';await load();
  } catch(caught) { error.value=caught.status===409?'規則已變更，請重新載入規則與紀錄，確認後再啟停。':caught.status===403?'你目前沒有管理規則的權限。':caught.message; }
  finally { busy.value=false; }
}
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
      <p class="flow-hint">任一步失敗整筆不寫入；規則本身失敗則略過該規則並記錄錯誤，資料照常儲存。</p>
    </section>
    <section v-if="!loadError" class="flow-block" aria-labelledby="flow-rules-title">
      <h4 id="flow-rules-title" class="h6">同筆自動化（依執行順序）</h4>
      <p v-if="!rules.length && !loading" class="text-secondary">尚未建立規則。</p>
      <ol class="flow-rules">
        <li v-for="item in flowRules" :key="item.rule.id">
          <article class="flow-rule" :class="{ off: !item.rule.enabled, editing: id === item.rule.id }" :aria-label="`第 ${item.order} 條規則：${item.rule.name}`">
            <header class="flow-rule-head">
              <span class="flow-no" aria-hidden="true">{{item.order}}</span><b class="flow-rule-name">{{item.rule.name}}</b>
              <span class="flow-state" :class="{ on: item.rule.enabled }">{{item.rule.enabled ? '啟用' : '停用（不執行）'}}</span>
              <span v-if="id === item.rule.id" class="flow-state">編輯中</span>
              <span v-if="canManageSchema()" class="flow-rule-actions"><button type="button" class="btn btn-sm btn-link" :disabled="busy" @click="requestEdit(item.rule)">編輯規則</button><button type="button" class="btn btn-sm btn-outline-secondary" :disabled="busy" @click="toggle(item.rule)">{{item.rule.enabled?'停用':'啟用'}}</button></span>
            </header>
            <ol class="flow-steps">
              <li><span class="flow-step-tag">當</span><span>{{item.trigger}}</span></li>
              <li><span class="flow-step-tag">如果</span><span v-if="!item.conditions.length">不設條件，每次都執行</span><span v-else><template v-for="(text, i) in item.conditions" :key="i"><template v-if="i">，且 </template>{{text}}</template></span></li>
              <li><span class="flow-step-tag">就</span><span><template v-for="(text, i) in item.actions" :key="i"><template v-if="i">、</template>{{text}}</template></span></li>
            </ol>
            <p v-for="issue in item.issues" :key="issue" class="flow-issue" role="note">⚠ {{issue}}<template v-if="item.rule.enabled">；執行時會記錄錯誤，請編輯或停用此規則。</template><template v-else>；目前停用不影響資料。</template></p>
            <ul v-if="item.notes.length" class="flow-notes"><li v-for="note in item.notes" :key="note">{{note}}</li></ul>
            <p class="flow-stats">最近紀錄：<template v-if="item.stats.lastAt">成功 {{item.stats.success}} · 條件不符 {{item.stats.skipped}} · <span :class="{ 'text-danger': item.stats.error }">錯誤 {{item.stats.error}}</span> · 最後執行 {{new Date(item.stats.lastAt).toLocaleString()}}</template><template v-else>尚未執行</template>
              <span v-if="item.stats.lastError" class="d-block text-danger">最近錯誤：{{friendlyError(item.stats.lastError)}}</span></p>
          </article>
        </li>
      </ol>
      <details class="context-help"><summary>規則說明</summary><p>新增資料或指定欄位改變時，依條件更新同一筆資料。啟用的規則依上方編號依序執行，後面的規則可覆蓋前面設定的同一欄位；條件只看使用者輸入的值。規則改的值不會再觸發其他規則，待審或已核准資料不能修改。統計只計最近 100 筆執行紀錄。</p></details>
    </section>
    <section class="flow-block" aria-labelledby="flow-approval-title">
      <h4 id="flow-approval-title" class="h6">簽核流程</h4>
      <div class="flow-approval" aria-hidden="true"><span class="flow-chip">草稿</span><span class="flow-arrow">→</span><span class="flow-chip">待審</span><span class="flow-arrow">→</span><span class="flow-chip done">已核准 · 鎖定</span><span class="flow-chip back">待審 ⇄ 已退回</span></div>
      <ul class="flow-transitions">
        <li><b>草稿或已退回 → 待審</b>：編輯者或管理者在資料詳情「提交已儲存版本」。</li>
        <li><b>待審 → 已核准</b>：管理者核准（可審自己提交的資料），核准後不能重新編輯。</li>
        <li><b>待審 → 已退回</b>：管理者退回，必須填寫意見；退回後可修改再提交。</li>
      </ul>
      <p class="flow-hint">待審與已核准的資料及其明細都不能修改，自動化也不會改到。目前每張表都可送審，沒有指定審核人或多關卡。</p>
    </section>
    <div v-if="pending" ref="warning" class="alert alert-warning" role="alert" @keydown.esc.prevent="keepDraft">
      <p>目前規則有未儲存修改，是否放棄？</p><button type="button" class="btn btn-outline-secondary me-2" @click="keepDraft">繼續編輯</button><button type="button" class="btn btn-outline-danger" @click="discard">放棄草稿</button>
    </div>
    <div v-if="conflict" class="alert alert-warning"><button type="button" class="btn btn-outline-secondary" :disabled="busy" @click="recover">載入最新規則並保留草稿</button></div>
    <form v-if="canManageSchema()" @submit.prevent="save">
      <fieldset :disabled="busy || !!pending"><h4 class="h6">{{id?'編輯規則':'新增規則'}}</h4>
        <label class="form-field">規則名稱<input ref="nameInput" v-model="name" aria-label="規則名稱" class="form-control" maxlength="200" required></label>
        <label class="me-3"><input v-model="enabled" type="checkbox"> 啟用規則</label>
        <div class="d-flex gap-2 my-2 automation-row"><select v-model="trigger" aria-label="觸發方式" class="form-select"><option value="create">資料新增</option><option value="update">一般欄位修改</option></select>
          <select v-if="trigger==='update'" v-model="triggerField" aria-label="觸發欄位" class="form-select"><option v-for="f in fields" :key="f.id" :value="f.id">{{f.label}}</option></select></div>
        <h4 class="h6 mt-3">條件（全部符合；無條件代表每次執行）</h4>
        <div v-for="(condition,i) in conditions" :key="i" class="d-flex gap-2 mb-2 automation-row"><select v-model="condition.fieldId" aria-label="規則條件欄位" class="form-select" @change="condition.operator='eq';condition.value=''"><option v-for="f in fields" :key="f.id" :value="f.id">{{f.label}}</option></select>
          <select v-model="condition.operator" aria-label="規則比較" class="form-select"><option v-for="op in operators(field(condition.fieldId)).filter(o=>['eq','gt','lt','empty'].includes(o))" :key="op" :value="op">{{operatorNames[op]}}</option></select>
          <RuleValueInput v-if="condition.operator!=='empty'" v-model="condition.value" :field="field(condition.fieldId)" label="規則條件值"/><button type="button" class="btn btn-outline-secondary" @click="conditions.splice(i,1)">移除</button></div>
        <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!fields.length || conditions.length>=10" @click="conditions.push({fieldId:fields[0].id,operator:'eq',value:''})">新增規則條件</button>
        <h4 class="h6 mt-3">動作：更新同筆一般欄位</h4>
        <div v-for="(action,i) in actions" :key="i" class="d-flex gap-2 mb-2 automation-row"><select v-model="action.fieldId" aria-label="動作欄位" class="form-select" @change="action.value=''"><option v-for="f in fields" :key="f.id" :value="f.id">{{f.label}}</option></select>
          <RuleValueInput v-if="action.value!==null" v-model="action.value" :field="field(action.fieldId)" label="動作值"/><label><input type="checkbox" :checked="action.value===null" @change="action.value=$event.target.checked?null:''">清空</label>
          <button type="button" class="btn btn-outline-secondary" @click="actions.splice(i,1)">移除</button></div>
        <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!fields.length || actions.length>=10" @click="actions.push({fieldId:fields[0].id,value:''})">新增動作</button>
        <div class="d-flex gap-2 mt-3"><button type="submit" class="btn btn-mint" :disabled="!actions.length || conflict">儲存規則</button><button type="button" class="btn btn-link" @click="requestEdit(null)">清空草稿</button></div>
      </fieldset>
    </form>
    <h4 class="h6 mt-4">最近 100 筆執行紀錄</h4><p v-if="!logs.length && !loading && !loadError">尚無執行紀錄。</p>
    <ul v-if="!loadError" class="automation-logs"><li v-for="log in logs" :key="log.id">{{new Date(log.at).toLocaleString()}} · {{rules.find(r=>r.id===log.ruleId)?.name || log.ruleId}} · {{({success:'成功',skipped:'條件不符',error:'錯誤'})[log.outcome]}} · 資料 {{log.recordId}} <span v-if="log.error" class="text-danger">{{friendlyError(log.error)}}</span></li></ul>
  </section>
</template>
