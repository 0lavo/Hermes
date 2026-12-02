<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import axios from 'axios'
import { useRouter } from 'vue-router'

import JoinRoomModal from '@/components/rooms/JoinRoomModal.vue'
import ThemeToggle from '@/components/ui/ThemeToggle.vue'
import HermesHeader from '@/components/ui/HermesHeader.vue'
import BaseButton from '@/components/ui/BaseButton.vue'
import BaseCard from '@/components/ui/BaseCard.vue'
import StudentQuestionCard from '@/components/ui/StudentQuestionCard.vue'

import { QUESTION_MAX_LENGTH, useRoomQuestions } from '@/composables/useRoomQuestions'
import { joinRoom } from '@/services/roomService'
import {
  joinRoomGroup,
  leaveRoomGroup,
  onRoomRecovery,
  onSessionEnded,
} from '@/services/signalRService'

const props = withDefaults(
  defineProps<{
    code: string
    roomName?: string
    anonymous?: boolean | null
  }>(),
  {
    roomName: '',
    anonymous: null,
  },
)

const router = useRouter()
const draft = ref('')
const code = props.code
const currentAnonymous = ref(props.anonymous)
const isIdentityOpen = ref(false)
const isChangingIdentity = ref(false)
const checkingSession = ref(false)
let recoveryDeferred = false
let groupJoinDeferred = false
let disposed = false
let sessionEndedByHub = false
let openingEndedView = false
let stopSessionEnded: (() => void) | undefined
let stopRoomRecovery: (() => void) | undefined

const {
  sortedQuestions,
  isLoading,
  isSubmitting,
  loadError,
  actionError,
  refreshQuestions,
  resyncQuestions,
  submitQuestion,
  toggleVote,
  isVoting,
} = useRoomQuestions(props.code)

async function handleSubmit() {
  if (isChangingIdentity.value) return

  const submitted = await submitQuestion(draft.value)

  if (submitted) {
    draft.value = ''
  }
}

async function handleLeaveRoom() {
  await router.push({ name: 'MyRooms' })
}

function isCurrentRoom() {
  const route = router.currentRoute.value
  return !disposed && route.name === 'student-room' && route.params.code === code
}

async function openEndedView() {
  if (!isCurrentRoom() || openingEndedView) return

  openingEndedView = true
  try {
    await router.replace({ name: 'session-ended' })
  } finally {
    openingEndedView = false
  }
}

function updateConfirmedIdentity(anonymous: boolean) {
  currentAnonymous.value = anonymous
  router.options.history.replace(router.currentRoute.value.fullPath, {
    studentRoomCode: code,
    studentRoomAnonymous: anonymous,
  })
}

function handleIdentityChanged(result: { code: string; anonymous: boolean }) {
  if (!isCurrentRoom() || openingEndedView || result.code !== code) return

  updateConfirmedIdentity(result.anonymous)
  if (groupJoinDeferred) {
    groupJoinDeferred = false
    void joinRoomGroup(code).then(resyncQuestions, recoverAfterConnectionFailure)
  }
}

function handleIdentitySubmitting(submitting: boolean) {
  isChangingIdentity.value = submitting

  if (!submitting && recoveryDeferred) {
    recoveryDeferred = false
    void recoverAfterConnectionFailure()
  }
}

async function recoverAfterConnectionFailure() {
  if (!isCurrentRoom() || openingEndedView || checkingSession.value) return
  if (isChangingIdentity.value) {
    recoveryDeferred = true
    return
  }

  const anonymous = currentAnonymous.value
  if (anonymous === null) {
    groupJoinDeferred = true
    return
  }

  checkingSession.value = true
  try {
    // Reuse the confirmed choice because joining can update participation.
    const result = await joinRoom(code, anonymous)
    if (isCurrentRoom() && !openingEndedView && !sessionEndedByHub) {
      updateConfirmedIdentity(result.anonymous)
      // The failed recovery removed this group from the service's tracked rooms.
      await joinRoomGroup(code).catch(() => undefined)
    }
  } catch (error) {
    if (axios.isAxiosError(error) && error.response?.status === 409) {
      await openEndedView()
    }
  } finally {
    checkingSession.value = false
  }
}

onMounted(() => {
  stopSessionEnded = onSessionEnded((event) => {
    if (event.code !== code || !isCurrentRoom()) return

    // The SignalR service already schedules the group leave for this event.
    sessionEndedByHub = true
    void openEndedView()
  })

  stopRoomRecovery = onRoomRecovery(async (event) => {
    if (event.code !== code || !isCurrentRoom() || openingEndedView) return

    if (!event.recovered) await recoverAfterConnectionFailure()
    if (isCurrentRoom()) await resyncQuestions()
  })

  void joinRoomGroup(code).catch(recoverAfterConnectionFailure)
  void refreshQuestions()
})

onBeforeUnmount(() => {
  disposed = true
  stopSessionEnded?.()
  stopRoomRecovery?.()

  if (!sessionEndedByHub) {
    void leaveRoomGroup(code).catch(() => {
      console.error('Could not leave the classroom group.')
    })
  }
})
</script>

<template>
  <div class="min-h-dvh flex flex-col">
    <!-- Cabeçalho -->
    <HermesHeader>
      <BaseButton
        variant="danger"
        class="shrink-0"
        @click="handleLeaveRoom"
      >
        Leave room
      </BaseButton>
    </HermesHeader>

    <!-- Conteúdo principal -->
    <main
      class="w-full max-w-6xl mx-auto px-4 sm:px-6
             pt-4 sm:pt-8 pb-6 flex-1"
    >
      <!-- Identificação da sala -->
      <section class="mb-6 grid grid-cols-1 items-start gap-4 sm:grid-cols-2 sm:gap-6">
        <div class="min-w-0">
          <h1 class="text-2xl font-bold tracking-tight sm:text-4xl">ROOM {{ code }}</h1>
          <h2 class="mt-3 break-words text-lg font-semibold sm:text-xl">
            {{ roomName || 'Classroom' }}
          </h2>
        </div>

        <div
          role="group"
          aria-label="Room options"
          class="flex flex-wrap items-center justify-end gap-x-3 gap-y-2"
        >
          <p aria-live="polite" class="text-sm text-slate-600 dark:text-slate-300">
            Identity:
            {{ currentAnonymous === null ? 'Unknown' : currentAnonymous ? 'Anonymous' : 'Visible' }}
          </p>
          <BaseButton
            variant="secondary"
            aria-label="Change identity"
            :disabled="checkingSession || isSubmitting"
            @click="isIdentityOpen = true"
          >
            Change
          </BaseButton>
          <ThemeToggle />
        </div>
      </section>

      <!-- Lista de dúvidas -->
      <section aria-labelledby="questions-heading">
        <div class="flex items-center justify-between gap-3 mb-4">
          <h2
            id="questions-heading"
            class="text-lg sm:text-xl font-semibold"
          >
            Class questions
          </h2>

          <span class="text-sm text-slate-500 dark:text-slate-400">
            {{ sortedQuestions.length }} questions
          </span>
        </div>

        <!-- Carregamento inicial -->
        <p
          v-if="isLoading && sortedQuestions.length === 0"
          role="status"
          class="text-sm text-slate-500 dark:text-slate-400"
        >
          Loading questions...
        </p>

        <!-- Erro de carregamento -->
        <BaseCard v-if="loadError" class="mb-4">
          <p role="alert" class="text-sm text-red-500 mb-3">
            {{ loadError }}
          </p>

          <BaseButton
            variant="secondary"
            :disabled="isLoading"
            @click="refreshQuestions"
          >
            Try again
          </BaseButton>
        </BaseCard>

        <!-- Estado vazio -->
        <BaseCard
          v-if="
            !isLoading &&
            !loadError &&
            sortedQuestions.length === 0
          "
          class="text-center"
        >
          <p class="font-semibold">
            No questions yet
          </p>

          <p class="text-sm text-slate-500 dark:text-slate-400 mt-2">
            Be the first to ask a question.
          </p>
        </BaseCard>

        <!-- Scroll independente -->
        <div
          v-if="sortedQuestions.length > 0"
          class="flex flex-col gap-3 overflow-y-auto
                 max-h-[30dvh] sm:max-h-[50dvh] pr-2 pb-2"
          :aria-busy="isLoading"
        >
          <StudentQuestionCard
            v-for="question in sortedQuestions"
            :key="question.id"
            :author="question.author ?? ''"
            :anonymous="question.author === null"
            :question="question.text"
            :votes="question.votes"
            :voted-by-me="question.votedByMe"
            :voting="isVoting(question.id)"
            :disabled="
              question.status === 'answered' ||
              Boolean(loadError)
            "
            :status="
              question.status === 'answered'
                ? 'ready'
                : 'live'
            "
            :status-text="
              question.status === 'answered'
                ? 'Answered'
                : 'Open'
            "
            @vote="toggleVote(question.id)"
          />
        </div>
      </section>
    </main>

    <!-- Formulário de submissão -->
    <footer
      class="border-t border-slate-200 dark:border-slate-700
             bg-white/80 dark:bg-slate-900/80 backdrop-blur-md"
    >
      <form
        class="max-w-6xl mx-auto px-4 py-4 flex flex-col gap-3 sm:px-6 sm:py-5 sm:gap-4"
        @submit.prevent="handleSubmit"
      >
        <label
          for="question-text"
          class="text-base sm:text-lg font-semibold"
        >
          What's on your mind?
        </label>

        <div>
          <textarea
            id="question-text"
            v-model="draft"
            rows="3"
            :maxlength="QUESTION_MAX_LENGTH"
            placeholder="Type your question here..."
            :disabled="isSubmitting"
            class="w-full resize-y min-h-24 rounded-xl
                   border border-slate-300 dark:border-slate-700
                   bg-white dark:bg-slate-800
                   px-4 py-3 text-sm
                   focus:outline-none focus:ring-2
                   focus:ring-primary
                   disabled:opacity-60"
          ></textarea>

          <p class="text-right text-xs text-slate-500 mt-1">
            {{ draft.length }} / {{ QUESTION_MAX_LENGTH }}
          </p>
        </div>

        <!-- Erros de submissão ou votação -->
        <p
          v-if="actionError"
          role="alert"
          class="rounded-lg bg-red-50 dark:bg-red-950/50
                 text-red-600 dark:text-red-300 p-3 text-sm"
        >
          {{ actionError }}
        </p>

        <BaseButton
          type="submit"
          class="w-full sm:w-auto sm:self-end"
          :disabled="isSubmitting || isChangingIdentity || !draft.trim() || Boolean(loadError)"
        >
          {{ isSubmitting ? 'Submitting...' : 'Submit question' }}
        </BaseButton>
      </form>
    </footer>

    <JoinRoomModal
      :open="isIdentityOpen"
      :room-code="code"
      :current-anonymous="currentAnonymous"
      :blocked="checkingSession"
      @close="isIdentityOpen = false"
      @joined="handleIdentityChanged"
      @submitting="handleIdentitySubmitting"
    />
  </div>
</template>
