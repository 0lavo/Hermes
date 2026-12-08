<script setup lang="ts">
interface Props {
  interactive?: boolean
  active?: boolean
}

defineProps<Props>()
</script>

<template>
  <div
    :class="[
      'rounded-xl border bg-panel p-5 md:p-6 transition-colors duration-150',
      active ? 'border-live ring-1 ring-live/25' : 'border-rule',
      interactive ? 'hover:border-rule-strong cursor-pointer' : '',
    ]"
  >
    <slot />
  </div>
</template>
