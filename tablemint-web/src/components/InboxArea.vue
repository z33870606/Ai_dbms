<script setup>
import { computed, onMounted, reactive, ref, watch } from 'vue';
import { api } from '../api';
import { canEditRecords, confirmAction, showToast, store } from '../store';
import { actionTitle, buildChoices, canRemember, markEvidence, missing, openDecisions, sampleLabel, statusNames, writable } from '../inbox';

// 收件匣：貼上客戶的訊息 → 系統整理成「對既有訂單的變更提案」→ 人選好、看過試寫結果 → 確認才寫進帳本。
// 判斷目前由「模擬 AI（規則）」做，畫面照實寫出；寫入一律走後端一般的驗證、版本與交易。
// mode：messages＝使用端的收件匣；rules＝建置端的「說法規則」（管理者整理系統記住的說法）。
const props = defineProps({ itemId: { type: String, default: '' }, settings: { type: Object, required: true }, mode: { type: String, default: 'messages' } });
const emit = defineEmits(['select', 'open-record']);

const tab = computed(() => props.mode === 'rules' ? 'rules' : 'messages');
const filter = ref('pending');
const items = ref([]), loading = ref(false), loadError = ref('');
const current = ref(null), picks = reactive({}), preview = ref(null), previewing = ref(false), busy = ref(false), problem = ref(null);
const source = ref(''), text = ref(''), submitting = ref(false);
const rules = ref([]), rulesLoading = ref(false);
const canEdit = computed(() => canEditRecords());

const proposal = computed(() => current.value?.proposal || null);
const pending = computed(() => current.value?.status === 'pending');
const segments = computed(() => current.value ? markEvidence(current.value.text, proposal.value?.actions || []) : []);
const decisions = computed(() => openDecisions(proposal.value, picks));
const partyLabel = computed(() => proposal.value?.party.options.find(option => option.id === proposal.value.party.chosen)?.label || '');
const partyPick = ref('');
const time = value => new Date(value).toLocaleString('zh-TW', { month: 'numeric', day: 'numeric', hour: '2-digit', minute: '2-digit' });
const firstLine = item => item.text.split('\n').find(line => line.trim() && !/^(老闆早|早安|午安|你好|您好|老闆好)/.test(line.trim())) || item.text;
// 同一張新訂單的品項：日期只在第一項填，其他項寫「和第 N 項同一張」。
const newOrderLead = computed(() => {
  const lead = {};
  (proposal.value?.actions || []).forEach((action, index) => { if (action.newOrder && !(action.newOrder.ref in lead)) lead[action.newOrder.ref] = index; });
  return lead;
});
function pickDate(action, value) {
  for (const other of proposal.value.actions) if (other.newOrder?.ref === action.newOrder.ref) pickOf(other).date = value;
}
const kindNames = { order_create: '新訂單', line_create: '新增品項', line_update: '改數量', order_update: '取消訂單' };

async function loadItems() {
  loading.value = true; loadError.value = '';
  try { items.value = await api(`/api/inbox/items?status=${filter.value}`); }
  catch (error) { loadError.value = error.message; }
  finally { loading.value = false; }
}

async function open(id) {
  if (!id) { current.value = null; return; }
  problem.value = null; preview.value = null;
  for (const key of Object.keys(picks)) delete picks[key];
  try {
    current.value = await api(`/api/inbox/items/${id}`);
    for (const action of current.value.proposal?.actions || []) picks[action.id] = {};
    partyPick.value = '';
    if (current.value.status === 'pending') schedulePreview();
  } catch (error) { current.value = null; showToast(error.message, 'error'); }
}

function pickOf(action) {
  if (!picks[action.id]) picks[action.id] = {};
  return picks[action.id];
}

// 選擇一變就重新試寫（後端在交易裡真的寫一次、讀出影響後回復），結果顯示在下方。
let timer = 0, sequence = 0;
function schedulePreview() {
  window.clearTimeout(timer);
  timer = window.setTimeout(runPreview, 250);
}
async function runPreview() {
  if (!current.value || !pending.value || !canEdit.value) return;
  const ticket = ++sequence;
  previewing.value = true;
  try {
    const result = await api(`/api/inbox/items/${current.value.id}/preview`, { method: 'POST', body: { choices: buildChoices(picks) } });
    if (ticket === sequence) preview.value = result;
  } catch (error) { if (ticket === sequence) preview.value = { ready: false, changes: [], impacts: [], issues: [{ message: error.message }] }; }
  finally { if (ticket === sequence) previewing.value = false; }
}
watch(picks, schedulePreview, { deep: true });

async function submit() {
  if (!text.value.trim() || submitting.value) return;
  submitting.value = true;
  try {
    const item = await api('/api/inbox/items', { method: 'POST', body: { source: source.value, text: text.value } });
    text.value = ''; source.value = '';
    filter.value = 'pending';
    await loadItems();
    emit('select', item.id);
  } catch (error) { showToast(error.message, 'error'); }
  finally { submitting.value = false; }
}

function useSample(sample) { source.value = sample.source; text.value = sample.text; }

async function act(path, body, done) {
  if (busy.value) return;
  busy.value = true; problem.value = null;
  try {
    const item = await api(`/api/inbox/items/${current.value.id}/${path}`, { method: 'POST', body });
    await done?.(item);
    await loadItems();
    await open(item.id);
  } catch (error) {
    problem.value = { message: error.message, stale: ['inbox_stale', 'inbox_item_changed'].includes(error.body?.code) };
  } finally { busy.value = false; }
}

const reanalyze = (party = null) => act('analyze', { party, expectedVersion: current.value.version });
const confirmWrite = () => act('confirm', { choices: buildChoices(picks), expectedVersion: current.value.version },
  item => showToast(`已寫入 ${item.written?.length || 0} 筆，修改紀錄記為「收件匣」`));
async function dismiss() {
  if (!await confirmAction('這則不處理？', '帳本不會有任何變動，之後在「已處理」看得到。', '不處理')) return;
  await act('dismiss', { expectedVersion: current.value.version });
}

// 說法規則頁上方的摘要：近 7 天有幾項提案靠規則自動對上（2026-12-01）。
const rulesSummary = ref(null);
async function loadRules() {
  rulesLoading.value = true;
  try { [rules.value, rulesSummary.value] = await Promise.all([api('/api/inbox/rules'), api('/api/inbox/rules/summary')]); }
  catch (error) { showToast(error.message, 'error'); }
  finally { rulesLoading.value = false; }
}
async function deleteRule(rule) {
  if (!await confirmAction(`刪除規則「${rule.term}」？`, '之後這個說法會回到列出候選讓人選。', '刪除')) return;
  try { await api(`/api/inbox/rules/${rule.id}`, { method: 'DELETE' }); showToast('規則已刪除'); await loadRules(); }
  catch (error) { showToast(error.message, 'error'); }
}

const tableName = id => store.tables.find(table => table.id === id)?.name || '';
const scopeText = rule => rule.scopeLabel ? `只在「${rule.scopeLabel}」` : '全部';
const number = value => value == null ? '（空白）' : String(Number(value));

watch(() => props.itemId, id => open(id));
watch(filter, loadItems);

onMounted(async () => { if (tab.value === 'rules') { await loadRules(); return; } await loadItems(); if (props.itemId) await open(props.itemId); });
</script>

<template>
  <section class="inbox-area" aria-label="收件匣">

    <div v-if="tab === 'messages'" class="inbox-grid">
      <div class="inbox-side">
        <form v-if="canEdit" class="inbox-card inbox-paste" @submit.prevent="submit">
          <label class="form-field">
            <span>來源</span>
            <input v-model="source" class="form-control form-control-sm" maxlength="100" placeholder="例如：LINE 群組：晨光設計工作室">
          </label>
          <label class="form-field mt-2">
            <span>貼上訊息</span>
            <textarea v-model="text" class="form-control" rows="5" maxlength="4000" placeholder="把客戶的 LINE 對話貼在這裡"></textarea>
          </label>
          <div v-if="settings.samples?.length" class="inbox-samples">
            <span>範例：</span>
            <button v-for="(sample, index) in settings.samples" :key="index" type="button" class="btn btn-sm btn-outline-secondary" @click="useSample(sample)">{{ sampleLabel(sample) }}</button>
          </div>
          <button class="btn btn-mint mt-2 w-100" type="submit" :disabled="!text.trim() || submitting">{{ submitting ? '整理中…' : '整理成提案' }}</button>
        </form>

        <div class="inbox-card inbox-list">
          <div class="inbox-list-head">
            <select v-model="filter" class="form-select form-select-sm" aria-label="顯示哪些訊息">
              <option value="pending">待處理</option>
              <option value="all">全部</option>
            </select>
          </div>
          <p v-if="loading && !items.length" class="small text-secondary m-2">讀取中…</p>
          <p v-else-if="loadError" class="small text-danger m-2">{{ loadError }}</p>
          <p v-else-if="!items.length" class="small text-secondary m-2">{{ filter === 'pending' ? '沒有待處理的訊息' : '還沒有訊息' }}</p>
          <button v-for="item in items" :key="item.id" type="button" class="inbox-item" :class="{ active: item.id === current?.id }" @click="emit('select', item.id)">
            <span class="inbox-item-head"><b>{{ item.source || '未填來源' }}</b><small>{{ time(item.createdAt) }}</small></span>
            <span class="inbox-item-text">{{ firstLine(item) }}</span>
            <span class="inbox-status" :class="`status-${item.status}`">{{ statusNames[item.status] }}</span>
          </button>
        </div>
      </div>

      <div class="inbox-main">
        <div v-if="!current" class="inbox-card inbox-empty">
          <p>貼上一段客戶訊息，系統會對到客戶與還沒出貨的訂單，整理成變更提案。</p>
          <p class="small text-secondary mb-0">每一項都寫出依據哪一句；不確定的地方會列出候選讓你選，確認後才寫進帳本。</p>
        </div>

        <template v-else>
          <div class="inbox-card">
            <div class="inbox-message-head">
              <b>{{ current.source || '未填來源' }}</b>
              <span class="text-secondary small">{{ time(current.createdAt) }}{{ current.createdBy ? ` · ${current.createdBy}` : '' }}</span>
              <span class="inbox-status" :class="`status-${current.status}`">{{ statusNames[current.status] }}</span>
            </div>
            <p class="inbox-message"><template v-for="(segment, index) in segments" :key="index"><mark v-if="segment.marks.length" class="inbox-evidence">{{ segment.text }}<sup>{{ segment.marks.join('、') }}</sup></mark><template v-else>{{ segment.text }}</template></template></p>
            <p v-if="proposal" class="inbox-who small text-secondary mb-0">判斷：{{ proposal.interpreter }}（只看這則訊息與程式找出的候選；寫入前都要人確認）</p>
          </div>

          <div v-if="proposal" class="inbox-card">
            <div class="inbox-party">
              <span class="inbox-label">客戶</span>
              <template v-if="proposal.party.chosen">
                <b>{{ partyLabel }}</b><small class="text-secondary">{{ proposal.party.why }}</small>
              </template>
              <template v-else>
                <span class="inbox-question">{{ proposal.party.why }}</span>
                <select v-model="partyPick" class="form-select form-select-sm inbox-party-select" :disabled="!pending || !canEdit" aria-label="選客戶">
                  <option value="" disabled>選客戶</option>
                  <option v-for="option in proposal.party.options" :key="option.id" :value="option.id">{{ option.label }}{{ option.reason ? `（${option.reason}）` : '' }}</option>
                </select>
                <button type="button" class="btn btn-sm btn-mint" :disabled="!partyPick || busy" @click="reanalyze(partyPick)">用這個客戶重新分析</button>
              </template>
            </div>

            <ol class="inbox-actions">
              <li v-for="(action, index) in proposal.actions" :key="action.id" class="inbox-action" :class="[`kind-${action.kind}`, { skipped: picks[action.id]?.skip }]">
                <div class="inbox-action-head">
                  <span class="inbox-badge">{{ index + 1 }}</span>
                  <b>{{ actionTitle(action) }}</b>
                  <label v-if="writable(action) && pending && canEdit" class="inbox-skip"><input v-model="pickOf(action).skip" type="checkbox"> 這項不處理</label>
                </div>
                <p class="inbox-basis">依據「{{ action.evidence }}」</p>
                <p v-if="action.question" class="inbox-question">{{ action.question }}</p>

                <template v-if="writable(action) && !picks[action.id]?.skip">
                  <div v-if="action.item" class="inbox-slot">
                    <span class="inbox-label">品項</span>
                    <div>
                      <small class="text-secondary">{{ action.item.why }}</small>
                      <div v-if="action.item.options.length > 1 || !action.item.chosen" class="inbox-options">
                        <label v-for="option in action.item.options" :key="option.id" class="inbox-option">
                          <input type="radio" :name="`item-${action.id}`" :value="option.id" :checked="(picks[action.id]?.item || action.item.chosen) === option.id"
                            :disabled="!pending || !canEdit" @change="pickOf(action).item = option.id">
                          <span>{{ option.label }}<small>{{ option.reason }}</small></span>
                        </label>
                      </div>
                      <b v-else>{{ action.item.options[0]?.label }}</b>
                      <label v-if="pending && canEdit && canRemember(action, picks[action.id])" class="inbox-remember">
                        <input v-model="pickOf(action).remember" type="checkbox">
                        記住：{{ partyLabel }}說的「{{ action.term }}」就是這個
                      </label>
                    </div>
                  </div>

                  <div v-if="action.order" class="inbox-slot">
                    <span class="inbox-label">訂單</span>
                    <div>
                      <small class="text-secondary">{{ action.order.why }}</small>
                      <div class="inbox-options">
                        <label v-for="option in action.order.options" :key="option.id" class="inbox-option">
                          <input type="radio" :name="`order-${action.id}`" :value="option.id" :checked="(picks[action.id]?.order || action.order.chosen) === option.id"
                            :disabled="!pending || !canEdit" @change="pickOf(action).order = option.id">
                          <span>{{ option.label }}<small>{{ option.reason }}{{ option.detail ? `：${option.detail}` : '' }}</small></span>
                        </label>
                      </div>
                    </div>
                  </div>

                  <div v-if="action.newOrder && newOrderLead[action.newOrder.ref] === index" class="inbox-slot">
                    <span class="inbox-label">送貨日期</span>
                    <div>
                      <input type="date" class="form-control form-control-sm inbox-date" :value="picks[action.id]?.date || action.newOrder.date || ''"
                        :disabled="!pending || !canEdit" @change="pickDate(action, $event.target.value)">
                      <small class="text-secondary">開一張新訂單{{ action.newOrder.date ? '（日期從訊息推算）' : '' }}</small>
                    </div>
                  </div>
                  <p v-else-if="action.newOrder" class="inbox-slot-note">和第 {{ newOrderLead[action.newOrder.ref] + 1 }} 項同一張新訂單</p>

                  <p v-if="missing(action, picks[action.id], !action.newOrder || newOrderLead[action.newOrder.ref] === index).length" class="inbox-todo">還要選：{{ missing(action, picks[action.id], !action.newOrder || newOrderLead[action.newOrder.ref] === index).join('、') }}</p>
                </template>
              </li>
            </ol>
          </div>

          <div v-if="pending && canEdit" class="inbox-card inbox-preview" aria-live="polite">
            <div class="inbox-preview-head">
              <b>確認前試寫</b>
              <small class="text-secondary">{{ previewing ? '試寫中…' : '照現在的選擇在交易裡寫一次再復原，帳本不會變' }}</small>
            </div>
            <template v-if="preview">
              <ul v-if="preview.changes.length" class="inbox-changes">
                <li v-for="(change, index) in preview.changes" :key="index">
                  <span class="inbox-change-kind">{{ kindNames[change.kind] }}</span>
                  <b>{{ change.label }}</b>
                  <span v-for="field in change.fields" :key="field.field" class="inbox-field">
                    {{ field.field }}：<template v-if="field.before != null"><del>{{ field.before }}</del> → </template><ins>{{ field.after }}</ins>
                  </span>
                </li>
              </ul>
              <ul v-if="preview.impacts.length" class="inbox-impacts">
                <li v-for="impact in preview.impacts" :key="impact.recordId" :class="{ warning: impact.warning }">
                  {{ impact.label }} 的{{ impact.field }}：{{ number(impact.before) }} → <b>{{ number(impact.after) }}</b>
                  <span v-if="impact.warning" class="inbox-warning">不夠出貨，確認前請先和客戶或倉管確認</span>
                </li>
              </ul>
              <ul v-if="preview.issues.length" class="inbox-issues">
                <li v-for="(issue, index) in preview.issues" :key="index">{{ issue.actionId ? `第 ${proposal.actions.findIndex(a => a.id === issue.actionId) + 1} 項：` : '' }}{{ issue.message }}</li>
              </ul>
            </template>
            <div v-if="problem" class="alert alert-warning mt-2 mb-0" role="alert">
              {{ problem.message }}
              <button v-if="problem.stale" type="button" class="btn btn-sm btn-outline-secondary ms-2" :disabled="busy" @click="reanalyze()">重新分析</button>
            </div>
            <div class="inbox-buttons">
              <button type="button" class="btn btn-mint" :disabled="busy || !preview?.ready || decisions > 0" @click="confirmWrite">
                {{ decisions > 0 ? `還有 ${decisions} 個地方要選` : '確認寫入帳本' }}
              </button>
              <button type="button" class="btn btn-outline-secondary" :disabled="busy" @click="reanalyze()">重新分析</button>
              <button type="button" class="btn btn-link text-secondary" :disabled="busy" @click="dismiss">這則不處理</button>
            </div>
          </div>

          <div v-else-if="current.status === 'confirmed'" class="inbox-card">
            <b>已寫入帳本</b><small class="text-secondary ms-2">{{ current.resolvedBy || '' }} {{ current.resolvedAt ? time(current.resolvedAt) : '' }}</small>
            <ul class="inbox-written">
              <li v-for="written in current.written" :key="written.recordId">
                <span class="inbox-change-kind">{{ kindNames[written.kind] }}</span>
                <span>{{ written.label || tableName(written.tableId) }}</span>
                <button type="button" class="btn btn-sm btn-link" @click="emit('open-record', { tableId: written.tableId, recordId: written.recordId })">打開這筆</button>
              </li>
            </ul>
            <p class="small text-secondary mb-0">每一筆的修改紀錄都記為「收件匣」，可以從那裡回到這則訊息。</p>
          </div>
          <div v-else-if="current.status === 'dismissed'" class="inbox-card small text-secondary">標成不處理（{{ current.resolvedBy || '' }} {{ current.resolvedAt ? time(current.resolvedAt) : '' }}），帳本沒有變動。</div>
        </template>
      </div>
    </div>

    <div v-else class="inbox-card inbox-rules">
      <p v-if="rulesSummary?.rules" class="inbox-rules-summary" role="status">近 7 天有 <b>{{ rulesSummary.matchedThisWeek }}</b> 項提案靠規則自動對上，不必再選。</p>
      <p v-if="rulesLoading" class="small text-secondary">讀取中…</p>
      <div v-else-if="!rules.length" class="inbox-rules-empty">
        <p class="mb-1"><b>還沒有規則。</b>客戶常用自己的說法（例如「白紙」），系統第一次不知道是哪個商品，會列出候選讓人選。</p>
        <p class="mb-0 small text-secondary">在收件匣確認訊息時，選好品項再勾「記住」，就會存成一條：下次同一個客戶這樣說，直接對上，別的客戶不受影響。</p>
      </div>
      <table v-else class="table table-sm align-middle mb-0">
        <thead><tr><th>說法</th><th>就是</th><th>適用</th><th>用過</th><th>建立</th><th></th></tr></thead>
        <tbody>
          <tr v-for="rule in rules" :key="rule.id">
            <td><b>「{{ rule.term }}」</b></td>
            <td>{{ rule.targetLabel }} <small class="text-secondary">{{ rule.targetTable }}</small></td>
            <td>{{ scopeText(rule) }}</td>
            <td class="small">{{ rule.uses ? `${rule.uses} 次` : '還沒用過' }}<small v-if="rule.lastUsedAt" class="d-block text-secondary">最後 {{ time(rule.lastUsedAt) }}</small></td>
            <td class="small text-secondary">{{ rule.createdBy || '' }} {{ time(rule.createdAt) }}
              <button v-if="rule.sourceItemId" type="button" class="btn btn-sm btn-link p-0 ms-1" @click="emit('select', rule.sourceItemId)">看原始訊息</button>
            </td>
            <td class="text-end"><button v-if="canEdit" type="button" class="btn btn-sm btn-outline-danger" @click="deleteRule(rule)">刪除</button></td>
          </tr>
        </tbody>
      </table>
    </div>
  </section>
</template>
