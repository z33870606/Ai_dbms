<script setup>
import { computed, ref, watch } from 'vue';
import { api } from '../api';
import { useDraftGuard } from '../useDraftGuard';
import { layoutItems, layoutPayload, moveLayout } from '../formLayout';
import RecordForm from './RecordForm.vue';

const props = defineProps({ table: { type: Object, required: true } });
const emit = defineEmits(['saved']);
const items = ref([]);
const version = ref(0);
const busy = ref(false);
const message = ref('');
const conflict = ref(false);
const dragged = ref(-1);
const draftGuard = useDraftGuard(() => JSON.stringify(layoutPayload(items.value)), busy);
defineExpose(draftGuard);
watch(() => props.table.id, () => {
  items.value = layoutItems(props.table);
  version.value = props.table.version;
  message.value = '';
  conflict.value = false;
  draftGuard.markSaved();
}, { immediate: true });
watch(() => props.table.version, () => {
  if (busy.value || draftGuard.hasDraft()) return;
  items.value = layoutItems(props.table);
  version.value = props.table.version;
  draftGuard.markSaved();
});
const preview = computed(() => ({ ...props.table, formLayout: layoutPayload(items.value) }));
function move(from, to) { items.value = moveLayout(items.value, from, to); }
function drop(index) {
  if (dragged.value >= 0) move(dragged.value, index);
  dragged.value = -1;
}
async function reload() {
  busy.value = true;
  try {
    const latest = await api(`/api/tables/${props.table.id}`);
    items.value = layoutItems(latest);
    version.value = latest.version;
    emit('saved', latest);
    conflict.value = false;
    draftGuard.markSaved();
    message.value = '已載入最新排版。';
  } catch (error) { message.value = error.message; }
  finally { busy.value = false; }
}
async function save() {
  if (busy.value) return;
  busy.value = true;
  message.value = '';
  try {
    const table = await api(`/api/tables/${props.table.id}/form-layout`, {
      method: 'PUT', body: { items: layoutPayload(items.value), expectedVersion: version.value },
    });
    version.value = table.version;
    emit('saved', table);
    draftGuard.markSaved();
    message.value = '排版已儲存。';
    conflict.value = false;
  } catch (error) {
    conflict.value = error.status === 409;
    message.value = conflict.value ? '表單設定已被其他人修改。你的排版草稿仍保留；可先記下修改，再載入最新排版。' : error.message;
  } finally { busy.value = false; }
}
</script>

<template>
  <section class="layout-designer">
    <details class="context-help"><summary>排版說明</summary><p>拖拉或用上下按鈕排序；單欄佔半列、雙欄佔整列。手機自動排成單列。</p></details>
    <div v-if="message" role="status" class="alert" :class="conflict ? 'alert-warning' : 'alert-info'">{{ message }}</div>
    <button v-if="conflict" type="button" class="btn btn-outline-secondary mb-3" :disabled="busy" @click="reload">放棄草稿並載入最新排版</button>
    <div class="layout-columns">
      <div>
        <h3 class="h6">編輯排版</h3>
        <fieldset :disabled="busy">
          <div class="layout-grid">
            <div v-for="(item, index) in items" :key="item.fieldId || `heading-${index}`"
              class="layout-card" :class="{ wide: item.width === 2 }" :draggable="!busy"
              @dragstart="dragged = index" @dragend="dragged = -1" @dragover.prevent @drop.prevent="drop(index)">
              <strong v-if="item.fieldId">{{ item.field.label }}</strong>
              <input v-else v-model="item.title" class="form-control" aria-label="區塊標題" maxlength="200" placeholder="區塊標題">
              <div class="d-flex flex-wrap gap-1 mt-2">
                <select v-if="item.fieldId" v-model.number="item.width" class="form-select form-select-sm" :aria-label="`${item.field.label}寬度`">
                  <option :value="1">單欄</option><option :value="2">雙欄</option>
                </select>
                <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="index === 0" aria-label="往上移" @click="move(index, index - 1)">↑</button>
                <button type="button" class="btn btn-sm btn-outline-secondary" :disabled="index === items.length - 1" aria-label="往下移" @click="move(index, index + 1)">↓</button>
                <button v-if="!item.fieldId" type="button" class="btn btn-sm btn-outline-danger" @click="items.splice(index, 1)">移除標題</button>
              </div>
            </div>
          </div>
          <div class="d-flex gap-2 mt-3">
            <button type="button" class="btn btn-outline-secondary" @click="items.push({ title: '新區塊', width: 2 })">新增區塊標題</button>
            <button type="button" class="btn btn-mint" :disabled="conflict || items.some(i => !i.fieldId && !i.title.trim())" @click="save">{{ busy ? '儲存中…' : '儲存排版' }}</button>
          </div>
        </fieldset>
      </div>
      <div class="layout-preview">
        <h3 class="h6">即時預覽</h3>
        <RecordForm :key="table.id" :table="preview" readonly preview />
      </div>
    </div>
  </section>
</template>

<style scoped>
.layout-columns { display: grid; grid-template-columns: 1fr 1fr; gap: 24px; }
.layout-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
.layout-card { padding: 12px; border: 1px solid #cedbd6; border-radius: 8px; background: #fff; cursor: grab; }
.wide { grid-column: 1 / -1; }
.layout-preview { background: #f7faf8; padding: 16px; border-radius: 8px; min-width: 0; }
@media (max-width: 1000px) { .layout-columns { grid-template-columns: 1fr; } }
</style>
