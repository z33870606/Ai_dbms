<script setup>
import { computed, onMounted, ref } from 'vue';
import { api } from '../api';
import { loadTables, store } from '../store';
import { createTransferRetry } from '../transferRetry';
import { describeField, sampleCount, templateSummary } from '../templatePreview';

const emit = defineEmits(['created']);
const templates = ref([]), selectedKey = ref(''), includeSamples = ref(true);
const loading = ref(false), loadError = ref(''), busy = ref(false), error = ref(''), uncertain = ref(false);
const retry = createTransferRetry();
const selected = computed(() => templates.value.find(t => t.key === selectedKey.value) || null);
// 結果不明時鎖定範本與選項：重試必須送出與第一次完全相同的內容與操作識別碼。
const locked = computed(() => busy.value || uncertain.value);

async function load() {
  loading.value = true; loadError.value = '';
  try {
    templates.value = await api('/api/templates');
    if (!templates.value.some(t => t.key === selectedKey.value)) selectedKey.value = templates.value[0]?.key || '';
  } catch (caught) {
    loadError.value = caught.status === 403 ? '只有管理者可以使用應用範本。' : `範本載入失敗：${caught.message}`;
  } finally { loading.value = false; }
}

async function apply() {
  if (!selected.value || busy.value) return;
  busy.value = true; error.value = '';
  const key = uncertain.value ? retry.body.key : selected.value.key;
  try {
    const body = retry.prepare({ key, includeSampleData: includeSamples.value });
    const { key: _, ...payload } = body;
    const table = await api(`/api/templates/${key}/apply`, { method: 'POST', body: payload });
    retry.success(); uncertain.value = false;
    try { await loadTables(); } catch { /* App 開表後會再重新載入清單 */ }
    emit('created', store.tables.find(t => t.id === table.id) || table);
  } catch (caught) {
    uncertain.value = retry.failure(caught);
    if (uncertain.value) error.value = '無法確認範本是否已建立。按「重試建立」會沿用同一次操作，不會重複建立。';
    else if (caught.status === 403) error.value = '你目前沒有建立資料表的權限。';
    else if (caught.body?.code?.startsWith('transfer_')) error.value = `${caught.message} 請到資料表清單確認。`;
    else error.value = caught.message;
  } finally { busy.value = false; }
}

// 放棄不明結果：先重新讀取清單與預覽（名稱編號會反映是否已建立），讓使用者自行判斷。
async function abandon() {
  retry.success(); uncertain.value = false; error.value = '';
  try { await loadTables(); } catch { /* 預覽重新載入時會顯示錯誤 */ }
  await load();
}

function choose(key) { if (locked.value) return; selectedKey.value = key; error.value = ''; }

defineExpose({ hasDraft: () => uncertain.value, isBusy: () => busy.value });
onMounted(load);
</script>

<template>
  <section class="template-center" aria-label="應用範本">
    <p v-if="loading" role="status" class="small text-secondary">載入範本中…</p>
    <div v-else-if="loadError" role="alert" class="alert alert-danger d-flex flex-wrap align-items-center gap-2">
      <span>{{ loadError }}</span>
      <button type="button" class="btn btn-sm btn-outline-secondary" @click="load">重試</button>
    </div>
    <template v-else-if="templates.length">
      <div class="template-cards" role="group" aria-label="選擇範本">
        <button v-for="template in templates" :key="template.key" type="button" class="template-card"
          :class="{ active: template.key === selectedKey }" :aria-pressed="template.key === selectedKey"
          :disabled="locked && template.key !== selectedKey" @click="choose(template.key)">
          <strong>{{ template.name }}</strong>
          <span class="small">{{ template.description }}</span>
          <span class="small text-secondary">{{ templateSummary(template) }}</span>
        </button>
      </div>

      <div v-if="selected" class="template-preview">
        <p v-if="selected.nameSuffix" class="alert alert-info small mb-0" role="note">
          工作區已有同名資料表，這組會建立為「{{ selected.mainTable }}」等名稱（整組加上編號 {{ selected.nameSuffix }}）。
        </p>
        <div class="template-actions">
          <label class="form-check">
            <input v-model="includeSamples" class="form-check-input" type="checkbox" :disabled="locked">
            <span class="form-check-label">加入範例資料（{{ sampleCount(selected) }} 筆，可之後刪除）</span>
          </label>
          <p v-if="error" role="alert" class="text-danger small mb-0">{{ error }}</p>
          <div class="d-flex flex-wrap gap-2">
            <button type="button" class="btn btn-mint" :disabled="busy" @click="apply">
              {{ busy ? '建立中…' : uncertain ? '重試建立' : `建立「${selected.name}」` }}
            </button>
            <button v-if="uncertain" type="button" class="btn btn-outline-secondary" :disabled="busy" @click="abandon">重新檢查資料表清單</button>
          </div>
        </div>
        <h4 class="h6 mb-0">會建立的資料表</h4>
        <div class="template-tables">
          <article v-for="table in selected.tables" :key="table.key" class="template-table">
            <h5 class="h6 mb-1">{{ table.name }}<span v-if="table.name === selected.mainTable" class="template-main">主表</span></h5>
            <ul class="list-unstyled small mb-0">
              <li v-for="field in table.fields" :key="field.label">
                <span>{{ field.label }}</span><span class="text-secondary"> · {{ describeField(field) }}</span>
              </li>
            </ul>
          </article>
        </div>
        <p v-if="selected.views.length" class="small mb-0">
          <strong>預設檢視：</strong>{{ selected.views.map(v => `${v.name}（${v.table}）`).join('、') }}
        </p>
        <p v-if="selected.roles?.length" class="small mb-0"><strong>職務：</strong>{{ selected.roles.join('、') }}（已有同名的就沿用）</p>
        <p v-if="selected.pages?.length" class="small mb-0">
          <strong>頁面：</strong>{{ selected.pages.map(page => `${page.name}（${page.roles.length ? page.roles.join('、') : '全部人'}）`).join('、') }}
        </p>
      </div>
    </template>
  </section>
</template>
