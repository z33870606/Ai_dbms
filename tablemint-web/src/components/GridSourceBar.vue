<script setup>
import { computed } from 'vue';
import { fieldSource, sourceSteps, totalScope } from '../fieldSource';

// 格線上方的「ƒx」列（像 Excel 的資料編輯列）：點到自動計算的格子或底部合計時寫出它怎麼來的，
// 其他時候留空。一直佔位，點格子時格線不會跳動。只讀；修改沿用計算列與欄位設定。
const props = defineProps({
  table: { type: Object, required: true },
  tables: { type: Array, default: () => [] },
  field: { type: Object, default: null },
  record: { type: Object, default: null },
  total: { type: Object, default: null }, // { value, count, filtered }：底部合計
  canManage: { type: Boolean, default: false },
  checking: { type: Boolean, default: false }, // 找不到來源表時正在重讀資料表清單
});
defineEmits(['edit', 'settings', 'open-record']);

const source = computed(() => props.total || !props.field ? null : fieldSource(props.field, props.table, props.tables));
const shown = computed(() => !!props.field && (!!props.total || !!source.value));
const steps = computed(() => source.value?.kind === 'formula' ? sourceSteps(source.value, props.field, props.table, props.record) : '');
const plain = label => String(label || '').replace(/\s*\([^)]*\)\s*$/, '');
</script>

<template>
  <section class="grid-source-bar" :class="{ empty: !shown }" aria-label="數字來源" aria-live="polite">
    <div class="gfb-row">
      <span class="gfb-fx" aria-hidden="true">ƒx</span>
      <template v-if="shown">
      <b class="gfb-name-fixed">{{ total ? `${plain(field.label)}合計` : field.label }}</b>
      <span class="gfb-eq">=</span>
      <span class="gsb-text">
        <template v-if="total">{{ totalScope(total.count, total.filtered) }}「{{ plain(field.label) }}」相加</template>
        <template v-else-if="source.kind === 'formula'">{{ source.text || '（沒有算式）' }}</template>
        <template v-else-if="source.kind === 'lookup'">「{{ source.linkLabel }}」的{{ source.targetLabel }}</template>
        <template v-else-if="!source.child">{{ checking ? '…' : '統計的資料表已不存在' }}</template>
        <template v-else>
          {{ source.kind === 'sum' ? 'Σ ' : '' }}<button v-if="record" class="gsb-link" type="button" :title="`查看這筆的「${source.child.name}」`" @click="$emit('open-record', record)">{{ source.child.name }}</button><template v-else>{{ source.child.name }}</template>的{{ source.kind === 'count' ? '筆數' : source.sourceLabel }}{{ source.kind === 'avg' ? '平均' : '' }}<template v-if="source.scope">，只算{{ source.scope }}</template>
        </template>
      </span>
      <span v-if="steps" class="gsb-steps">{{ steps }}</span>
      <template v-if="canManage && !total">
        <button v-if="source.kind === 'formula'" class="btn btn-link btn-sm ms-auto" type="button" @click="$emit('edit', field)">修改算式</button>
        <button v-else class="btn btn-link btn-sm ms-auto" type="button" @click="$emit('settings', field)">欄位設定</button>
      </template>
      </template>
    </div>
  </section>
</template>
