<script setup>
import { ref } from 'vue';
import { canManageSchema } from '../store';
import FieldList from './FieldList.vue';
import RecordList from './RecordList.vue';
import FormLayoutDesigner from './FormLayoutDesigner.vue';
import AutomationPanel from './AutomationPanel.vue';

defineProps({
  table: { type: Object, required: true },
  recordCount: { type: Number, default: 0 },
  reorderBusy: { type: Boolean, default: false },
});
const emit = defineEmits(['create-record', 'edit-record', 'create-field', 'rename-field', 'delete-field', 'reorder-fields', 'delete-table', 'records-changed', 'open-link', 'table-updated']);
const tab = ref('records');
const records = ref(null);

defineExpose({
  reloadRecords: () => records.value?.load(),
});
</script>

<template>
  <section class="workspace-panel">
    <div class="table-header">
      <div>
        <h2>{{ table.name }}</h2>
        <div class="table-meta">
          <span>{{ table.fields.length }} 個欄位</span>
        </div>
      </div>
      <div class="d-flex flex-wrap gap-2">
        <button v-if="canManageSchema()" class="btn btn-outline-danger" type="button" @click="$emit('delete-table')">刪除 Table</button>
        <button v-if="tab === 'fields' && canManageSchema()" class="btn btn-mint" type="button" @click="$emit('create-field')">＋ 新增欄位</button>
      </div>
    </div>
    <div class="tabs" role="tablist">
      <button class="tab-button" :class="{ active: tab === 'records' }" type="button" @click="tab = 'records'">資料</button>
      <button class="tab-button" :class="{ active: tab === 'fields' }" type="button" @click="tab = 'fields'">欄位</button>
      <button v-if="canManageSchema()" class="tab-button" :class="{ active: tab === 'layout' }" type="button" @click="tab = 'layout'">表單排版</button>
      <button class="tab-button" :class="{ active: tab === 'automations' }" type="button" @click="tab = 'automations'">自動化</button>
    </div>
    <RecordList
      v-if="tab === 'records'"
      ref="records"
      :table="table"
      @create="$emit('create-record')"
      @edit="$emit('edit-record', $event)"
      @changed="$emit('records-changed')"
      @open-link="$emit('open-link', $event)"
      @add-field="$emit('create-field')"
      @field-menu="$emit('rename-field', $event)" />
    <FieldList
      v-else-if="tab === 'fields'"
      :table="table"
      :busy="reorderBusy"
      @rename="$emit('rename-field', $event)"
      @remove="$emit('delete-field', $event)"
      @reorder="$emit('reorder-fields', $event)" />
    <FormLayoutDesigner v-else-if="tab === 'layout' && canManageSchema()" :table="table" @saved="$emit('table-updated', $event)" />
    <AutomationPanel v-else-if="tab === 'automations'" :table="table" />
  </section>
</template>
