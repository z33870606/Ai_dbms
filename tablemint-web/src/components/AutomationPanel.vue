<script setup>
import { computed, ref, watch } from 'vue';
import { api } from '../api';
import { canManageSchema } from '../store';
import { operators, operatorNames } from '../viewQuery';
import RuleValueInput from './RuleValueInput.vue';
const props = defineProps({ table: { type: Object, required: true } });
const rules = ref([]), logs = ref([]), busy = ref(false), error = ref(''), message = ref('');
const id = ref(''), version = ref(0), name = ref(''), enabled = ref(true), trigger = ref('create'), triggerField = ref(''), conditions = ref([]), actions = ref([]);
const fields = computed(() => props.table.fields.filter(f => f.isActive && !['formula','lookup'].includes(f.type)));
const field = id => fields.value.find(f => f.id === id);
function reset() { id.value='';version.value=0;name.value='';enabled.value=true;trigger.value='create';triggerField.value=fields.value[0]?.id || '';conditions.value=[];actions.value=fields.value.length ? [{fieldId:fields.value[0].id,value:''}] : []; }
async function load() {
  busy.value=true; error.value='';
  try { [rules.value, logs.value] = await Promise.all([api(`/api/tables/${props.table.id}/automations`), api(`/api/tables/${props.table.id}/automations/logs`)]); }
  catch(caught) { error.value=caught.message; } finally { busy.value=false; }
}
function edit(rule) {
  id.value=rule.id;version.value=rule.version;name.value=rule.name;enabled.value=rule.enabled;
  trigger.value=rule.definition.trigger;triggerField.value=rule.definition.triggerFieldId || fields.value[0]?.id || '';
  conditions.value=JSON.parse(JSON.stringify(rule.definition.conditions || [])); actions.value=JSON.parse(JSON.stringify(rule.definition.actions || []));
}
async function save() {
  busy.value=true;error.value='';message.value='';
  try {
    await api(`/api/tables/${props.table.id}/automations${id.value ? '/'+id.value : ''}`, { method:id.value ? 'PUT':'POST', body:{
      name:name.value,enabled:enabled.value,expectedVersion:version.value,definition:{trigger:trigger.value,triggerFieldId:trigger.value==='update'?triggerField.value:null,
        conditions:conditions.value.map(c => c.operator==='empty'?{fieldId:c.fieldId,operator:c.operator}:{...c}),actions:actions.value.map(a=>({...a}))},
    } });
    reset();await load();message.value='規則已儲存';
  } catch(caught) { error.value=caught.status===409?'規則已被其他人修改；草稿保留，請重新載入規則後再編輯。':caught.message; }
  finally { busy.value=false; }
}
async function toggle(rule) {
  busy.value=true;error.value='';
  try { await api(`/api/tables/${props.table.id}/automations/${rule.id}`, {method:'PUT',body:{name:rule.name,enabled:!rule.enabled,definition:rule.definition,expectedVersion:rule.version}});await load(); }
  catch(caught) { error.value=caught.message; } finally { busy.value=false; }
}
watch(()=>props.table.id,()=>{reset();load();},{immediate:true});
</script>
<template>
  <section class="p-3 automation-panel">
    <h3 class="h5">同筆自動化</h3>
    <p>新增資料或指定欄位改變時，檢查條件並更新同筆資料。規則造成的修改不再觸發規則；失敗的規則略過並記錄。簽核鎖仍適用。</p>
    <p v-if="busy" role="status">處理中…</p><p v-if="error" class="text-danger" role="alert">{{error}}</p><p v-if="message" role="status">{{message}}</p>
    <button type="button" class="btn btn-outline-secondary mb-2" :disabled="busy" @click="load">重新載入規則與紀錄</button>
    <p v-if="!rules.length && !busy">尚未建立規則。</p>
    <ul><li v-for="rule in rules" :key="rule.id" class="mb-2">{{rule.name}} · {{rule.enabled?'啟用':'停用'}} <template v-if="canManageSchema()"><button type="button" class="btn btn-sm btn-link" :disabled="busy" @click="edit(rule)">編輯規則</button><button type="button" class="btn btn-sm btn-outline-secondary" :disabled="busy" @click="toggle(rule)">{{rule.enabled?'停用':'啟用'}}</button></template></li></ul>
    <form v-if="canManageSchema()" @submit.prevent="save">
      <fieldset :disabled="busy"><h4 class="h6">{{id?'編輯規則':'新增規則'}}</h4>
        <label class="form-field">規則名稱<input v-model="name" aria-label="規則名稱" class="form-control" maxlength="200" required></label>
        <label class="me-3"><input v-model="enabled" type="checkbox"> 啟用規則</label>
        <div class="d-flex gap-2 my-2"><select v-model="trigger" aria-label="觸發方式" class="form-select"><option value="create">資料新增</option><option value="update">一般欄位修改</option></select>
          <select v-if="trigger==='update'" v-model="triggerField" aria-label="觸發欄位" class="form-select"><option v-for="f in fields" :key="f.id" :value="f.id">{{f.label}}</option></select></div>
        <h4 class="h6 mt-3">條件（全部符合；無條件代表每次執行）</h4>
        <div v-for="(condition,i) in conditions" :key="i" class="d-flex gap-2 mb-2"><select v-model="condition.fieldId" aria-label="規則條件欄位" class="form-select" @change="condition.operator='eq';condition.value=''"><option v-for="f in fields" :key="f.id" :value="f.id">{{f.label}}</option></select>
          <select v-model="condition.operator" aria-label="規則比較" class="form-select"><option v-for="op in operators(field(condition.fieldId)).filter(o=>['eq','gt','lt','empty'].includes(o))" :key="op" :value="op">{{operatorNames[op]}}</option></select>
          <RuleValueInput v-if="condition.operator!=='empty'" v-model="condition.value" :field="field(condition.fieldId)" label="規則條件值"/><button type="button" class="btn btn-outline-secondary" @click="conditions.splice(i,1)">移除</button></div>
        <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!fields.length || conditions.length>=10" @click="conditions.push({fieldId:fields[0].id,operator:'eq',value:''})">新增規則條件</button>
        <h4 class="h6 mt-3">動作：更新同筆一般欄位</h4>
        <div v-for="(action,i) in actions" :key="i" class="d-flex gap-2 mb-2"><select v-model="action.fieldId" aria-label="動作欄位" class="form-select" @change="action.value=''"><option v-for="f in fields" :key="f.id" :value="f.id">{{f.label}}</option></select>
          <RuleValueInput v-if="action.value!==null" v-model="action.value" :field="field(action.fieldId)" label="動作值"/><label><input type="checkbox" :checked="action.value===null" @change="action.value=$event.target.checked?null:''">清空</label>
          <button type="button" class="btn btn-outline-secondary" @click="actions.splice(i,1)">移除</button></div>
        <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="!fields.length || actions.length>=10" @click="actions.push({fieldId:fields[0].id,value:''})">新增動作</button>
        <div class="d-flex gap-2 mt-3"><button type="submit" class="btn btn-mint" :disabled="!actions.length">儲存規則</button><button type="button" class="btn btn-link" @click="reset">清空草稿</button></div>
      </fieldset>
    </form>
    <h4 class="h6 mt-4">最近 100 筆執行紀錄</h4><p v-if="!logs.length && !busy">尚無執行紀錄。</p>
    <ul class="automation-logs"><li v-for="log in logs" :key="log.id">{{new Date(log.at).toLocaleString()}} · {{rules.find(r=>r.id===log.ruleId)?.name || log.ruleId}} · {{({success:'成功',skipped:'條件不符',error:'錯誤'})[log.outcome]}} · 資料 {{log.recordId}} <span v-if="log.error" class="text-danger">{{log.error}}</span></li></ul>
  </section>
</template>
