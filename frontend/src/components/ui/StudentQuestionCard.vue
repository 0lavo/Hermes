<script setup lang="ts">
import { computed } from 'vue'
import BaseBadge from './BaseBadge.vue'

interface Props {
  author?: string
  readOnly?: boolean
  anonymous?: boolean
  question: string
  votes: number
  votedByMe?: boolean
  voting?: boolean
  disabled?: boolean
  tag?: string
  status?: 'live' | 'ready' | 'ended' | 'tag' | 'pending' | 'answered'
  statusText?: string
}

const props = withDefaults(defineProps<Props>(), {
  anonymous: false,
  readOnly: false,
  votes: 0,
  votedByMe: false,
  voting: false,
  disabled: false,
  status: 'live',
  statusText: 'Open',
})

const emit = defineEmits<{
  (e: 'vote'): void
}>()

const displayAuthor = computed(() =>
  props.anonymous ? 'Anonymous' : props.author,
)

const voteLabel = computed(() =>
  props.votedByMe
    ? 'Remove your vote'
    : 'Vote for this question',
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
      'relative flex flex-wrap items-start gap-x-4 gap-y-3 px-4 py-4 sm:flex-nowrap sm:gap-x-5 sm:px-6 transition-colors duration-200',
      answered ? 'bg-panel-2' : 'bg-panel',
      answered ? (readOnly ? 'pr-20 lg:pr-6' : 'pr-20') : '',
    ]"
  >
    <div class="relative w-14 shrink-0">
      <!-- Contagem só de leitura (dashboard do professor) -->
      <div
        v-if="readOnly"
        class="flex h-16 flex-col items-center justify-center"
        :class="answered ? 'text-muted' : 'text-biro'"
      >
        <span class="text-[28px] font-bold leading-none tabular-nums">{{ votes }}</span>
        <span class="mt-1 text-xs font-medium text-muted">{{ votes === 1 ? 'vote' : 'votes' }}</span>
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
          'flex h-16 w-14 flex-col items-center justify-center rounded-lg border',
          'cursor-pointer select-none transition-colors duration-150',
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
        <span class="mt-1 text-lg font-bold leading-5 tabular-nums">{{ votes }}</span>
      </button>
    </div>

    <div class="flex min-w-0 flex-1 flex-col gap-1.5">
      <p
        :class="[
          'break-words leading-snug',
          readOnly ? 'text-lg font-semibold sm:text-xl' : 'text-base font-medium sm:text-[17px]',
          answered ? 'text-muted' : 'text-ink',
        ]"
      >
        {{ question }}
      </p>

      <div class="flex flex-wrap items-center gap-x-2 gap-y-1.5">
        <span
          v-if="!readOnly || displayAuthor"
          :class="['text-[13px] font-semibold', answered ? 'text-muted' : 'text-graphite']"
        >
          {{ displayAuthor }}
        </span>

        <span
          v-if="anonymous && !readOnly"
          class="rounded-md bg-panel-2 px-1.5 py-0.5 text-xs font-medium text-muted"
        >
          Anonymous to peers
        </span>

        <BaseBadge v-if="tag" variant="tag">
          {{ tag }}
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
          Answered
        </BaseBadge>
        <span v-else class="sr-only">{{ statusText }}</span>
      </div>
    </div>

    <!-- O visto vermelho do professor: na margem esquerda do dashboard em ecrãs largos, à direita da linha nos outros casos -->
    <svg
      v-if="answered"
      data-tick
      :class="[
        'pen-tick pointer-events-none absolute right-3 top-3 h-12 w-16 text-pen',
        readOnly ? 'lg:right-auto lg:-left-20' : '',
      ]"
      viewBox="0 0 48 36"
      fill="none"
      aria-hidden="true"
    >
      <path
        d="M5 19c4 3 7 7 10 12C21 19 30 9 43 4"
        pathLength="48"
        stroke="currentColor"
        stroke-width="3.5"
        stroke-linecap="round"
        stroke-linejoin="round"
      />
    </svg>

    <div v-if="$slots.actions" class="w-full pl-18 sm:w-auto sm:shrink-0 sm:self-center sm:pl-0">
      <slot name="actions" />
    </div>
  </div>
</template>
