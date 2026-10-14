<script setup>
import { computed, onMounted, ref } from 'vue';
import { api } from '../api';
import { canManageSchema, fieldTypeNames, store } from '../store';

const emit = defineEmits(['create', 'import', 'open', 'presets', 'demo']);

const presets = ref([]);
const workspaceName = computed(() => store.user?.workspace?.name || '我的工作區');

onMounted(async () => {
  if (!canManageSchema()) return;
  try {
    presets.value = await api('/api/field-presets');
  } catch {
    presets.value = [];
  }
});
</script>

<template>
  <section class="home">
    <article class="home-hero">
      <p class="home-kicker">{{ workspaceName }}</p>
      <h2>一起把資料填成表。</h2>
      <p class="home-lead">建立新資料表或直接匯入 Excel，並一鍵套用工作區常用欄位，快速完成配置。</p>
      <div v-if="canManageSchema()" class="d-flex flex-wrap gap-2">
        <button class="btn btn-mint" type="button" @click="emit('create')">建立 Table</button>
        <button class="btn btn-outline-secondary" type="button" @click="emit('demo')">匯入訂單範例</button>
      </div>
    </article>

    <div class="home-split" :class="{ single: !canManageSchema() }">
      <section class="home-panel">
        <header>
          <span>資料表</span>
          <b class="home-count">{{ store.tables.length }}</b>
        </header>
        <div class="home-scroll">
          <button
            v-for="table in store.tables"
            :key="table.id"
            class="home-row"
            type="button"
            @click="emit('open', table.id)">
            <span>{{ table.name }}</span>
            <small>{{ table.fields?.length || 0 }} 個欄位</small>
            <span class="home-chevron" aria-hidden="true">›</span>
          </button>
          <p v-if="!store.tables.length" class="home-empty">這個工作區還沒有 Table。</p>
        </div>
      </section>

      <section v-if="canManageSchema()" class="home-panel">
        <header>
          <span>常用欄位</span>
          <b class="home-count">{{ presets.length }}</b>
          <button class="icon-button home-add" type="button" aria-label="新增常用欄位" @click="emit('presets')">＋</button>
        </header>
        <div class="home-scroll">
          <button
            v-for="preset in presets"
            :key="preset.id"
            class="home-row"
            type="button"
            @click="emit('presets')">
            <span>{{ preset.label }}</span>
            <small>{{ fieldTypeNames[preset.type] || preset.type }}</small>
          </button>
          <p v-if="!presets.length" class="home-empty">還沒有常用欄位。按＋可以新增。</p>
        </div>
      </section>
    </div>

    <section v-if="canManageSchema()" class="home-panel home-steps">
      <header><span>步驟</span></header>
      <ol>
        <li><b>01</b><span>建立 Table<small>從空白開始，或直接匯入現有檔案</small></span></li>
        <li><b>02</b><span>配置欄位<small>自訂結構，或一鍵套用工作區常用欄位</small></span></li>
        <li><b>03</b><span>填入資料<small>開始新增紀錄，輕鬆管理每一筆數據</small></span></li>
      </ol>
    </section>
  </section>
</template>
