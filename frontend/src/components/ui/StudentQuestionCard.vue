<script setup lang="ts">
import { t } from '@/i18n'
import { computed } from 'vue'
import BaseBadge from './BaseBadge.vue'

interface Props {
  author?: string
  readOnly?: boolean
  compact?: boolean
  anonymous?: boolean
  question: string
  votes: number
  votedByMe?: boolean
  voting?: boolean
  disabled?: boolean
  tag?: string
  status?: 'live' | 'ready' | 'ended' | 'tag' | 'pending' | 'answered'
  statusText?: string
  needsClarification?: boolean
}

const props = withDefaults(defineProps<Props>(), {
  anonymous: false,
  readOnly: false,
  votes: 0,
  votedByMe: false,
  voting: false,
  disabled: false,
  status: 'live',
})

const emit = defineEmits<{
  (e: 'vote'): void
}>()

const displayAuthor = computed(() =>
  props.anonymous ? t('Anonymous') : props.author,
)

const voteLabel = computed(() =>
  props.votedByMe
    ? t('Remove your vote')
    : t('Vote for this question'),
)

const voteDisabled = computed(() =>
  props.disabled || props.voting || props.status === 'answered',
)

const answered = computed(() => props.status === 'answered')

function handleVote() {
  if (voteDisabled.value) return

  emit('vote')
}
</script>

<template>
  <div
    :data-status="status"
    :class="[
      'flex min-w-0 flex-wrap items-center gap-x-4 gap-y-3 border-l-4 transition-colors duration-200 motion-reduce:transition-none sm:flex-nowrap',
      compact ? 'px-4 py-3.5' : 'px-4 py-4 sm:gap-x-5 sm:px-6',
      answered ? 'border-l-live bg-panel-2' : 'border-l-transparent bg-panel',
    ]"
  >
    <div :class="['shrink-0', compact ? 'w-12' : 'w-14']">
      <!-- Contagem só de leitura (dashboard do professor) -->
      <div
        v-if="readOnly"
        class="flex h-16 flex-col items-center justify-center"
        :class="answered ? 'text-muted' : 'text-biro'"
      >
        <span class="text-[28px] font-bold leading-none tabular-nums">{{ votes }}</span>
        <span class="mt-1 text-xs font-medium text-muted">{{ votes === 1 ? t('vote') : t('votes') }}</span>
      </div>

      <!-- Botão de voto (aluno) -->
      <button
        v-else
        type="button"
        @click="handleVote"
        :aria-pressed="votedByMe"
        :aria-label="voteLabel"
        :disabled="voteDisabled"
        :aria-busy="voting"
        :class="[
          'flex w-full flex-col items-center justify-center rounded-lg border',
          compact ? 'h-14' : 'h-16',
          'cursor-pointer select-none transition-colors duration-150 motion-reduce:transition-none',
          'focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-biro',
          'disabled:cursor-not-allowed',
          { 'disabled:opacity-60': !answered },
          answered
            ? 'border-rule bg-transparent text-muted'
            : votedByMe
              ? 'border-biro bg-biro text-on-biro'
              : 'border-rule-strong bg-panel text-biro hover:border-biro hover:bg-biro-soft',
        ]"
      >
        <svg
          v-if="votedByMe"
          class="h-4 w-4 shrink-0"
          fill="none"
          viewBox="0 0 24 24"
          stroke="currentColor"
          stroke-width="2.5"
          aria-hidden="true"
        >
          <path stroke-linecap="round" stroke-linejoin="round" d="M5 13l4 4L19 7" />
        </svg>
        <svg
          v-else-if="!answered"
          class="h-4 w-4 shrink-0"
          fill="none"
          viewBox="0 0 24 24"
          stroke="currentColor"
          stroke-width="2.25"
          aria-hidden="true"
        >
          <path stroke-linecap="round" stroke-linejoin="round" d="M5 15l7-7 7 7" />
        </svg>
        <span :class="['mt-1 font-bold leading-5 tabular-nums', compact ? 'text-sm' : 'text-lg']">{{ votes }}</span>
      </button>
    </div>

    <div class="flex min-w-0 flex-1 flex-col gap-1.5">
      <p
        v-if="displayAuthor"
        :class="['wrap-anywhere text-[13px] font-semibold', answered ? 'text-muted' : 'text-graphite']"
      >
        {{ displayAuthor }}
      </p>
      <p
        :class="[
          'wrap-anywhere leading-snug',
          compact ? 'text-[15px] font-semibold' : '',
          !compact && readOnly ? 'text-lg font-semibold sm:text-xl' : '',
          !compact && !readOnly ? 'text-base font-medium sm:text-[17px]' : '',
          answered ? 'text-muted' : 'text-ink',
        ]"
      >
        {{ question }}
      </p>

      <div
        v-if="answered || (status === 'pending' && needsClarification) || tag || $slots.metadata || (anonymous && !readOnly)"
        class="flex flex-wrap items-center gap-x-2 gap-y-1.5"
      >
        <span
          v-if="anonymous && !readOnly"
          class="rounded-md bg-panel-2 px-2 py-0.5 text-xs font-medium text-graphite"
        >
          {{ t('Anonymous to teacher & peers') }}
        </span>

        <BaseBadge v-if="tag" variant="tag">
          {{ tag }}
        </BaseBadge>

        <BaseBadge v-if="status === 'pending' && needsClarification" variant="ready">
          {{ t('Needs clarification') }}
        </BaseBadge>

        <!-- Uma dúvida em aberto é o estado normal: o texto fica só para leitores de ecrã. -->
        <BaseBadge v-if="answered" variant="answered">
          <svg
            class="size-3 shrink-0"
            viewBox="0 0 16 16"
            fill="none"
            stroke="currentColor"
            stroke-width="2"
            stroke-linecap="round"
            stroke-linejoin="round"
            aria-hidden="true"
          >
            <path d="m3.5 8 3 3 6-6" />
          </svg>
          {{ t('Answered') }}
        </BaseBadge>
        <slot name="metadata" />
      </div>
      <span v-if="!answered" class="sr-only">{{ statusText ?? t('Open') }}</span>
    </div>

    <div v-if="$slots.actions" class="w-full pt-1 sm:w-auto sm:shrink-0 sm:self-center sm:pt-0">
      <slot name="actions" />
    </div>
  </div>
</template>
