<script setup>
import { computed, ref, watch } from 'vue';
import { api } from '../api';
import { store } from '../store';
import { describeRule } from '../flowDiagram';
import { flowLanes } from '../flowMap';
import { dataDirectory } from '../dataArea';

// 「流程」最上面的流程圖：每張主要的表一條線，步驟是狀態，標出規則、簽核與按鈕；點一步才展開那一步的規則（2026-12-01）。
const props = defineProps({ currentTableId: { type: String, default: '' }, version: { type: Number, default: 0 } });
const emit = defineEmits(['open-table']);
const rulesByTable = ref({}), loading = ref(false), loadError = ref(''), opened = ref('');
let seq = 0;

const mainTables = computed(() => dataDirectory(store.tables).find(group => group.key === 'main')?.rows.filter(row => row.depth === 0).map(row => row.table) || []);
const lanes = computed(() => flowLanes(store.tables, rulesByTable.value, store.pages));
const openedStep = computed(() => {
  for (const lane of lanes.value) for (const step of lane.steps) if (`${lane.table.id}:${step.key}` === opened.value) return { lane, step };
  return null;
});

async function load() {
  const current = ++seq;
  loading.value = true; loadError.value = '';
  try {
    const entries = await Promise.all(mainTables.value.map(async table => [table.id, await api(`/api/tables/${table.id}/automations`)]));
    if (current === seq) rulesByTable.value = Object.fromEntries(entries);
  } catch (error) { if (current === seq) loadError.value = error.message; }
  finally { if (current === seq) loading.value = false; }
}
watch(() => [props.version, mainTables.value.map(table => table.id).join()], load, { immediate: true });

const toggle = (lane, step) => { const key = `${lane.table.id}:${step.key}`; opened.value = opened.value === key ? '' : key; };
const ruleText = (rule, table) => {
  const text = describeRule(rule, table.fields, store.tables);
  const then = [...text.actions, ...text.creates.map(create => `在「${create.tableName}」新增一筆`)].join('、');
  return `當${text.trigger}${text.conditions.length ? `，如果${text.conditions.join('，且')}` : ''}，就${then}`;
};
</script>

<template>
  <section class="flow-map" aria-label="流程圖">
    <p v-if="loadError" class="text-danger small" role="alert">流程圖讀取失敗：{{ loadError }} <button type="button" class="btn btn-sm btn-link p-0 align-baseline" @click="load">重試</button></p>
    <p v-else-if="!lanes.length && !loading" class="small text-secondary mb-0">還沒有可以畫成流程的表：表裡有「狀態」這類單選欄，或有規則、簽核，這裡就會出現。</p>
    <ol class="flow-lanes">
      <li v-for="lane in lanes" :key="lane.table.id" class="flow-lane" :class="{ current: lane.table.id === currentTableId }">
        <button type="button" class="flow-lane-name" :aria-current="lane.table.id === currentTableId ? 'true' : undefined" @click="emit('open-table', lane.table.id)">{{ lane.table.name }}</button>
        <ol class="flow-lane-steps" :aria-label="`${lane.table.name}的步驟`">
          <li v-for="step in lane.steps" :key="step.key">
            <button type="button" class="flow-node" :class="[step.kind, { open: opened === `${lane.table.id}:${step.key}`, quiet: !step.rules.length && !step.buttons.length && step.kind !== 'approval' }]"
              :aria-expanded="String(opened === `${lane.table.id}:${step.key}`)" @click="toggle(lane, step)">
              <b>{{ step.label }}</b>
              <small v-if="step.kind === 'approval'" class="flow-badge approval">簽核</small>
              <small v-if="step.rules.length" class="flow-badge">規則 {{ step.rules.length }}</small>
              <small v-if="step.buttons.length" class="flow-badge button">按鈕 {{ step.buttons.length }}</small>
              <small v-for="name in step.creates" :key="name" class="flow-badge create">→ {{ name }}</small>
            </button>
          </li>
        </ol>
      </li>
    </ol>
    <div v-if="openedStep" class="flow-step-detail" role="region" :aria-label="`${openedStep.lane.table.name}「${openedStep.step.label}」`">
      <p class="mb-1"><b>{{ openedStep.lane.table.name }}・{{ openedStep.step.label }}</b>
        <button type="button" class="btn btn-sm btn-link" @click="emit('open-table', openedStep.lane.table.id)">看這張表的規則</button></p>
      <p v-if="openedStep.step.kind === 'approval'" class="small mb-1">送審後由管理者核准或退回；待審和已核准的資料不能改。</p>
      <ul class="small mb-0">
        <li v-for="rule in openedStep.step.rules" :key="rule.id" :class="{ 'text-secondary': !rule.enabled }">規則「{{ rule.name }}」：{{ ruleText(rule, openedStep.lane.table) }}{{ rule.enabled ? '' : '（停用）' }}</li>
        <li v-for="button in openedStep.step.buttons" :key="button.id">「{{ button.page }}」的按鈕「{{ button.label }}」</li>
        <li v-if="!openedStep.step.rules.length && !openedStep.step.buttons.length && openedStep.step.kind !== 'approval'" class="text-secondary">這一步沒有規則或按鈕，資料在這裡由人填寫。</li>
      </ul>
    </div>
  </section>
</template>
