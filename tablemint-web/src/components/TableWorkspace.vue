<script setup>
import { computed, nextTick, ref, watch } from 'vue';
import { canEditRecords, canManageSchema, displayFieldOf, showToast } from '../store';
import { downloadWorkbook } from '../api';
import { displayFieldTypes } from '../fieldBatch';
import SidePanel from './SidePanel.vue';
import FieldList from './FieldList.vue';
import RecordList from './RecordList.vue';
import AutomationPanel from './AutomationPanel.vue';

const props = defineProps({
  table: { type: Object, required: true },
  reorderBusy: { type: Boolean, default: false },
});
const emit = defineEmits(['set-display', 'create-record', 'edit-record', 'create-field', 'rename-field', 'reorder-fields', 'delete-table', 'records-changed', 'open-link', 'table-updated', 'open-relations', 'open-table', 'open-dashboard']);
const tab = ref('records');
const designTab = ref('fields');
const records = ref(null);
// 回收區收在「⋯」選單：先關選單、焦點回到「⋯」，關閉回收區後焦點才能回到看得見的按鈕。
function openRecycle(event) {
  const menu = event.currentTarget.closest('details');
  menu.open = false;
  menu.querySelector('summary').focus();
  records.value?.openRecycle();
}
function closeMenu(event) {
  const menu = event.currentTarget.closest('details');
  menu.open = false;
  menu.querySelector('summary').focus();
}
function openImport(event) { closeMenu(event); records.value?.openImport(); }
const exporting = ref(false);
async function exportTable(event) {
  closeMenu(event);
  if (exporting.value) return;
  exporting.value = true;
  try { await downloadWorkbook([props.table.id], props.table.name); }
  catch (caught) { showToast(caught.message, 'error'); }
  finally { exporting.value = false; }
}
// 分組統計改在表頭「⋯ → 分組統計…」，不另設分頁。
const modes = [{ id: 'records', label: '資料' }, { id: 'design', label: '設計' }, { id: 'automations', label: '流程' }];
const visited = ref(new Set(['records']));
// 「代表一筆資料的欄位」是整張表的設定，放在資料表選單（不在個別欄位的設定裡）。
const displayOpen = ref(false);
const displayChoices = computed(() => props.table.fields.filter(item => item.isActive && displayFieldTypes.includes(item.type)));
const automation = ref(null);
const hasDraft = () => !!(records.value?.hasViewDraft() || automation.value?.hasDraft());
function changeTab(next) { tab.value = next; visited.value.add(next); }
async function moveMode(event, index) {
  if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return;
  event.preventDefault();
  const count = modes.length;
  const next = event.key === 'Home' ? 0 : event.key === 'End' ? count - 1 : (index + (event.key === 'ArrowRight' ? 1 : -1) + count) % count;
  changeTab(modes[next].id);
  await nextTick(); document.getElementById(`mode-${modes[next].id}`)?.focus();
}
// 設計頁「＋ 新增欄位」與表格表頭「＋」同一組選項：計算欄回到表格上建，其他欄位與子表格開面板。
async function addCalc(event) {
  event.currentTarget.closest('details').open = false;
  changeTab('records');
  await nextTick();
  records.value?.startCalc();
}
function addOther(event, mode) {
  event.currentTarget.closest('details').open = false;
  emit('create-field', mode);
}
watch(() => props.table.id, () => { tab.value = 'records'; designTab.value = 'fields'; visited.value = new Set(['records']); });

defineExpose({
  reloadRecords: () => records.value?.load(),
  hasViewDraft: hasDraft,
  isBusy: () => !!automation.value?.isBusy(),
  allowViewUnload: value => { records.value?.allowViewUnload(value); automation.value?.allowUnload(value); },
});
</script>

<template>
  <section class="workspace-panel">
    <div class="table-header workspace-modebar">
    <nav class="tabs" aria-label="工作模式">
      <button v-for="(mode, index) in modes" :id="`mode-${mode.id}`" :key="mode.id" class="tab-button"
        :class="{ active: tab === mode.id }" :aria-pressed="tab === mode.id" type="button"
        @click="changeTab(mode.id)" @keydown="moveMode($event, index)">{{ mode.label }}</button>
    </nav>

      <details class="table-actions" @keydown.esc.prevent="$event.currentTarget.open = false; $event.currentTarget.querySelector('summary').focus()" @focusout="!$event.currentTarget.contains($event.relatedTarget) && ($event.currentTarget.open = false)">
        <summary class="btn btn-outline-secondary" aria-label="資料表選單">⋯</summary>
        <div class="table-actions-menu">
          <button v-if="canEditRecords()" class="btn btn-link" type="button" @click="openImport($event)">匯入資料…</button>
          <button class="btn btn-link" type="button" :disabled="exporting" @click="exportTable($event)">{{ exporting ? '匯出中…' : '匯出 Excel' }}</button>
          <button v-if="canEditRecords()" class="btn btn-link" type="button" @click="openRecycle($event)">回收區</button>
          <button v-if="canManageSchema()" class="btn btn-link" type="button" @click="displayOpen = true; $event.currentTarget.closest('details').open = false">代表一筆資料的欄位…</button>
          <button v-if="canManageSchema()" class="btn btn-link text-danger" type="button" @click="$emit('delete-table'); $event.currentTarget.closest('details').open = false">刪除資料表</button>
        </div>
      </details>
    </div>
    <RecordList
      v-show="tab === 'records'"
      ref="records"
      :table="table"
      @create="$emit('create-record')"
      @edit="$emit('edit-record', $event)"
      @changed="$emit('records-changed')"
      @open-link="$emit('open-link', $event)"
      @open-dashboard="$emit('open-dashboard', $event)"
      @add-field="$emit('create-field')"
      @add-detail="$emit('create-field', 'detail')"
      @add-link="$emit('create-field', 'relation')"
      @table-updated="$emit('table-updated', $event)"
      @field-menu="$emit('rename-field', $event)" />
    <section v-if="visited.has('design')" v-show="tab === 'design'" aria-label="資料表設計">
      <nav class="workspace-subnav" aria-label="設計工具">
        <details v-if="designTab === 'fields' && canManageSchema()" class="table-actions ms-auto"
          @keydown.esc.prevent="$event.currentTarget.open = false; $event.currentTarget.querySelector('summary').focus()"
          @focusout="!$event.currentTarget.contains($event.relatedTarget) && ($event.currentTarget.open = false)">
          <summary class="btn btn-mint">＋ 新增欄位</summary>
          <div class="table-actions-menu add-field-choices">
            <button class="btn btn-link" type="button" @click="addOther($event)"><b>一般欄位</b><small>文字、數字、日期、單選</small></button>
            <button class="btn btn-link" type="button" @click="addOther($event, 'relation')"><b>連結其他資料表</b><small>例如訂單選客戶</small></button>
            <button class="btn btn-link" type="button" @click="addOther($event, 'detail')"><b>子表格</b><small>每筆底下再列多筆，例如訂單明細</small></button>
            <button class="btn btn-link" type="button" @click="addCalc"><b>計算欄</b><small>用其他欄位算，像 Excel 打 =</small></button>
          </div>
        </details>
      </nav>
      <FieldList v-show="designTab === 'fields'" :table="table" :busy="reorderBusy"
        @rename="$emit('rename-field', $event)" @reorder="$emit('reorder-fields', $event)" />
    </section>
    <SidePanel v-if="displayOpen" title="代表一筆資料的欄位" @close="displayOpen = false">
      <label class="form-field">其他表連到「{{ table.name }}」時，選單和格子顯示
        <select class="form-select" :value="displayFieldOf(table)?.id || ''" @change="$emit('set-display', $event.target.value); displayOpen = false">
          <option v-if="!displayFieldOf(table)" value="" disabled>（未設定）</option>
          <option v-for="item in displayChoices" :key="item.id" :value="item.id">{{ item.label }}</option>
        </select>
      </label>
    </SidePanel>
    <AutomationPanel v-if="visited.has('automations')" v-show="tab === 'automations'" ref="automation" :active="tab === 'automations'" :table="table" @open-table="$emit('open-table', $event)" @table-updated="$emit('table-updated', $event)" />
  </section>
</template>
