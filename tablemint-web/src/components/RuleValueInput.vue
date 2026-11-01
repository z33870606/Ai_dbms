<script setup>
defineProps({ field: Object, modelValue: { default: '' }, label: { type: String, default: '值' } });
const emit = defineEmits(['update:modelValue']);
</script>
<template>
  <select v-if="field?.type === 'singleSelect'" :value="modelValue" :aria-label="label" class="form-select" @change="emit('update:modelValue',$event.target.value)"><option value="">請選擇</option><option v-for="o in field.options" :value="o.value" :key="o.value">{{ o.label }}</option></select>
  <input v-else :value="modelValue" :aria-label="label" class="form-control" :type="field?.type === 'number' ? 'number' : field?.type === 'date' ? 'date' : 'text'" step="any" :placeholder="field?.type === 'link' ? '資料 Id' : label" @input="emit('update:modelValue', field?.type === 'number' && $event.target.value !== '' ? Number($event.target.value) : $event.target.value)">
</template>
