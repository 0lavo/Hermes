<script setup lang="ts">
import { t, translateMessage } from '@/i18n'
import { onBeforeUnmount, ref, watch } from 'vue'
import axios from 'axios'
import { useRouter } from 'vue-router'
import RoomHeader from '@/components/rooms/RoomHeader.vue'
import EndSessionModal from '@/components/rooms/EndSessionModal.vue'
import BaseButton from '@/components/ui/BaseButton.vue'
import BaseCard from '@/components/ui/BaseCard.vue'
import BaseModal from '@/components/ui/BaseModal.vue'
import HermesHeader from '@/components/ui/HermesHeader.vue'
import StudentQuestionCard from '@/components/ui/StudentQuestionCard.vue'
import ThemeToggle from '@/components/ui/ThemeToggle.vue'
import { useRoomQuestions } from '@/composables/useRoomQuestions'
import { endRoom, getRoomDetails, type RoomDetails } from '@/services/roomService'
import { useRoomLiveSync } from '@/composables/useRoomLiveSync'

const { code } = defineProps<{ code: string }>()
const router = useRouter()
const room = ref<RoomDetails>()
const detailsController = new AbortController()
const roomError = ref('')
const endOpen = ref(false)
const ending = ref(false)
const endError = ref('')
const leaving = ref(false)
const questionToDelete = ref<{ id: number; text: string } | null>(null)
let disposed = false

const questions = useRoomQuestions(code)
const {
  sortedQuestions,
  isLoading,
  loadError,
  refreshQuestions,
  loadStatus,
  actionStatus,
  actionError,
  deleteError,
  isAnswering,
  markAsAnswered,
  isUpdatingClarification,
  toggleClarification,
  isDeleting,
  removeQuestion,
} = questions

function isCurrentRoom() {
  const route = router.currentRoute.value
  return !disposed && !leaving.value && route.name === 'teacher-dashboard' &&
    route.params.code === code
}

async function returnToMyRooms() {
  if (!isCurrentRoom()) return

  leaving.value = true
  endOpen.value = false
  questionToDelete.value = null
  await leaveGroup()
  if (!disposed && router.currentRoute.value.name === 'teacher-dashboard' &&
    router.currentRoute.value.params.code === code) {
    await router.replace({ name: 'MyRooms' })
  }
}

function showUnavailableRoom() {
  questionToDelete.value = null
  room.value = undefined
  roomError.value = 'This classroom is unavailable in My Rooms.'
  void leaveGroup()
}

function handleAccessStatus(status: number | null) {
  if (!isCurrentRoom()) return
  if (status === 403 || status === 404) {
    showUnavailableRoom()
  }
}

watch(loadStatus, (status) => {
  if (status === 409 && isCurrentRoom()) void returnToMyRooms()
  else handleAccessStatus(status)
})
watch(actionStatus, (status) => {
  if (status === 403) handleAccessStatus(status)
})

async function checkRoom() {
  try {
    const details = await getRoomDetails(code, detailsController.signal)
    if (!isCurrentRoom()) return false

    if (details.anonymous !== null) {
      showUnavailableRoom()
      return false
    }

    if (details.status !== 'active') {
      await returnToMyRooms()
      return false
    }

    roomError.value = ''
    room.value = details
    return true
  } catch (error) {
    if (!isCurrentRoom()) return false
    const status = axios.isAxiosError(error) ? error.response?.status ?? null : null
    if (status === 403 || status === 404) handleAccessStatus(status)
    else roomError.value = 'Could not verify the classroom. Please try again.'
    return false
  }
}

const {
  checkingSession: roomLoading,
  connectionError,
  syncRoom,
  leaveGroup,
} = useRoomLiveSync(code, questions, {
  isCurrentRoom,
  checkRoom,
  sessionEnded: () => { void returnToMyRooms() },
})

function openEndModal() {
  endError.value = ''
  endOpen.value = true
}

async function confirmEndSession() {
  if (!room.value || ending.value || !isCurrentRoom()) return

  ending.value = true
  endError.value = ''
  try {
    await endRoom(code)
    await returnToMyRooms()
  } catch {
    if (isCurrentRoom()) endError.value = 'Could not end the session. Please try again.'
  } finally {
    ending.value = false
  }
}

function requestDeleteQuestion(question: { id: number; text: string }) {
  if (questionToDelete.value || isDeleting(question.id)) return
  deleteError.value = ''
  questionToDelete.value = question
}

function cancelDeleteQuestion() {
  if (questionToDelete.value && isDeleting(questionToDelete.value.id)) return
  questionToDelete.value = null
}

async function confirmDeleteQuestion() {
  if (!isCurrentRoom() || !questionToDelete.value || isDeleting(questionToDelete.value.id)) return
  const targetId = questionToDelete.value.id
  if (await removeQuestion(targetId)) questionToDelete.value = null
}

onBeforeUnmount(() => {
  disposed = true
  detailsController.abort()
})
</script>

<template>
  <div class="flex min-h-dvh flex-col">
    <HermesHeader>
      <ThemeToggle />
      <BaseButton
        variant="secondary"
        class="shrink-0 max-sm:hidden!"
        :disabled="leaving"
        @click="returnToMyRooms"
      >
        {{ t('My Rooms') }}
      </BaseButton>
      <BaseButton
        variant="danger"
        class="shrink-0"
        :disabled="!room || roomLoading || Boolean(roomError) || ending || leaving"
        @click="openEndModal"
      >
        {{ t('End session') }}
      </BaseButton>
    </HermesHeader>

    <main class="mx-auto w-full max-w-6xl flex-1 px-4 pb-8 pt-6 sm:px-6 sm:pt-10">
      <RoomHeader v-if="room" :name="room.name" :code="room.code">
        <template #meta>
          <p class="mt-3 flex flex-wrap items-center gap-x-2.5 gap-y-1 text-[15px] text-muted tabular-nums">
            <span class="inline-flex items-center gap-1.5 font-semibold text-live">
              <span class="h-2 w-2 rounded-full bg-live animate-pulse motion-reduce:animate-none" aria-hidden="true" />
              {{ t('Live') }}
            </span>
            <span aria-hidden="true">·</span>
            <span>{{ t(sortedQuestions.length === 1 ? '{count} question' : '{count} questions', { count: sortedQuestions.length }) }} {{ t('· by votes') }}</span>
          </p>
        </template>
      </RoomHeader>

      <p v-if="roomLoading" role="status" class="text-sm text-muted">
        {{ t('Loading classroom...') }}
      </p>
      <BaseCard v-else-if="roomError">
        <p role="alert" class="mb-3 text-sm font-medium text-pen">{{ translateMessage(roomError) }}</p>
        <div class="flex flex-wrap gap-2">
          <BaseButton variant="secondary" @click="syncRoom(true)">{{ t('Try again') }}</BaseButton>
          <BaseButton variant="secondary" @click="returnToMyRooms">{{ t('My Rooms') }}</BaseButton>
        </div>
      </BaseCard>

      <section v-else-if="room && !leaving" aria-labelledby="questions-heading">
        <h2 id="questions-heading" class="sr-only">{{ t('Class questions') }}</h2>
        <BaseCard v-if="connectionError" class="mb-4">
          <p role="status" class="mb-3 text-sm text-graphite">{{ translateMessage(connectionError) }}</p>
          <BaseButton variant="secondary" @click="syncRoom(true)">{{ t('Reconnect') }}</BaseButton>
        </BaseCard>
        <p
          v-if="isLoading && !sortedQuestions.length"
          role="status"
          class="text-sm text-muted"
        >
          {{ t('Loading questions...') }}
        </p>
        <BaseCard v-if="loadError" class="mb-4">
          <p role="alert" class="mb-3 text-sm font-medium text-pen">{{ translateMessage(loadError) }}</p>
          <BaseButton variant="secondary" :disabled="isLoading" @click="refreshQuestions">
            {{ t('Try again') }}
          </BaseButton>
        </BaseCard>
        <BaseCard v-if="!isLoading && !loadError && !sortedQuestions.length" class="py-12 text-center">
          <p class="text-lg font-semibold text-ink">{{ t('No questions yet') }}</p>
          <p class="mt-2 text-sm text-muted">{{ t('Students join with code') }}</p>
          <p class="mt-1 text-6xl font-extrabold tracking-[0.08em] text-biro tabular-nums sm:text-7xl">{{ room.code }}</p>
          <p class="mx-auto mt-3 max-w-md text-sm text-muted">
            {{ t('Their questions appear here, ranked by votes.') }}
          </p>
        </BaseCard>
        <p v-if="actionError" role="alert" class="mb-4 text-sm font-medium text-pen">
          {{ translateMessage(actionError) }}
        </p>
        <TransitionGroup
          v-if="sortedQuestions.length"
          tag="ul"
          move-class="transition-transform duration-200 ease-out"
          aria-labelledby="questions-heading"
          :aria-busy="isLoading"
          class="divide-y divide-rule rounded-xl border border-rule bg-panel [&>li:first-child>div]:rounded-t-xl [&>li:last-child>div]:rounded-b-xl"
        >
          <li v-for="question in sortedQuestions" :key="question.id">
            <StudentQuestionCard
              read-only
              :author="question.author ?? undefined"
              :anonymous="question.author === null"
              :question="question.text"
              :votes="question.votes"
              :status="question.status"
              :needs-clarification="question.needsClarification"
              :status-text="t('Pending')"
            >
              <template #actions>
                <div class="flex flex-wrap gap-2">
                  <template v-if="question.status === 'pending'">
                    <BaseButton
                      size="sm"
                      variant="secondary"
                      :disabled="isUpdatingClarification(question.id) || isAnswering(question.id) || isDeleting(question.id) || ending || Boolean(loadError)"
                      :aria-busy="isUpdatingClarification(question.id)"
                      @click="toggleClarification(question.id)"
                    >
                      {{ t(question.needsClarification ? 'Clear clarification flag' : 'Flag for clarification') }}
                    </BaseButton>
                    <BaseButton
                      size="sm"
                      variant="secondary"
                      :disabled="isAnswering(question.id) || isUpdatingClarification(question.id) || isDeleting(question.id) || ending || Boolean(loadError)"
                      :aria-busy="isAnswering(question.id)"
                      @click="markAsAnswered(question.id)"
                    >
                      {{ t(isAnswering(question.id) ? 'Marking...' : 'Mark as Answered') }}
                    </BaseButton>
                  </template>
                  <BaseButton
                    size="sm"
                    variant="danger"
                    :disabled="isDeleting(question.id) || isAnswering(question.id) || isUpdatingClarification(question.id) || ending || Boolean(loadError)"
                    :aria-busy="isDeleting(question.id)"
                    @click="requestDeleteQuestion({ id: question.id, text: question.text })"
                  >
                    {{ isDeleting(question.id) ? t('Removing...') : t('Delete question') }}
                  </BaseButton>
                </div>
              </template>
            </StudentQuestionCard>
          </li>
        </TransitionGroup>
      </section>
    </main>

    <BaseModal
      :open="questionToDelete !== null"
      :close-on-backdrop="!questionToDelete || !isDeleting(questionToDelete.id)"
      :close-on-escape="!questionToDelete || !isDeleting(questionToDelete.id)"
      :title="t('Delete question')"
      @close="cancelDeleteQuestion"
    >
      <p class="text-sm text-graphite mb-5">
        {{ t('Are you sure you want to permanently remove this question and its votes? It will not appear in session history.') }}
      </p>
      <p v-if="questionToDelete" class="mb-5 rounded-lg border border-rule bg-panel-2 p-3 text-sm text-ink break-words">
        {{ questionToDelete.text }}
      </p>
      <p v-if="deleteError" role="alert" class="mb-4 rounded-lg bg-pen-soft p-3 text-sm font-medium text-pen">
        {{ translateMessage(deleteError) }}
      </p>
      <div class="flex flex-col-reverse sm:flex-row justify-end gap-2.5">
        <BaseButton
          type="button"
          variant="secondary"
          class="w-full sm:w-auto"
          :disabled="Boolean(questionToDelete && isDeleting(questionToDelete.id))"
          @click="cancelDeleteQuestion"
        >
          {{ t('Cancel') }}
        </BaseButton>
        <BaseButton
          type="button"
          variant="danger"
          class="w-full sm:w-auto"
          :disabled="Boolean(questionToDelete && isDeleting(questionToDelete.id))"
          @click="confirmDeleteQuestion"
        >
          {{ questionToDelete && isDeleting(questionToDelete.id) ? t('Removing...') : t('Delete question') }}
        </BaseButton>
      </div>
    </BaseModal>

    <EndSessionModal
      :open="endOpen"
      :room-name="room?.name"
      :ending="ending"
      :error="endError"
      @close="endOpen = false"
      @confirm="confirmEndSession"
    />
  </div>
</template>
