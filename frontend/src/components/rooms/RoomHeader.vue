<script setup lang="ts">
defineProps<{ code: string; name: string }>()
</script>

<template>
  <section class="mb-6 grid grid-cols-1 items-start gap-4 sm:grid-cols-2 sm:gap-6">
    <div class="min-w-0">
      <h1 class="break-words text-2xl font-bold tracking-tight sm:text-4xl">{{ name }}</h1>
      <p class="mt-3 text-lg font-semibold sm:text-xl">Classroom · {{ code }}</p>
    </div>
    <slot />
  </section>
</template>
