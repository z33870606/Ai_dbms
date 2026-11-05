<script setup>
import { computed, nextTick, ref } from 'vue';
import { api } from '../api';
import { canManageSchema, loadTables, store } from '../store';
import SchemaPanel from './SchemaPanel.vue';
import TableForm from './TableForm.vue';
import ImportForm from './MultiImportForm.vue';
import PresetsPanel from './PresetsPanel.vue';
const emit = defineEmits(['close', 'created']);
const mode = ref('table'), editor = ref(null), panel = ref(null), pending = ref(''), warning = ref(null);
const busy = ref(false), error = ref(''), demoCreated = ref(false);
const working = computed(() => busy.value || !!editor.value?.isBusy?.());
const dirty = computed(() => !!editor.value?.hasDraft?.());
const modes = [['table','空白資料表'],['import','Excel／CSV 匯入'],['templates','範本與常用欄位']];
async function switchMode(next) {
  if (next === mode.value || working.value) return;
  if (dirty.value) { pending.value=next;await nextTick();warning.value?.querySelector('button')?.focus(); }
  else { mode.value=next;error.value=''; }
}
function discard() { if (!working.value) { mode.value=pending.value;pending.value='';error.value=''; } }
async function create(payload) {
  if (working.value) return;
  busy.value=true;error.value='';
  try { emit('created', await api('/api/tables', {method:'POST',body:payload})); }
  catch(caught) { error.value=caught.status===403?'你目前沒有建立資料表的權限。':caught.message; }
  finally { busy.value=false; }
}
async function demo() {
  if (working.value) return;
  busy.value=true;error.value='';
  try {
    if (!demoCreated.value) { await api('/api/demo/orders', {method:'POST'});demoCreated.value=true; }
    await loadTables();
    const table=store.tables.find(t=>t.name==='訂單主檔');
    if (table) emit('created', table);
    else error.value='範例已建立，請重新載入資料表清單。';
  } catch(caught) {
    error.value=caught.body?.code==='demo_already_present'?'工作區已有訂單範例，未重複建立。':demoCreated.value?'範例已建立，但清單讀取失敗；可重試開啟。':caught.message;
  } finally { busy.value=false; }
}
defineExpose({ hasDraft: () => dirty.value, isBusy: () => working.value, requestClose: () => panel.value?.requestClose() });
</script>
<template>
  <SchemaPanel ref="panel" title="建立與範本" :dirty="dirty" :busy="working" @close="emit('close')">
    <template v-if="canManageSchema()">
      <nav class="tabs creation-tabs" aria-label="建立方式">
        <button v-for="[key,label] in modes" :key="key" type="button" class="tab-button" :class="{active:mode===key}" :aria-pressed="mode===key" :disabled="working" @click="switchMode(key)">{{label}}</button>
      </nav>
      <div v-if="pending" ref="warning" class="alert alert-warning" role="alert">
        <p>切換建立方式會放棄未儲存內容。</p><button type="button" class="btn btn-outline-secondary me-2" @click="pending=''">繼續編輯</button><button type="button" class="btn btn-outline-danger" @click="discard">放棄並切換</button>
      </div>
      <p v-if="busy" role="status">處理中…</p><p v-if="error" role="alert" class="text-danger">{{error}}</p>
      <fieldset :disabled="busy || !!pending">
        <TableForm v-if="mode==='table'" ref="editor" :busy="busy" @save="create" @close="panel.requestClose()" />
        <ImportForm v-else-if="mode==='import'" ref="editor" @imported="emit('created',$event)" @close="panel.requestClose()" />
        <template v-else>
          <section class="creation-example">
            <div><h3 class="h6">訂單範例</h3><p class="small text-secondary mb-0">建立客戶、商品、訂單與明細，包含範例資料。</p></div>
            <button class="btn btn-outline-secondary" type="button" :disabled="working || dirty" @click="demo">{{demoCreated ? '重試開啟範例' : '匯入訂單範例'}}</button>
          </section>
          <h3 class="h6">常用欄位</h3>
          <PresetsPanel ref="editor" :show-title="false" />
        </template>
      </fieldset>
    </template>
    <p v-else role="alert">只有管理者可以建立資料表與管理範本。</p>
  </SchemaPanel>
</template>
