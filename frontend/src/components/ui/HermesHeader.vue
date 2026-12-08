<script setup lang="ts">
import HermesLogo from './HermesLogo.vue'
</script>

<template>
  <header class="w-full border-b border-rule bg-panel">
    <div class="max-w-6xl mx-auto px-4 sm:px-6 min-h-16 py-2.5 flex items-center justify-between gap-4">
      <HermesLogo />

      <div class="flex items-center gap-2">
        <slot />
      </div>
    </div>
  </header>
</template>
