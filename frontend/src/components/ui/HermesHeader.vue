<script setup lang="ts">
import { language, setLanguage, t } from '@/i18n'
import HermesLogo from './HermesLogo.vue'
</script>

<template>
  <header class="w-full border-b border-rule bg-panel">
    <div class="max-w-6xl mx-auto px-4 sm:px-6 min-h-16 py-2.5 flex items-center justify-between gap-4">
      <HermesLogo />

      <div class="flex min-w-0 flex-wrap items-center justify-end gap-2">
        <slot />
        <select
          :value="language"
          :aria-label="t('Language')"
          class="h-11 shrink-0 cursor-pointer rounded-lg border border-rule bg-panel px-2 text-sm font-semibold text-ink focus-visible:outline-2 focus-visible:outline-biro"
          @change="setLanguage(($event.target as HTMLSelectElement).value === 'en' ? 'en' : 'pt')"
        >
          <option value="pt" lang="pt-PT" aria-label="Português">PT</option>
          <option value="en" lang="en-GB" aria-label="English">EN</option>
        </select>
      </div>
    </div>
  </header>
</template>
