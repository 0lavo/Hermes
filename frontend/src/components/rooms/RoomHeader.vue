<script setup lang="ts">
import { computed } from 'vue'

const props = defineProps<{ code: string; name: string; inlineActions?: boolean }>()

// Mantém o "·" colado à palavra anterior, para não começar uma linha.
const displayName = computed(() => props.name.replace(/ ·/g, '\u00a0·'))
</script>

<template>
  <section
    class="flex flex-col"
    :class="inlineActions
      ? 'mb-4 gap-3 lg:flex-row lg:items-center lg:justify-between lg:gap-4'
      : 'mb-6 gap-4 sm:mb-8 sm:flex-row sm:items-start sm:justify-between sm:gap-8'"
  >
    <div class="min-w-0">
      <h1 class="break-words [text-wrap:wrap] text-[28px] font-bold leading-tight tracking-tight text-ink sm:text-4xl">{{ displayName }}</h1>
      <slot name="meta" />
    </div>

    <div
      class="flex shrink-0"
      :class="inlineActions ? 'flex-wrap items-center gap-2' : 'flex-col gap-3 sm:items-end'"
    >
      <p
        class="inline-flex w-fit items-baseline gap-3 rounded-lg border border-rule bg-panel px-4 py-2"
        :class="{ 'lg:order-last': inlineActions }"
      >
        <span class="text-[13px] font-semibold text-muted">Classroom</span>
        <span class="text-[30px] leading-tight font-bold tracking-[0.08em] text-biro tabular-nums">{{ code }}</span>
      </p>
      <slot />
    </div>
  </section>
</template>
