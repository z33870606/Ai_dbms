<script setup>
defineProps({
  error: { type: String, default: '' },
  busy: { type: Boolean, default: false },
  hasInvite: { type: Boolean, default: false },
});
const emit = defineEmits(['login']);
</script>

<template>
  <main class="auth-gate d-flex align-items-center justify-content-center">
    <div class="card shadow-sm auth-card">
      <div class="card-body p-4 text-center">
        <div class="brand-mark mx-auto mb-3">T</div>
        <h1 class="h4">TableMint 工作台</h1>
        <p class="text-secondary mb-4">
          {{ error ? '目前無法完成登入。' : '登入後即可進入你的工作區。' }}
        </p>
        <p v-if="hasInvite" class="alert alert-info py-2">登入後會自動加入邀請你的工作區。</p>
        <p v-if="error" class="alert alert-danger py-2 text-start">{{ error }}</p>
        <button class="btn btn-success w-100" type="button" :disabled="busy" @click="emit('login')">
          {{ busy ? '前往登入…' : '登入或註冊' }}
        </button>
      </div>
    </div>
  </main>
</template>
