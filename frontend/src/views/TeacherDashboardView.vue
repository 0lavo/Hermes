<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import EndSessionModal from '@/components/rooms/EndSessionModal.vue'
import BaseButton from '@/components/ui/BaseButton.vue'
import BaseCard from '@/components/ui/BaseCard.vue'
import HermesHeader from '@/components/ui/HermesHeader.vue'
import StudentQuestionCard from '@/components/ui/StudentQuestionCard.vue'
import ThemeToggle from '@/components/ui/ThemeToggle.vue'
import { useRoomQuestions } from '@/composables/useRoomQuestions'
import { endRoom, getMyRooms, type Room } from '@/services/roomService'
import { useRoomActivityStore } from '@/stores/roomActivity'
import {
  joinRoomGroup,
  leaveRoomGroup,
  onRoomRecovery,
  onSessionEnded,
} from '@/services/signalRService'

const { code } = defineProps<{ code: string }>()
const router = useRouter()
const { recordActivity } = useRoomActivityStore()
const room = ref<Room>()
const roomLoading = ref(true)
const roomError = ref('')
const connectionError = ref('')
const endOpen = ref(false)
const ending = ref(false)
const endError = ref('')
const leaving = ref(false)
let disposed = false
let groupRequested = false
let endRecorded = false
let stopSessionEnded: (() => void) | undefined
let stopRoomRecovery: (() => void) | undefined

const {
  sortedQuestions,
  isLoading,
  loadError,
  refreshQuestions,
  resyncQuestions,
} = useRoomQuestions(code)

function isCurrentRoom() {
  const route = router.currentRoute.value
  return !disposed && !leaving.value && route.name === 'teacher-dashboard' &&
    route.params.code === code
}

async function leaveGroup() {
  if (!groupRequested) return

  groupRequested = false
  await leaveRoomGroup(code).catch(() => {
    console.error('Could not leave the classroom group.')
  })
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

async function checkRoom() {
  try {
    const ownedRoom = (await getMyRooms()).find((item) => item.code === code)
    if (!isCurrentRoom()) return false

    if (!ownedRoom) {
      room.value = undefined
      roomError.value = 'This classroom is unavailable in My Rooms.'
      void leaveGroup()
      return false
    }

    const status = ownedRoom.status.toLowerCase()
    if (!['active', 'live'].includes(status)) {
      if (room.value && status === 'ended') {
        await finishSession()
      } else {
        await returnToMyRooms()
      }
      return false
    }

    roomError.value = ''
    room.value = ownedRoom
    return true
  } catch {
    if (isCurrentRoom()) roomError.value = 'Could not verify the classroom. Please try again.'
    return false
  }
}

async function syncRoom(rejoin: boolean) {
  if (rejoin) {
    groupRequested = true
    try {
      await joinRoomGroup(code)
      connectionError.value = ''
    } catch {
      connectionError.value = 'Live updates are unavailable.'
    }
  }

  // Check again after joining to catch an ending that occurred before subscription.
  if (isCurrentRoom() && await checkRoom()) void resyncQuestions()
}

async function loadRoom() {
  roomLoading.value = true
  try {
    if (await checkRoom()) await syncRoom(true)
  } finally {
    roomLoading.value = false
  }
}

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

onMounted(() => {
  stopSessionEnded = onSessionEnded((event) => {
    if (event.code !== code || !groupRequested || !isCurrentRoom()) return

    // SignalR already schedules the group leave when it receives this event.
    groupRequested = false
    void finishSession()
  })
  stopRoomRecovery = onRoomRecovery(async (event) => {
    if (event.code !== code || !isCurrentRoom()) return

    if (event.recovered) {
      connectionError.value = ''
      await syncRoom(false)
    } else if (await checkRoom()) {
      await syncRoom(true)
    }
  })
  void loadRoom()
})

onBeforeUnmount(() => {
  disposed = true
  stopSessionEnded?.()
  stopRoomRecovery?.()
  void leaveGroup()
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
      <section class="mb-6 flex items-start justify-between gap-4">
        <div v-if="room" class="min-w-0">
          <h1 class="break-words text-2xl font-bold tracking-tight sm:text-4xl">{{ room.name }}</h1>
          <p class="mt-3 text-lg font-semibold sm:text-xl">Classroom · {{ room.code }}</p>
        </div>
        <ThemeToggle class="ml-auto shrink-0" />
      </section>

      <p v-if="roomLoading" role="status" class="text-sm text-slate-600 dark:text-slate-300">
        Loading classroom...
      </p>
      <BaseCard v-else-if="roomError">
        <p role="alert" class="mb-3 text-sm text-red-700 dark:text-red-300">{{ roomError }}</p>
        <div class="flex flex-wrap gap-2">
          <BaseButton variant="secondary" @click="loadRoom">Try again</BaseButton>
          <BaseButton variant="secondary" @click="returnToMyRooms">My Rooms</BaseButton>
        </div>
      </BaseCard>

      <section v-else-if="room && !leaving" aria-labelledby="questions-heading">
        <h2 id="questions-heading" class="mb-4 text-lg font-semibold sm:text-xl">
          Class questions
        </h2>
        <BaseCard v-if="connectionError" class="mb-4">
          <p role="status" class="mb-3 text-sm">{{ connectionError }}</p>
          <BaseButton variant="secondary" @click="loadRoom">Reconnect</BaseButton>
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
              :question="question.text"
              :votes="question.votes"
              :status="question.status === 'answered' ? 'ready' : 'live'"
              :status-text="question.status === 'answered' ? 'Answered' : 'Pending'"
            >
              <template v-if="question.status === 'pending'" #actions>
                <BaseButton size="sm" variant="secondary" disabled>
                  Mark as Answered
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
