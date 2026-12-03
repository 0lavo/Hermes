<script setup lang="ts">
import { onBeforeUnmount, ref, watch } from 'vue'
import axios from 'axios'
import { useRouter } from 'vue-router'
import RoomHeader from '@/components/rooms/RoomHeader.vue'
import EndSessionModal from '@/components/rooms/EndSessionModal.vue'
import BaseButton from '@/components/ui/BaseButton.vue'
import BaseCard from '@/components/ui/BaseCard.vue'
import HermesHeader from '@/components/ui/HermesHeader.vue'
import StudentQuestionCard from '@/components/ui/StudentQuestionCard.vue'
import ThemeToggle from '@/components/ui/ThemeToggle.vue'
import { useRoomQuestions } from '@/composables/useRoomQuestions'
import { endRoom, getRoomDetails, type RoomDetails } from '@/services/roomService'
import { useRoomActivityStore } from '@/stores/roomActivity'
import { useRoomLiveSync } from '@/composables/useRoomLiveSync'
import { useAuthStore } from '@/stores/auth'

const { code } = defineProps<{ code: string }>()
const router = useRouter()
const { recordActivity } = useRoomActivityStore()
const auth = useAuthStore()
const room = ref<RoomDetails>()
const detailsController = new AbortController()
const roomError = ref('')
const endOpen = ref(false)
const ending = ref(false)
const endError = ref('')
const leaving = ref(false)
let disposed = false
let endRecorded = false

const questions = useRoomQuestions(code)
const {
  sortedQuestions,
  isLoading,
  loadError,
  refreshQuestions,
  loadStatus,
  actionStatus,
  actionError,
  isAnswering,
  markAsAnswered,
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
  await leaveGroup()
  if (!disposed && router.currentRoute.value.name === 'teacher-dashboard' &&
    router.currentRoute.value.params.code === code) {
    await router.replace({ name: 'MyRooms' })
  }
}

async function finishSession() {
  if (!endRecorded) {
    endRecorded = true
    recordActivity(code)
  }
  await returnToMyRooms()
}

function showUnavailableRoom() {
  room.value = undefined
  roomError.value = 'This classroom is unavailable in My Rooms.'
  void leaveGroup()
}

function handleAccessStatus(status: number | null) {
  if (!isCurrentRoom()) return
  if (status === 401) {
    leaving.value = true
    auth.logout()
    void router.replace({ name: 'login' })
  } else if (status === 403 || status === 404) {
    showUnavailableRoom()
  }
}

watch(loadStatus, (status) => {
  if (status === 409 && isCurrentRoom()) void finishSession()
  else handleAccessStatus(status)
})
watch(actionStatus, (status) => {
  if (status === 401 || status === 403) handleAccessStatus(status)
})

async function checkRoom() {
  try {
    const details = await getRoomDetails(code, detailsController.signal)
    if (!isCurrentRoom()) return false

    // Only the owner receives a null anonymous value from the details endpoint.
    if (details.anonymous !== null) {
      showUnavailableRoom()
      return false
    }

    if (details.status !== 'active') {
      if (details.status === 'ended' && room.value) await finishSession()
      else await returnToMyRooms()
      return false
    }

    roomError.value = ''
    room.value = details
    return true
  } catch (error) {
    if (!isCurrentRoom()) return false
    const status = axios.isAxiosError(error) ? error.response?.status ?? null : null
    if (status === 401 || status === 403 || status === 404) handleAccessStatus(status)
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
  sessionEnded: () => { void finishSession() },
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
    await finishSession()
  } catch {
    if (isCurrentRoom()) endError.value = 'Could not end the session. Please try again.'
  } finally {
    ending.value = false
  }
}

onBeforeUnmount(() => {
  disposed = true
  detailsController.abort()
})
</script>

<template>
  <div class="flex min-h-dvh flex-col">
    <HermesHeader>
      <BaseButton
        variant="danger"
        class="shrink-0"
        :disabled="!room || roomLoading || Boolean(roomError) || ending || leaving"
        @click="openEndModal"
      >
        End session
      </BaseButton>
    </HermesHeader>

    <main class="mx-auto w-full max-w-6xl flex-1 px-4 pb-6 pt-4 sm:px-6 sm:pt-8">
      <RoomHeader v-if="room" :name="room.name" :code="room.code">
        <ThemeToggle class="justify-self-end" />
      </RoomHeader>

      <p v-if="roomLoading" role="status" class="text-sm text-slate-600 dark:text-slate-300">
        Loading classroom...
      </p>
      <BaseCard v-else-if="roomError">
        <p role="alert" class="mb-3 text-sm text-red-700 dark:text-red-300">{{ roomError }}</p>
        <div class="flex flex-wrap gap-2">
          <BaseButton variant="secondary" @click="syncRoom(true)">Try again</BaseButton>
          <BaseButton variant="secondary" @click="returnToMyRooms">My Rooms</BaseButton>
        </div>
      </BaseCard>

      <section v-else-if="room && !leaving" aria-labelledby="questions-heading">
        <h2 id="questions-heading" class="mb-4 text-lg font-semibold sm:text-xl">
          Class questions
        </h2>
        <BaseCard v-if="connectionError" class="mb-4">
          <p role="status" class="mb-3 text-sm">{{ connectionError }}</p>
          <BaseButton variant="secondary" @click="syncRoom(true)">Reconnect</BaseButton>
        </BaseCard>
        <p
          v-if="isLoading && !sortedQuestions.length"
          role="status"
          class="text-sm text-slate-600 dark:text-slate-300"
        >
          Loading questions...
        </p>
        <BaseCard v-if="loadError" class="mb-4">
          <p role="alert" class="mb-3 text-sm text-red-700 dark:text-red-300">{{ loadError }}</p>
          <BaseButton variant="secondary" :disabled="isLoading" @click="refreshQuestions">
            Try again
          </BaseButton>
        </BaseCard>
        <BaseCard v-if="!isLoading && !loadError && !sortedQuestions.length" class="text-center">
          <p class="font-semibold">No questions yet</p>
        </BaseCard>
        <p v-if="actionError" role="alert" class="mb-4 text-sm text-red-700 dark:text-red-300">
          {{ actionError }}
        </p>
        <ul
          v-if="sortedQuestions.length"
          aria-labelledby="questions-heading"
          :aria-busy="isLoading"
          tabindex="0"
          class="flex max-h-[60dvh] flex-col gap-3 overflow-y-auto rounded-xl pb-2 pr-2
                 focus-visible:outline-2 focus-visible:outline-indigo-500"
        >
          <li v-for="question in sortedQuestions" :key="question.id">
            <StudentQuestionCard
              read-only
              :author="question.author ?? undefined"
              :anonymous="question.author === null"
              :question="question.text"
              :votes="question.votes"
              :status="question.status === 'answered' ? 'ready' : 'live'"
              :status-text="question.status === 'answered' ? 'Answered' : 'Pending'"
            >
              <template v-if="question.status === 'pending'" #actions>
                <BaseButton
                  size="sm"
                  variant="secondary"
                  :disabled="isAnswering(question.id) || ending || Boolean(loadError)"
                  :aria-busy="isAnswering(question.id)"
                  @click="markAsAnswered(question.id)"
                >
                  {{ isAnswering(question.id) ? 'Marking...' : 'Mark as Answered' }}
                </BaseButton>
              </template>
            </StudentQuestionCard>
          </li>
        </ul>
      </section>
    </main>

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
