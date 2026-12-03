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

const answeredVoteStyle =
  'border-slate-300/70 bg-transparent text-slate-600 dark:border-slate-700 dark:text-slate-400'

function handleVote() {
  if (voteDisabled.value) return

  emit('vote')
}
</script>

<template>
  <div
    class="relative rounded-2xl border border-slate-200 dark:border-slate-700
           p-5 md:p-6 shadow-xs
           flex gap-5 items-start transition-all
           hover:border-slate-300 dark:hover:border-slate-600"
    :class="status === 'answered'
      ? 'bg-slate-100 dark:bg-slate-900 opacity-90 before:absolute before:inset-y-4 before:left-0 before:w-1 before:rounded-r-full before:bg-emerald-500 dark:before:bg-emerald-400'
      : 'bg-white dark:bg-slate-800/90'"
  >
    <div
      v-if="readOnly"
      class="flex h-[68px] w-14 shrink-0 flex-col items-center justify-center rounded-xl border"
      :class="status === 'answered'
        ? answeredVoteStyle
        : 'border-slate-200 bg-slate-50 text-indigo-600 dark:border-slate-700 dark:bg-slate-900/80 dark:text-indigo-400'"
    >
      <span class="text-lg font-bold tabular-nums">{{ votes }}</span>
      <span class="text-xs">{{ votes === 1 ? 'vote' : 'votes' }}</span>
    </div>
    <!-- Vote Button -->
    <button
      v-else
      type="button"
      @click="handleVote"
      :aria-pressed="votedByMe"
      :aria-label="voteLabel"
      :disabled="voteDisabled"
      :aria-busy="voting"
      :class="[
        'flex flex-col items-center justify-center w-14 h-[68px]',
        'shrink-0 rounded-xl border transition-all duration-200',
        'cursor-pointer select-none',
        'disabled:cursor-not-allowed',
        { 'disabled:opacity-60': status !== 'answered' },
        status === 'answered'
          ? answeredVoteStyle
          : votedByMe
          ? 'bg-[#4f46e5] border-[#4f46e5] text-white shadow-sm'
          : 'bg-slate-50 dark:bg-slate-900/80 border-slate-200 dark:border-slate-700 text-indigo-600 dark:text-indigo-400 hover:border-indigo-300 dark:hover:border-indigo-500/50',
      ]"
    >
      <!-- Voted Icon -->
      <svg
        v-if="votedByMe"
        class="w-4 h-4 shrink-0"
        fill="none"
        viewBox="0 0 24 24"
        stroke="currentColor"
        stroke-width="2.75"
        aria-hidden="true"
      >
        <path
          stroke-linecap="round"
          stroke-linejoin="round"
          d="M5 13l4 4L19 7"
        />
      </svg>

      <!-- Upvote Icon -->
      <svg
        v-else
        class="w-4 h-4 shrink-0"
        fill="none"
        viewBox="0 0 24 24"
        stroke="currentColor"
        stroke-width="2.5"
        aria-hidden="true"
      >
        <path
          stroke-linecap="round"
          stroke-linejoin="round"
          d="M5 15l7-7 7 7"
        />
      </svg>

      <span class="text-lg font-bold leading-5 mt-1 tabular-nums">
        {{ votes }}
      </span>
    </button>

    <!-- Student Content -->
    <div class="flex-1 min-w-0 flex flex-col gap-2">

      <!-- Author -->
      <div v-if="!readOnly || displayAuthor" class="flex flex-wrap items-center gap-2">
        <span class="text-sm font-semibold text-slate-900 dark:text-white">
          {{ displayAuthor }}
        </span>

        <span
          v-if="anonymous && !readOnly"
          class="text-xs px-2 py-0.5 rounded-md
                 bg-slate-100 dark:bg-slate-700
                 text-slate-500 dark:text-slate-300 font-medium"
        >
          Anonymous to peers
        </span>
      </div>

      <!-- Question -->
      <p
        class="text-base text-slate-900 dark:text-slate-100
               font-medium leading-relaxed break-words"
      >
        {{ question }}
      </p>

      <!-- Badges -->
      <div class="flex flex-wrap items-center gap-2 mt-1">
        <BaseBadge v-if="tag" variant="tag">
          {{ tag }}
        </BaseBadge>

        <BaseBadge
          :variant="status === 'pending' ? 'tag' : status"
          :class="{
            'bg-amber-100! text-amber-900! dark:bg-amber-950! dark:text-amber-300!': status === 'pending',
          }"
        >
          <svg
            v-if="status === 'answered'"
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
          {{ status === 'answered' ? 'Answered' : statusText }}
        </BaseBadge>

        <slot name="actions" />
      </div>

    </div>
  </div>
</template>
