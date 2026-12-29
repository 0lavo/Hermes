<script setup lang="ts">
import { t, translateMessage } from '@/i18n'
import { onBeforeUnmount, ref, watch } from 'vue'
import axios from 'axios'
import { useRouter } from 'vue-router'

import JoinRoomModal from '@/components/rooms/JoinRoomModal.vue'
import RoomHeader from '@/components/rooms/RoomHeader.vue'
import ThemeToggle from '@/components/ui/ThemeToggle.vue'
import HermesHeader from '@/components/ui/HermesHeader.vue'
import BaseButton from '@/components/ui/BaseButton.vue'
import BaseCard from '@/components/ui/BaseCard.vue'
import StudentQuestionCard from '@/components/ui/StudentQuestionCard.vue'

import { useRoomQuestions } from '@/composables/useRoomQuestions'
import { QUESTION_MAX_LENGTH } from '@/questions/questionRules'
import { getRoomDetails, type RoomDetails } from '@/services/roomService'
import { useRoomLiveSync } from '@/composables/useRoomLiveSync'

const { code } = defineProps<{ code: string }>()
const router = useRouter()
const draft = ref('')
const room = ref<RoomDetails | null>(null)
const roomError = ref('')
const isIdentityOpen = ref(false)
const isChangingIdentity = ref(false)
const detailsController = new AbortController()
let disposed = false
let leaving = false
let identityVersion = 0

const questions = useRoomQuestions(code)
const {
  sortedQuestions,
  isLoading,
  isSubmitting,
  loadError,
  loadStatus,
  actionError,
  actionStatus,
  refreshQuestions,
  submitQuestion,
  toggleVote,
  isVoting,
} = questions

function isCurrentRoom() {
  const route = router.currentRoute.value
  return !disposed && !leaving && route.name === 'student-room' && route.params.code === code
}

async function redirect(name: 'MyRooms' | 'session-ended') {
  if (!isCurrentRoom()) return
  leaving = true
  await router.replace({ name })
}

function handleAccessStatus(status: number | null) {
  switch (status) {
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
  if (!room.value || checkingSession.value || isChangingIdentity.value || loadError.value) return
  if (await submitQuestion(draft.value)) draft.value = ''
}

function handleTextareaKeydown(event: KeyboardEvent) {
  if (event.key !== 'Enter' || event.shiftKey || event.isComposing) return
  event.preventDefault()
  void handleSubmit()
}

async function handleLeaveRoom() {
  await router.push({ name: 'MyRooms', query: { tab: 'joined' } })
}

function handleIdentityChanged(result: { code: string; anonymous: boolean }) {
  if (!isCurrentRoom() || result.code !== code || !room.value) return
  identityVersion++
  room.value.anonymous = result.anonymous
}

async function checkRoom() {
  const version = identityVersion
  let details: RoomDetails
  try {
    details = await getRoomDetails(code, detailsController.signal)
  } catch (error) {
    if (!isCurrentRoom()) return false
    const status = axios.isAxiosError(error) ? error.response?.status ?? null : null
    if (!handleAccessStatus(status)) roomError.value = 'Could not load classroom details.'
    return false
  }

  if (!isCurrentRoom()) return false
  if (details.anonymous === null) {
    await redirect('MyRooms')
    return false
  }
  if (details.status !== 'active') {
    await redirect('session-ended')
    return false
  }

  if (version !== identityVersion && room.value) details.anonymous = room.value.anonymous
  roomError.value = ''
  room.value = details
  return true
}

const { checkingSession, connectionError, syncRoom } = useRoomLiveSync(code, questions, {
  isCurrentRoom,
  checkRoom,
  sessionEnded: () => { void redirect('session-ended') },
})

onBeforeUnmount(() => {
  disposed = true
  detailsController.abort()
})
</script>

<template>
  <div class="student-room min-h-dvh flex flex-col">
    <HermesHeader class="shrink-0">
      <ThemeToggle />
      <BaseButton
        variant="danger"
        class="shrink-0"
        @click="handleLeaveRoom"
      >
        {{ t('Leave room') }}
      </BaseButton>
    </HermesHeader>

    <main class="room-content flex w-full max-w-4xl flex-1 flex-col mx-auto px-4 sm:px-6 py-4 sm:py-5">
      <BaseCard v-if="roomError || connectionError" class="mb-3 flex shrink-0 flex-wrap items-center justify-between gap-2 p-3!">
        <p role="alert" class="text-sm font-medium text-pen">{{ translateMessage(roomError || connectionError) }}</p>
        <BaseButton variant="secondary" :disabled="checkingSession" @click="syncRoom(true)">
          {{ t('Try again') }}
        </BaseButton>
      </BaseCard>
      <p v-else-if="!room" role="status" class="text-sm text-muted">{{ t('Loading classroom...') }}</p>

      <RoomHeader v-if="room" :name="room.name" :code="room.code" inline-actions class="shrink-0">
        <div
          role="group"
          :aria-label="t('Room options')"
          class="inline-flex items-center gap-1 rounded-lg border border-biro bg-biro-soft px-2 py-1"
        >
          <p class="flex flex-col">
            <span class="text-xs font-semibold text-muted">{{ t('Identity') }}</span>
            <span class="inline-grid text-sm font-bold leading-tight text-biro">
              <span aria-hidden="true" class="invisible col-start-1 row-start-1">{{ t('Anonymous') }}</span>
              <span aria-live="polite" class="col-start-1 row-start-1">{{ room.anonymous ? t('Anonymous') : t('Visible') }}</span>
            </span>
          </p>
          <BaseButton
            type="button"
            variant="ghost"
            size="sm"
            class="size-11 shrink-0 p-0! enabled:text-biro! enabled:hover:bg-panel!"
            :title="t('Change identity')"
            :aria-label="room.anonymous ? t('Change identity (currently Anonymous)') : t('Change identity (currently Visible)')"
            :disabled="checkingSession || isSubmitting || isChangingIdentity"
            @click="isIdentityOpen = true"
          >
            <svg
              aria-hidden="true"
              class="size-4"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              stroke-width="2"
              stroke-linecap="round"
              stroke-linejoin="round"
            >
              <path d="m14 6 4 4M4 20l4.5-1 11-11a2.8 2.8 0 0 0-4-4l-11 11z" />
            </svg>
          </BaseButton>
        </div>
      </RoomHeader>

      <section v-if="room" aria-labelledby="questions-heading" class="room-questions flex flex-1 flex-col">
        <div class="flex shrink-0 items-baseline justify-between gap-3 mb-2">
          <h2 id="questions-heading" class="text-lg sm:text-xl font-bold text-ink">
            {{ t('Class questions') }}
          </h2>
          <span class="text-sm text-muted tabular-nums">
            {{ t(sortedQuestions.length === 1 ? '{count} question' : '{count} questions', { count: sortedQuestions.length }) }}
          </span>
        </div>

        <p
          v-if="(checkingSession || isLoading) && sortedQuestions.length === 0"
          role="status"
          class="text-sm text-muted"
        >
          {{ t('Loading questions...') }}
        </p>

        <BaseCard v-if="loadError" class="mb-4">
          <p role="alert" class="text-sm font-medium text-pen mb-3">
            {{ translateMessage(loadError) }}
          </p>
          <BaseButton
            variant="secondary"
            :disabled="isLoading"
            @click="refreshQuestions"
          >
            {{ t('Try again') }}
          </BaseButton>
        </BaseCard>

        <BaseCard
          v-if="
            !checkingSession &&
            !isLoading &&
            !loadError &&
            sortedQuestions.length === 0
          "
          class="py-8 text-center"
        >
          <p class="font-semibold text-ink">
            {{ t('No questions yet') }}
          </p>
          <p class="text-sm text-muted mt-2">
            {{ t('Be the first to ask a question.') }}
          </p>
        </BaseCard>

        <!-- Scroll independente -->
        <TransitionGroup
          v-if="sortedQuestions.length > 0"
          tag="div"
          move-class="transition-transform duration-200 ease-out"
          class="question-list relative max-h-[45dvh] divide-y divide-rule overflow-y-auto rounded-xl border border-rule bg-panel"
          role="region"
          aria-labelledby="questions-heading"
          tabindex="0"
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
            :disabled="checkingSession || Boolean(loadError)"
            :status="question.status"
            :needs-clarification="question.needsClarification"
            @vote="toggleVote(question.id)"
          />
        </TransitionGroup>
      </section>
    </main>

    <!-- Formulário de submissão -->
    <footer
      v-if="room"
      class="shrink-0 border-t border-rule bg-panel"
    >
      <form
        class="max-w-4xl mx-auto px-4 py-3 flex flex-col gap-2 sm:px-6 sm:py-4"
        @submit.prevent="handleSubmit"
      >
        <label
          for="question-text"
          class="text-base sm:text-lg font-bold text-ink"
        >
          {{ t('What\'s on your mind?') }}
        </label>

        <div>
          <textarea
            id="question-text"
            v-model="draft"
            rows="2"
            :maxlength="QUESTION_MAX_LENGTH"
            :placeholder="t('Type your question here...')"
            :disabled="isSubmitting"
            @keydown="handleTextareaKeydown"
            class="block w-full resize-y min-h-18 max-h-[25dvh] rounded-lg border border-rule-strong bg-panel
                   px-3.5 py-3 text-[15px] text-ink placeholder:text-muted
                   transition-colors duration-150
                   focus:outline-none focus:border-biro focus:ring-2 focus:ring-biro/20
                   disabled:opacity-60"
          ></textarea>

          <div class="mt-1 flex items-center justify-between gap-3 text-xs text-muted">
            <span>{{ room.anonymous ? t('Posting anonymously') : t('Posting with your name') }}</span>
            <span class="tabular-nums">{{ draft.length }} / {{ QUESTION_MAX_LENGTH }}</span>
          </div>
        </div>

        <!-- Erros de submissão ou votação -->
        <p
          v-if="actionError"
          role="alert"
          class="rounded-lg bg-pen-soft p-3 text-sm font-medium text-pen"
        >
          {{ translateMessage(actionError) }}
        </p>

        <BaseButton
          type="submit"
          class="w-full sm:w-auto sm:self-end"
          :disabled="checkingSession || isSubmitting || isChangingIdentity || !draft.trim() || Boolean(loadError)"
        >
          {{ isSubmitting ? t('Submitting...') : t('Submit question') }}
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

<style scoped>
@media (min-width: 64rem) and (min-height: 37.5rem) {
  .student-room {
    height: 100dvh;
  }

  .room-content,
  .room-questions {
    min-height: 0;
  }

  .question-list {
    max-height: 100%;
  }
}
</style>
