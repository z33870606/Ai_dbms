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
// 平常是「使用」：只有找資料、新增、修改的工具。管理者按「編輯結構」才出現欄位、連結、規則與簽核。
// 換資料表時保留目前模式（建置時常一張接一張改）；沒有欄位的新表直接進編輯結構。
const building = ref(canManageSchema() && !props.table.fields.some(field => field.isActive));
// 編輯結構裡的三個分頁：表格（在格線上加欄位）、欄位清單（順序與設定）、規則與簽核。
const tab = ref('records');
const records = ref(null);
// 回收區收在「更多」選單：先關選單、焦點回到選單按鈕，關閉回收區後焦點才能回到看得見的按鈕。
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
const modes = [{ id: 'records', label: '表格' }, { id: 'design', label: '欄位清單' }, { id: 'automations', label: '規則與簽核' }];
function startBuilding() { building.value = true; changeTab('records'); }
function stopBuilding() { building.value = false; tab.value = 'records'; }
const visited = ref(new Set(['records']));
// 「代表一筆資料的欄位」是整張表的設定，放在編輯結構的「資料表設定」（不在個別欄位的設定裡）。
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
watch(() => props.table.id, () => {
  tab.value = 'records'; visited.value = new Set(['records']);
  if (!canManageSchema()) building.value = false;
  else if (!props.table.fields.some(field => field.isActive)) building.value = true;
});

defineExpose({
  reloadRecords: () => records.value?.load(),
  hasViewDraft: hasDraft,
  isBusy: () => !!automation.value?.isBusy(),
  allowViewUnload: value => { records.value?.allowViewUnload(value); automation.value?.allowUnload(value); },
});
</script>

<template>
  <section class="workspace-panel">
    <div v-if="building" class="table-header workspace-modebar building-bar">
      <span class="building-label">編輯結構</span>
      <nav class="tabs" aria-label="編輯結構">
        <button v-for="(mode, index) in modes" :id="`mode-${mode.id}`" :key="mode.id" class="tab-button"
          :class="{ active: tab === mode.id }" :aria-pressed="tab === mode.id" type="button"
          @click="changeTab(mode.id)" @keydown="moveMode($event, index)">{{ mode.label }}</button>
      </nav>
      <details class="table-actions ms-auto" @keydown.esc.prevent="$event.currentTarget.open = false; $event.currentTarget.querySelector('summary').focus()" @focusout="!$event.currentTarget.contains($event.relatedTarget) && ($event.currentTarget.open = false)">
        <summary class="btn btn-outline-secondary">資料表設定</summary>
        <div class="table-actions-menu">
          <button class="btn btn-link" type="button" @click="displayOpen = true; $event.currentTarget.closest('details').open = false">代表一筆資料的欄位…</button>
          <button class="btn btn-link text-danger" type="button" @click="$emit('delete-table'); $event.currentTarget.closest('details').open = false">刪除資料表</button>
        </div>
      </details>
      <button class="btn btn-mint" type="button" @click="stopBuilding">完成</button>
    </div>
    <RecordList
      v-show="tab === 'records'"
      ref="records"
      :table="table"
      :building="building"
      @create="$emit('create-record')"
      @edit="$emit('edit-record', $event)"
      @changed="$emit('records-changed')"
      @open-link="$emit('open-link', $event)"
      @open-dashboard="$emit('open-dashboard', $event)"
      @add-field="$emit('create-field')"
      @add-detail="$emit('create-field', 'detail')"
      @add-link="$emit('create-field', 'relation')"
      @table-updated="$emit('table-updated', $event)"
      @field-menu="$emit('rename-field', $event)">
      <template #extra>
        <details class="table-actions" @keydown.esc.prevent="$event.currentTarget.open = false; $event.currentTarget.querySelector('summary').focus()" @focusout="!$event.currentTarget.contains($event.relatedTarget) && ($event.currentTarget.open = false)">
          <summary class="btn btn-outline-secondary">更多</summary>
          <div class="table-actions-menu">
            <button v-if="canEditRecords()" class="btn btn-link" type="button" @click="openImport($event)">匯入資料…</button>
            <button class="btn btn-link" type="button" :disabled="exporting" @click="exportTable($event)">{{ exporting ? '匯出中…' : '匯出 Excel' }}</button>
            <button v-if="canEditRecords()" class="btn btn-link" type="button" @click="openRecycle($event)">回收區（還原刪除的資料）</button>
          </div>
        </details>
        <button v-if="canManageSchema() && !building" class="btn btn-outline-secondary" type="button" @click="startBuilding">編輯結構</button>
      </template>
    </RecordList>
    <section v-if="visited.has('design')" v-show="tab === 'design'" aria-label="欄位清單">
      <FieldList :table="table" :busy="reorderBusy"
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
