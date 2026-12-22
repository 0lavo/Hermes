<script setup lang="ts">
interface Props {
  variant?: 'live' | 'ready' | 'ended' | 'tag' | 'answered'
  dot?: boolean
}
withDefaults(defineProps<Props>(), { variant: 'tag', dot: false })
</script>

<template>
  <span
    :class="[
      'inline-flex items-center gap-1.5 rounded-md px-2 py-1 text-xs font-semibold leading-none',
      variant === 'live' ? 'bg-live-soft text-live' : '',
      variant === 'ready' ? 'bg-biro-soft text-biro' : '',
      variant === 'answered' ? 'bg-pen-soft text-pen' : '',
      variant === 'ended' ? 'bg-panel-2 text-graphite' : '',
      variant === 'tag' ? 'bg-panel-2 text-graphite' : '',
    ]"
  >
    <span
      v-if="dot"
      :class="['h-1.5 w-1.5 rounded-full', variant === 'live' ? 'bg-live animate-pulse motion-reduce:animate-none' : 'bg-current']"
    />
    <slot />
  </span>
</template>