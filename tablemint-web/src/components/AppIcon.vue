<script setup>
// 介面統一用這一組線條圖示（16×16、1.5 粗），取代 ⤢ ↗ ▤ ⋯ ✎ ⇔ 這類文字符號。
// 圖示只是輔助：按鈕仍要有文字、aria-label 或 title 說明用途。
const props = defineProps({ name: { type: String, required: true }, size: { type: Number, default: 16 } });
const paths = {
  plus: 'M8 3v10M3 8h10',
  x: 'M4 4l8 8M12 4l-8 8',
  'chevron-down': 'M4 6l4 4 4-4',
  'chevron-right': 'M6 4l4 4-4 4',
  more: 'M2.5 8a1 1 0 1 0 2 0a1 1 0 1 0-2 0M7 8a1 1 0 1 0 2 0a1 1 0 1 0-2 0M11.5 8a1 1 0 1 0 2 0a1 1 0 1 0-2 0',
  open: 'M9.5 2.5h4v4M13.5 2.5L8.5 7.5M6.5 13.5h-4v-4M2.5 13.5l5-5',
  link: 'M9 3h4v4M13 3L7 9M11.5 9.5v3a1 1 0 0 1-1 1h-7a1 1 0 0 1-1-1v-7a1 1 0 0 1 1-1h3',
  pencil: 'M10.5 2.5l3 3-8 8h-3v-3z',
  'arrow-up': 'M8 13V3M4 7l4-4 4 4',
  'arrow-down': 'M8 3v10M4 9l4 4 4-4',
  width: 'M2 8h12M5 5L2 8l3 3M11 5l3 3-3 3',
  star: 'M8 2l1.8 3.7 4 .6-2.9 2.8.7 4-3.6-1.9-3.6 1.9.7-4L2.2 6.3l4-.6z',
  trash: 'M3 4.5h10M6.5 4.5V3h3v1.5M4.5 4.5l.6 8.5h5.8l.6-8.5',
  subtable: 'M2.5 3h11v10h-11zM2.5 6.5h11M6 6.5V13',
  graph: 'M4 4h3v3H4zM9 9h3v3H9zM7 5.5h2.5v3.5',
  eye: 'M1.5 8s2.5-4.5 6.5-4.5S14.5 8 14.5 8s-2.5 4.5-6.5 4.5S1.5 8 1.5 8zM8 9.5a1.5 1.5 0 1 0 0-3 1.5 1.5 0 0 0 0 3z',
  filter: 'M2 3h12l-4.5 5.5V13l-3-1.5v-3z',
  sort: 'M5 3v10M2.5 10.5L5 13l2.5-2.5M11 13V3M8.5 5.5L11 3l2.5 2.5',
  help: 'M6 6a2 2 0 1 1 2.8 1.8c-.5.3-.8.7-.8 1.2v.5M8 12h.01M8 14.5a6.5 6.5 0 1 0 0-13 6.5 6.5 0 0 0 0 13z',
  menu: 'M2.5 4h11M2.5 8h11M2.5 12h11',
  sliders: 'M2.5 4h11M2.5 8h11M2.5 12h11M6 2.5v3M10.5 6.5v3M5 10.5v3',
  check: 'M3 8.5l3 3 7-7',
};
</script>

<template>
  <svg class="app-icon" :width="size" :height="size" viewBox="0 0 16 16" aria-hidden="true" focusable="false">
    <path :d="paths[props.name] || paths.more" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" />
  </svg>
</template>
