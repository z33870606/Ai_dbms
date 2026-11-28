<script setup>
import { computed, ref, watch } from 'vue';
import { api } from '../api';
import { actorName, approvalActor, approvalNames, describeChanges, isSystemEntry, kindNames, sourceLink, sourceNames, timeline } from '../history';
import { loadLinkLabels } from '../historyLabels';

// 單筆詳情的「修改紀錄」：按需展開才讀取；資料版本變動（儲存、簽核）時若已展開就重新讀取。
const props = defineProps({ table: { type: Object, required: true }, record: { type: Object, required: true } });
const open = ref(false), loading = ref(false), error = ref(''), items = ref([]), labels = ref({}), loaded = ref(false);
let sequence = 0;
async function load() {
  const current = ++sequence;
  loading.value = true; error.value = '';
  try {
    const changes = await api(`/api/tables/${props.table.id}/records/${props.record.id}/history`);
    const nextLabels = await loadLinkLabels(props.table, changes.map(entry => ({ values: key => (entry.changes || []).filter(change => change.field === key).flatMap(change => [change.before, change.after]) })));
    if (current !== sequence) return;
    items.value = timeline(changes, props.record.approval?.history || []);
    labels.value = nextLabels; loaded.value = true;
  } catch (caught) { if (current === sequence) error.value = caught.message; }
  finally { if (current === sequence) loading.value = false; }
}
function toggle(event) { open.value = event.target.open; if (open.value) load(); }
watch(() => props.record.version, () => { if (open.value) load(); });
const time = value => new Date(value).toLocaleString();
const showSystem = ref(false);
// 連到目前網址同一則時不會觸發 hashchange，手動通知外層切過去（並關掉詳情）。
function followSource(event, href) {
  if (location.hash !== href) return;
  event.preventDefault();
  window.dispatchEvent(new HashChangeEvent('hashchange'));
}
const systemCount = computed(() => items.value.filter(isSystemEntry).length);
const shown = computed(() => showSystem.value ? items.value : items.value.filter(item => !isSystemEntry(item)));
</script>

<template>
  <details class="record-history border rounded p-3 mt-3" @toggle="toggle">
    <summary class="h6 mb-0">修改紀錄</summary>
    <p v-if="loading && !loaded" role="status" class="mt-2 mb-0">正在讀取修改紀錄…</p>
    <div v-else-if="error" class="alert alert-danger mt-2 mb-0" role="alert">
      無法讀取修改紀錄：{{ error }}
      <button type="button" class="btn btn-sm btn-outline-danger ms-2" @click="load">重試</button>
    </div>
    <template v-else-if="loaded">
      <p v-if="loading" role="status" class="small text-secondary mt-2 mb-0">正在更新…</p>
      <p v-if="!items.length" class="small text-secondary mt-2 mb-0">還沒有紀錄</p>
      <ol v-else class="history-list mt-2 mb-0" aria-label="修改紀錄（新到舊）">
        <li v-for="(item, index) in shown" :key="index" class="history-item">
          <template v-if="item.type === 'change'">
            <div class="history-head">
              <strong :class="`history-kind kind-${item.entry.kind}`">{{ kindNames[item.entry.kind] || item.entry.kind }}</strong>
              <span>{{ actorName(item.entry) }}</span>
              <span class="text-secondary">· {{ sourceNames[item.entry.source] || item.entry.source }}<a v-if="sourceLink(item.entry)" class="btn btn-link history-source-link" :href="sourceLink(item.entry).href" @click="followSource($event, sourceLink(item.entry).href)">（{{ sourceLink(item.entry).label }}）</a> · {{ time(item.entry.at) }}</span>
            </div>
            <p v-if="item.entry.kind === 'deleted'" class="small mb-0">資料移到回收區。</p>
            <ul v-else-if="item.entry.changes.length" class="history-changes">
              <li v-for="change in describeChanges(item.entry, table, labels)" :key="change.field">
                <span class="history-field">{{ change.label }}<small v-if="change.computed" class="text-secondary">（自動計算）</small></span>
                <template v-if="item.entry.kind === 'created' || item.entry.kind === 'restored'">：{{ change.after }}</template>
                <template v-else>：<del class="history-before">{{ change.before }}</del> → <ins class="history-after">{{ change.after }}</ins></template>
              </li>
            </ul>
          </template>
          <div v-else class="history-head">
            <strong class="history-kind kind-approval">{{ approvalNames[item.entry.state] }}</strong>
            <span>{{ approvalActor(item.entry) }}</span>
            <span class="text-secondary">· 簽核 · {{ time(item.entry.at) }}</span>
            <span v-if="item.entry.comment" class="small"> · 意見：{{ item.entry.comment }}</span>
          </div>
        </li>
      </ol>
      <button v-if="systemCount" type="button" class="btn btn-sm btn-link px-0 mt-1" :aria-expanded="String(showSystem)" @click="showSystem = !showSystem">{{ showSystem ? '隱藏' : '顯示' }}自動重算（{{ systemCount }}）</button>
      <p v-if="items.length >= 200" class="small text-secondary mt-2 mb-0">只顯示最近 200 筆資料修改。</p>
    </template>
  </details>
</template>
