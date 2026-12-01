<script setup>
import { computed, ref, watch } from 'vue';
import { chartRows, describeWidget, formatValue, metricNames } from '../dashboard';
import { fetchRecordNames } from '../linkNames';
// 單一元件的呈現：數字卡或長條圖。資料、載入與錯誤狀態都由上層傳入，這裡不打 API。
const props = defineProps({
  widget: { type: Object, required: true }, table: { type: Object, default: null },
  result: { type: Object, default: null }, loading: Boolean, problem: { type: String, default: '' },
  names: { type: Object, default: () => ({}) },
  // 區塊的條件說明只在編輯頁面時顯示（預設顯示：編輯區塊時的預覽）。
  showMeta: { type: Boolean, default: true },
  // 數字卡可以點：打開同條件的清單（收件匣來源則打開收件匣）。編輯區塊時的預覽不能點。
  clickable: Boolean,
});
// 「大於 0 時標示為提醒」：大於 0 用警示色，等於 0 時淡掉。
const alertState = computed(() => !props.widget.alert || props.result?.value == null ? '' : Number(props.result.value) > 0 ? 'dash-alert-on' : 'dash-alert-off');
const emit = defineEmits(['retry', 'open']);
const field = id => props.table?.fields.find(f => f.id === id);
const plain = label => String(label || '').replace(/\s*[（(][^（）()]*[)）]\s*$/, '');
const valueLabel = computed(() => props.widget.unit || (props.widget.metric === 'count' ? '筆數' : `${plain(field(props.widget.valueFieldId)?.label) || '數值'}${metricNames[props.widget.metric]}`));
const groupField = computed(() => field(props.widget.groupFieldId));
// 依連結欄分組：把資料 Id 換成名稱。
const names = ref({});
watch(() => [groupField.value?.type === 'link' ? groupField.value.linkedTableId : '', (props.result?.groups || []).map(g => g.key).join(',')], async ([tableId], _old, onCleanup) => {
  let stale = false;
  onCleanup(() => { stale = true; });
  if (!tableId) { names.value = {}; return; }
  try {
    const found = await fetchRecordNames(tableId, (props.result?.groups || []).map(g => g.key));
    if (!stale) names.value = found;
  } catch { /* 讀不到名稱時維持「…」，數字不受影響 */ }
}, { immediate: true });
const chart = computed(() => chartRows(props.result?.groups, groupField.value, props.widget.metric, 10, names.value, props.widget.groupBy === 'month'));
const errorText = computed(() => {
  if (props.problem) return props.problem;
  const code = props.result?.errorCode;
  if (!code) return '';
  if (code === 'table_not_found') return '資料表已刪除或無法讀取';
  if (code === 'too_many_report_groups') return '分組超過 200 組，請加上篩選條件或改用其他分組欄位';
  return '設定已失效（欄位可能被刪除或改型別），請管理者重新設定';
});
</script>
<template>
  <article class="dash-card" :class="[`dash-${widget.size}`, alertState]" :aria-busy="loading" :aria-label="widget.title">
    <header class="dash-card-head">
      <h3>{{ widget.title }}</h3>
      <slot name="actions" />
    </header>
    <p v-if="showMeta" class="dash-card-meta">{{ describeWidget(widget, table, '', names) || '資料表已刪除' }}</p>
    <p v-if="loading" class="dash-state" role="status">計算中…</p>
    <div v-else-if="errorText" class="dash-state dash-error" role="alert">
      <span>{{ errorText }}</span>
      <button v-if="result?.errorCode === 'request_failed'" type="button" class="btn btn-link btn-sm" @click="emit('retry')">重試</button>
    </div>
    <template v-else-if="result">
      <button v-if="widget.type === 'kpi' && clickable" type="button" class="dash-kpi dash-kpi-link" :title="widget.source === 'inbox' ? '打開收件匣' : '看這些資料'" @click="emit('open')">
        <strong>{{ formatValue(result.value, widget.metric) }}</strong>
        <span>{{ widget.source === 'inbox' && !widget.unit ? '則待確認' : valueLabel }}<template v-if="widget.metric !== 'count'"> · {{ result.count }} 筆資料</template> <span class="dash-kpi-more" aria-hidden="true">›</span></span>
      </button>
      <div v-else-if="widget.type === 'kpi'" class="dash-kpi">
        <strong>{{ formatValue(result.value, widget.metric) }}</strong>
        <span>{{ widget.source === 'inbox' && !widget.unit ? '則待確認' : valueLabel }}<template v-if="widget.metric !== 'count'"> · {{ result.count }} 筆資料</template></span>
      </div>
      <template v-else>
        <p v-if="!result.groups?.length" class="dash-state">沒有符合條件的資料</p>
        <div v-else class="dash-bars" role="table" :aria-label="`${widget.title}（${valueLabel}）`">
          <div v-for="row in chart.rows" :key="row.key ?? 'null'" class="dash-bar-row" role="row" :class="{ other: row.other }">
            <span class="dash-bar-label" role="rowheader" :title="row.label">{{ row.label }}</span>
            <span class="dash-bar-track" :class="{ signed: chart.signed }" aria-hidden="true">
              <span class="dash-bar" :class="{ negative: (row.value ?? 0) < 0 }" :style="{ width: `${row.width}%`, left: `${row.left}%` }"></span>
            </span>
            <span class="dash-bar-value" role="cell">{{ formatValue(row.value, widget.metric) }}</span>
          </div>
          <p v-if="chart.hidden" class="dash-card-meta mb-0">另有 {{ chart.hidden }} 組未顯示（平均無法合併成「其他」）</p>
        </div>
        <p class="dash-card-meta mb-0">{{ valueLabel }} · 共 {{ result.count }} 筆</p>
      </template>
    </template>
  </article>
</template>
