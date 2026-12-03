<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref, watch } from 'vue'
import axios from 'axios'
import { useRouter } from 'vue-router'

import JoinRoomModal from '@/components/rooms/JoinRoomModal.vue'
import RoomHeader from '@/components/rooms/RoomHeader.vue'
import ThemeToggle from '@/components/ui/ThemeToggle.vue'
import HermesHeader from '@/components/ui/HermesHeader.vue'
import BaseButton from '@/components/ui/BaseButton.vue'
import BaseCard from '@/components/ui/BaseCard.vue'
import StudentQuestionCard from '@/components/ui/StudentQuestionCard.vue'

import { QUESTION_MAX_LENGTH, useRoomQuestions } from '@/composables/useRoomQuestions'
import { getRoomDetails, type RoomDetails } from '@/services/roomService'
import {
  joinRoomGroup,
  leaveRoomGroup,
  onRoomQuestionsChanged,
  onRoomRecovery,
  onSessionEnded,
} from '@/services/signalRService'
import { useAuthStore } from '@/stores/auth'

const { code } = defineProps<{ code: string }>()
const router = useRouter()
const auth = useAuthStore()
const draft = ref('')
const room = ref<RoomDetails | null>(null)
const roomError = ref('')
const isIdentityOpen = ref(false)
const isChangingIdentity = ref(false)
const checkingSession = ref(false)
const detailsController = new AbortController()
let disposed = false
let leaving = false
let groupRequested = false
let sessionEndedByHub = false
let identityVersion = 0
let questionChangeDuringSync = false
let syncInFlight: Promise<void> | undefined
const unsubscribe: (() => void)[] = []

const {
  sortedQuestions,
  isLoading,
  isSubmitting,
  loadError,
  loadStatus,
  actionError,
  actionStatus,
  refreshQuestions,
  resyncQuestions,
  questionsChanged,
  submitQuestion,
  toggleVote,
  isVoting,
} = useRoomQuestions(code)

function isCurrentRoom() {
  const route = router.currentRoute.value
  return !disposed && !leaving && route.name === 'student-room' && route.params.code === code
}

async function redirect(name: 'login' | 'MyRooms' | 'session-ended') {
  if (!isCurrentRoom()) return
  leaving = true
  if (name === 'login') auth.logout()
  await router.replace({ name })
}

function handleAccessStatus(status: number | null) {
  switch (status) {
    case 401:
      void redirect('login')
      return true
    case 403:
    case 404:
      void redirect('MyRooms')
      return true
    default:
      return false
  }
}

watch(loadStatus, (status) => {
  if (status === 409) void redirect('session-ended')
  else handleAccessStatus(status)
})
watch(actionStatus, (status) => {
  // A vote can also fail with 404 when another student has removed the question.
  if (status !== 404) handleAccessStatus(status)
})

async function handleSubmit() {
  if (!room.value || checkingSession.value || isChangingIdentity.value) return
  if (await submitQuestion(draft.value)) draft.value = ''
}

async function handleLeaveRoom() {
  await router.push({ name: 'MyRooms' })
}

function handleIdentityChanged(result: { code: string; anonymous: boolean }) {
  if (!isCurrentRoom() || result.code !== code || !room.value) return
  identityVersion++
  room.value.anonymous = result.anonymous
}

async function syncRoom(joinGroup: boolean) {
  if (!isCurrentRoom()) return
  if (syncInFlight) return syncInFlight

  checkingSession.value = true
  roomError.value = ''
  questionChangeDuringSync = false
  syncInFlight = loadRoom(joinGroup).then(async () => {
    if (questionChangeDuringSync && isCurrentRoom()) await resyncQuestions()
  })
  try {
    await syncInFlight
  } finally {
    checkingSession.value = false
    syncInFlight = undefined
  }
}

async function loadRoom(joinGroup: boolean) {
  const version = identityVersion
  let details: RoomDetails
  try {
    details = await getRoomDetails(code, detailsController.signal)
  } catch (error) {
    if (!isCurrentRoom()) return
    const status = axios.isAxiosError(error) ? error.response?.status ?? null : null
    if (!handleAccessStatus(status)) roomError.value = 'Could not load classroom details.'
    return
  }

  if (!isCurrentRoom()) return
  if (details.anonymous === null) {
    await redirect('MyRooms')
    return
  }
  if (details.status !== 'active') {
    await redirect('session-ended')
    return
  }

  if (version !== identityVersion && room.value) details.anonymous = room.value.anonymous
  room.value = details
  if (joinGroup) {
    groupRequested = true
    try {
      await joinRoomGroup(code)
    } catch {
      if (!isCurrentRoom()) return
      roomError.value = 'Live updates are unavailable.'
    }
  }

  if (isCurrentRoom()) {
    questionChangeDuringSync = false
    await resyncQuestions()
  }
}

onMounted(() => {
  unsubscribe.push(
    onSessionEnded((event) => {
      if (event.code !== code || !isCurrentRoom()) return

      sessionEndedByHub = true
      void redirect('session-ended')
    }),
    onRoomRecovery(async (event) => {
      if (event.code !== code || !isCurrentRoom()) return

      if (syncInFlight) await syncInFlight
      await syncRoom(!event.recovered)
    }),
    onRoomQuestionsChanged(() => {
      if (!room.value || !isCurrentRoom()) return
      if (checkingSession.value && !isLoading.value) questionChangeDuringSync = true
      else questionsChanged()
    }),
  )

  void syncRoom(true)
})

onBeforeUnmount(() => {
  disposed = true
  detailsController.abort()
  for (const stop of unsubscribe) stop()

  if (groupRequested && !sessionEndedByHub) {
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
      <BaseCard v-if="roomError" class="mb-4">
        <p role="alert" class="text-sm text-red-500 mb-3">{{ roomError }}</p>
        <BaseButton variant="secondary" :disabled="checkingSession" @click="syncRoom(true)">
          Try again
        </BaseButton>
      </BaseCard>
      <p v-else-if="!room" role="status">Loading classroom...</p>

      <RoomHeader v-if="room" :name="room.name" :code="room.code">
        <div
          role="group"
          aria-label="Room options"
          class="flex flex-wrap items-center justify-end gap-x-3 gap-y-2"
        >
          <p aria-live="polite" class="text-sm text-slate-600 dark:text-slate-300">
            Identity:
            {{ room.anonymous ? 'Anonymous' : 'Visible' }}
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
      </RoomHeader>

      <!-- Lista de dúvidas -->
      <section v-if="room" aria-labelledby="questions-heading">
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
          v-if="(checkingSession || isLoading) && sortedQuestions.length === 0"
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
            !checkingSession &&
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
              checkingSession ||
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
      v-if="room"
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
          :disabled="checkingSession || isSubmitting || isChangingIdentity || !draft.trim() || Boolean(loadError)"
        >
          {{ isSubmitting ? 'Submitting...' : 'Submit question' }}
        </BaseButton>
      </form>
    </footer>

    <JoinRoomModal
      v-if="room"
      :open="isIdentityOpen"
      :room-code="code"
      :current-anonymous="room.anonymous"
      :blocked="checkingSession"
      @close="isIdentityOpen = false"
      @joined="handleIdentityChanged"
      @submitting="isChangingIdentity = $event"
    />
  </div>
</template>
