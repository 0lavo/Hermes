<script setup lang="ts">
import { t } from '@/i18n'
import { computed, onBeforeUnmount, ref } from 'vue'
import BaseButton from '@/components/ui/BaseButton.vue'

const props = defineProps<{
  code: string
  name: string
  inlineActions?: boolean
  hideCode?: boolean
}>()

const displayName = computed(() => props.name.replace(/ ·/g, '\u00a0·'))

const status = ref<'idle' | 'copied' | 'error'>('idle')
const copyLabel = computed(() => t(status.value === 'copied' ? 'Copied!' : status.value === 'error' ? 'Failed' : 'Copy'))
let timer: ReturnType<typeof setTimeout> | undefined

async function copyCode() {
  let ok = false

  try {
    if (navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(props.code)
      ok = true
    }
  } catch {
    ok = false
  }

  if (!ok) {
    const el = document.createElement('textarea')
    try {
      el.value = props.code
      el.setAttribute('readonly', '')
      el.style.cssText = 'position:fixed;opacity:0;pointer-events:none'
      document.body.appendChild(el)
      el.select()
      ok = document.execCommand('copy')
    } catch {
      ok = false
    } finally {
      el.remove()
    }
  }

  status.value = ok ? 'copied' : 'error'
  clearTimeout(timer)
  timer = setTimeout(() => {
    status.value = 'idle'
  }, 2000)
}

onBeforeUnmount(() => clearTimeout(timer))
</script>

<template>
  <section
    class="flex min-w-0 flex-col"
    :class="inlineActions
      ? 'mb-4 gap-2 lg:flex-row lg:items-center lg:justify-between lg:gap-4'
      : 'mb-6 gap-4 sm:mb-8 sm:flex-row sm:items-start sm:justify-between sm:gap-8'"
  >
    <div class="min-w-0">
      <h1 class="break-words text-[28px] font-bold leading-tight tracking-tight text-ink sm:text-4xl">
        {{ displayName }}
      </h1>
      <slot name="meta" />
    </div>

    <div
      v-if="!hideCode || $slots.default"
      class="flex shrink-0 flex-wrap gap-2"
      :class="inlineActions ? 'items-stretch' : 'flex-col items-center sm:items-end'"
    >
      <div
        v-if="!hideCode"
        class="inline-flex w-fit items-center rounded-lg border border-rule bg-panel"
        :class="inlineActions ? 'gap-1 px-2 py-1' : 'gap-3 px-4 py-2'"
      >
        <div class="flex" :class="inlineActions ? 'flex-col' : 'items-baseline gap-3'">
          <span class="font-semibold text-muted" :class="inlineActions ? 'text-xs' : 'text-[13px]'">{{ t('Classroom') }}</span>
          <span
            class="font-bold leading-tight tracking-[0.08em] text-biro tabular-nums"
            :class="inlineActions ? 'text-lg' : 'text-[30px]'"
          >
            {{ code }}
          </span>
        </div>

        <BaseButton
          type="button"
          variant="ghost"
          size="sm"
          class="shrink-0"
          :class="inlineActions ? 'size-11 p-0!' : 'min-h-9'"
          :aria-label="t('Copy room code {code}', { code })"
          :title="inlineActions ? copyLabel : undefined"
          @click="copyCode"
        >
          <svg
            v-if="inlineActions"
            aria-hidden="true"
            class="size-4"
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            stroke-width="2"
            stroke-linecap="round"
            stroke-linejoin="round"
          >
            <path v-if="status === 'copied'" class="text-live" d="m5 12 4 4L19 6" />
            <path v-else-if="status === 'error'" class="text-pen" d="m6 6 12 12M18 6 6 18" />
            <template v-else>
              <rect x="8" y="8" width="13" height="13" rx="2" />
              <path d="M16 5V4a1 1 0 0 0-1-1H5a2 2 0 0 0-2 2v10a1 1 0 0 0 1 1h1" />
            </template>
          </svg>
          <template v-else>{{ copyLabel }}</template>
        </BaseButton>
      </div>

      <span class="sr-only" aria-live="polite">
        {{ status === 'copied' ? t('Room code copied to clipboard.') : status === 'error' ? t('Could not copy room code.') : '' }}
      </span>

      <slot />
    </div>
  </section>
</template>
