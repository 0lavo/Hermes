<script setup lang="ts">
import { locale, t, translateMessage } from '@/i18n'
import { computed, onMounted, ref, watch, type Ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import axios from 'axios'
import { useAuthStore } from '@/stores/auth'
import { useStudentRoomNavigation } from '@/composables/useStudentRoomNavigation'
import {
  archiveRoom,
  createRoom,
  deleteRoomPermanently,
  endRoom,
  getJoinedRooms,
  getMyRooms,
  restoreRoom,
  startRoom,
  type JoinedRoom,
  type Room,
} from '@/services/roomService'
import BaseBadge from '@/components/ui/BaseBadge.vue'
import BaseButton from '@/components/ui/BaseButton.vue'
import BaseCard from '@/components/ui/BaseCard.vue'
import BaseInput from '@/components/ui/BaseInput.vue'
import BaseModal from '@/components/ui/BaseModal.vue'
import ThemeToggle from '@/components/ui/ThemeToggle.vue'
import JoinRoomModal from '@/components/rooms/JoinRoomModal.vue'
import EndSessionModal from '@/components/rooms/EndSessionModal.vue'
import HermesHeader from '@/components/ui/HermesHeader.vue'

type DisplayRoomStatus = 'Live' | 'Ready' | 'Archived'
type PendingRoomAction = 'archive' | 'restore' | 'delete'

type RoomExtended = Omit<Room, 'status'> & {
  status: DisplayRoomStatus | string
  description?: string | null
  topic?: string | null
  created_at?: string | null
  startedAt?: string | null
  started_at?: string | null
  updatedAt?: string | null
  updated_at?: string | null
}

const route = useRoute()
const router = useRouter()
const authStore = useAuthStore()
const { enterStudentRoom } = useStudentRoomNavigation()

const rooms = ref<RoomExtended[]>([])
const isLoading = ref(false)
const roomsLoadError = ref('')
const errorMessage = ref('')
const createdRoomCode = ref<string | null>(null)
const copiedKey = ref<string | null>(null)
const pendingRoomActions = ref<Record<string, PendingRoomAction | undefined>>({})

const joinedRooms = ref<JoinedRoom[]>([])
const isLoadingJoinedRooms = ref(false)
const joinedRoomsError = ref('')

const roomTabs = [
  { id: 'my-rooms', label: 'My Rooms' },
  { id: 'joined-rooms', label: 'Joined Rooms' },
  { id: 'archives', label: 'Archives' },
] as const
const selectedTab = ref<(typeof roomTabs)[number]['id']>('my-rooms')

watch(
  () => route.query.tab,
  (tab) => {
    if (tab === 'joined') selectedTab.value = 'joined-rooms'
    else if (tab === 'archives') selectedTab.value = 'archives'
    else selectedTab.value = 'my-rooms'
  },
  { immediate: true },
)

function handleTabKeydown(event: KeyboardEvent) {
  const tabs = (event.currentTarget as HTMLElement).querySelectorAll<HTMLButtonElement>('[role="tab"]')
  const current = roomTabs.findIndex((tab) => tab.id === selectedTab.value)
  let next: number

  switch (event.key) {
    case 'ArrowRight':
      next = (current + 1) % roomTabs.length
      break
    case 'ArrowLeft':
      next = (current - 1 + roomTabs.length) % roomTabs.length
      break
    case 'Home':
      next = 0
      break
    case 'End':
      next = roomTabs.length - 1
      break
    default:
      return
  }

  event.preventDefault()
  selectedTab.value = roomTabs[next]!.id
  tabs[next]?.focus()
}

const roomFilter = ref<'all' | 'Live' | 'Ready'>('all')
const roomPreviewLimit = 3
const showAllRooms = ref(false)

const isJoinOpen = ref(false)
const roomToRejoin = ref<JoinedRoom>()

const isCreateOpen = ref(false)
const roomName = ref('')
const roomSubject = ref('')
const isCreating = ref(false)

const roomToStart = ref<RoomExtended | null>(null)
const isStarting = ref(false)

const roomToEnd = ref<RoomExtended | null>(null)
const isEnding = ref(false)

const roomToArchive = ref<RoomExtended | null>(null)
const roomToDelete = ref<RoomExtended | null>(null)
const archiveError = ref('')
const deleteError = ref('')

const dateFilter = ref<'all' | 'today' | 'week' | 'month'>('all')
const pageSize = 4
const currentPage = ref(1)

function normalizeStatus(rawStatus: unknown): DisplayRoomStatus {
  const value = String(rawStatus ?? '').trim().toLowerCase()

  if (value === 'live' || value === 'active') return 'Live'
  if (value === 'archived' || value === 'inactive') return 'Archived'

  return 'Ready'
}

function getRoomDescription(room: RoomExtended): string {
  return (room.subject || room.description || room.topic || '').trim()
}

function getRoomDateValue(room: RoomExtended): string {
  const fromApi =
    room.archivedAt ||
    room.createdAt ||
    room.created_at ||
    room.startedAt ||
    room.started_at ||
    room.updatedAt ||
    room.updated_at

  if (!fromApi) return ''

  const date = new Date(fromApi)
  return Number.isNaN(date.getTime()) ? '' : fromApi
}

function openDashboard(code: string) {
  return router.push({ name: 'teacher-dashboard', params: { code } })
}

function openHistory(code: string) {
  return router.push({ name: 'room-history', params: { code } })
}

function applyApiRooms(list: RoomExtended[]): RoomExtended[] {
  return list.map((room) => {
    const normalizedApiStatus = normalizeStatus(room.status)
    const dateVal = getRoomDateValue(room)

    return {
      ...room,
      status: normalizedApiStatus,
      createdAt: dateVal,
    }
  })
}

function setPendingAction(code: string, action: PendingRoomAction | undefined) {
  if (action) {
    pendingRoomActions.value = { ...pendingRoomActions.value, [code]: action }
  } else {
    const next = { ...pendingRoomActions.value }
    delete next[code]
    pendingRoomActions.value = next
  }
}

function isRoomBusy(code: string, action?: PendingRoomAction): boolean {
  const current = pendingRoomActions.value[code]
  return action ? current === action : Boolean(current)
}

async function handleApiError(
  err: unknown,
  fallback: string,
  error: Ref<string> = errorMessage,
): Promise<void> {
  if (axios.isAxiosError(err)) {
    const status = err.response?.status
    if (status === 403) {
      error.value = 'You do not have permission to perform this action.'
      return
    }
    if (status === 404) {
      error.value = 'Room not found (it may have been deleted).'
      await loadRooms(false)
      await loadJoinedRooms()
      return
    }
    if (status === 409) {
      error.value =
        (err.response?.data as { message?: string } | undefined)?.message ||
        'Action conflicts with the current room state (e.g., an active session is running).'
      return
    }
  }
  error.value = fallback
}

const firstName = computed(() => {
  const fullName = authStore.user?.name?.trim()
  if (!fullName) return 'User'
  return fullName.split(/\s+/)[0]
})

const allActivePool = computed(() =>
  rooms.value.filter((room) => normalizeStatus(room.status) !== 'Archived'),
)

const activeRooms = computed(() => {
  const filtered = allActivePool.value.filter(
    (room) => roomFilter.value === 'all' || normalizeStatus(room.status) === roomFilter.value,
  )

  return filtered.sort((a, b) => Date.parse(b.lastActivityAt) - Date.parse(a.lastActivityAt))
})

const visibleRooms = computed(() => {
  if (showAllRooms.value) return activeRooms.value

  const preview = activeRooms.value.slice(0, roomPreviewLimit)
  const createdRoom = activeRooms.value.find((room) => room.code === createdRoomCode.value)
  if (createdRoom && !preview.includes(createdRoom)) {
    preview[roomPreviewLimit - 1] = createdRoom
  }
  return preview
})

watch(roomFilter, () => {
  showAllRooms.value = false
})

const archivedRooms = computed(() => {
  const base = rooms.value.filter((room) => normalizeStatus(room.status) === 'Archived')

  if (dateFilter.value === 'all') return base

  const now = Date.now()
  const dayMs = 24 * 60 * 60 * 1000
  const maxAgeMs =
    dateFilter.value === 'today'
      ? dayMs
      : dateFilter.value === 'week'
        ? 7 * dayMs
        : 30 * dayMs

  return base.filter((room) => {
    const timestamp = new Date(getRoomDateValue(room)).getTime()
    if (Number.isNaN(timestamp)) return true
    return now - timestamp <= maxAgeMs
  })
})

const totalPages = computed(() =>
  Math.max(1, Math.ceil(archivedRooms.value.length / pageSize)),
)

const paginatedArchivedRooms = computed(() => {
  const start = (currentPage.value - 1) * pageSize
  return archivedRooms.value.slice(start, start + pageSize)
})

const archiveRangeStart = computed(() => {
  if (archivedRooms.value.length === 0) return 0
  return (currentPage.value - 1) * pageSize + 1
})

const archiveRangeEnd = computed(() =>
  Math.min(currentPage.value * pageSize, archivedRooms.value.length),
)

watch([dateFilter, archivedRooms], () => {
  if (currentPage.value > totalPages.value) {
    currentPage.value = totalPages.value
  }
})

function formatDateTime(raw: string, dateLocale = locale.value): string {
  const date = new Date(raw)
  if (Number.isNaN(date.getTime())) return t('Date unavailable')

  return date.toLocaleString(dateLocale, {
    day: '2-digit',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
  })
}

async function loadRooms(showLoading = true) {
  if (showLoading) isLoading.value = true
  roomsLoadError.value = ''
  const knownRoomCodes = new Set(rooms.value.map(({ code }) => code))

  try {
    const loadedRooms = applyApiRooms(await getMyRooms())
    // A create response can arrive while this request is in flight.
    for (const { code } of loadedRooms) knownRoomCodes.add(code)
    const addedRooms = rooms.value.filter(({ code }) => !knownRoomCodes.has(code))
    rooms.value = [...addedRooms, ...loadedRooms]
  } catch {
    roomsLoadError.value = 'Could not load rooms.'
  } finally {
    isLoading.value = false
  }
}

async function loadJoinedRooms() {
  isLoadingJoinedRooms.value = true
  joinedRoomsError.value = ''

  try {
    const list = await getJoinedRooms()
    const archivedCodes = new Set(
      rooms.value
        .filter((room) => normalizeStatus(room.status) === 'Archived')
        .map((room) => room.code),
    )

    joinedRooms.value = list
      .filter((room) => room.status !== 'archived' && !archivedCodes.has(room.code))
      .sort((a, b) => Date.parse(b.lastJoinedAt) - Date.parse(a.lastJoinedAt))
  } catch {
    joinedRoomsError.value = 'Could not load joined rooms.'
  } finally {
    isLoadingJoinedRooms.value = false
  }
}

function openJoinModal() {
  isJoinOpen.value = true
}

function openRejoinModal(room: JoinedRoom) {
  if (room.status !== 'active') return

  roomToRejoin.value = room
  openJoinModal()
}

function closeJoinModal() {
  isJoinOpen.value = false
  roomToRejoin.value = undefined
}

function openCreateModal() {
  roomName.value = ''
  roomSubject.value = ''
  createdRoomCode.value = null
  isCreateOpen.value = true
}

function closeCreateModal() {
  isCreateOpen.value = false
}

async function handleCreateRoom() {
  if (!roomName.value.trim() || isCreating.value) return

  isCreating.value = true
  errorMessage.value = ''

  try {
    const subjectTrimmed = roomSubject.value.trim() || undefined
    const created = (await createRoom({
      name: roomName.value.trim(),
      subject: subjectTrimmed,
    })) as RoomExtended

    if (subjectTrimmed && !getRoomDescription(created)) {
      created.subject = subjectTrimmed
    }

    created.status = normalizeStatus(created.status)

    rooms.value = [created, ...rooms.value.filter((room) => room.code !== created.code)]
    roomFilter.value = 'all'
    selectedTab.value = 'my-rooms'
    closeCreateModal()
    createdRoomCode.value = created.code
  } catch (err) {
    await handleApiError(err, 'Could not create room.')
  } finally {
    isCreating.value = false
  }
}

function requestStartRoom(room: RoomExtended) {
  roomToStart.value = room
}

function cancelStartRoom() {
  roomToStart.value = null
}

async function confirmStartRoom() {
  if (!roomToStart.value || isStarting.value) return

  const target = roomToStart.value
  const roomCode = target.code
  isStarting.value = true
  errorMessage.value = ''

  try {
    const started = await startRoom(roomCode)
    rooms.value = [
      { ...target, startedAt: undefined, started_at: undefined, ...started, status: 'Live' },
      ...rooms.value.filter((room) => room.code !== roomCode),
    ]
    roomToStart.value = null
    await openDashboard(roomCode)
  } catch (err) {
    await loadRooms()
    await handleApiError(err, 'Could not start room. Please try again.')
  } finally {
    isStarting.value = false
  }
}

function requestEndRoom(room: RoomExtended) {
  errorMessage.value = ''
  roomToEnd.value = room
}

function cancelEndRoom() {
  roomToEnd.value = null
}

async function confirmEndRoom() {
  if (!roomToEnd.value || isEnding.value) return

  const target = roomToEnd.value
  isEnding.value = true
  errorMessage.value = ''

  try {
    await endRoom(target.code)
    target.status = 'Ready'
    roomToEnd.value = null
    await loadRooms(false)
    await loadJoinedRooms()
  } catch (err) {
    await loadRooms()
    await handleApiError(err, 'Could not end room. Please try again.')
  } finally {
    isEnding.value = false
  }
}

function requestArchiveRoom(room: RoomExtended) {
  if (normalizeStatus(room.status) === 'Live' || isRoomBusy(room.code)) return
  errorMessage.value = ''
  archiveError.value = ''
  roomToArchive.value = room
}

function cancelArchiveRoom() {
  if (roomToArchive.value && isRoomBusy(roomToArchive.value.code, 'archive')) return
  roomToArchive.value = null
}

async function confirmArchiveRoom() {
  const target = roomToArchive.value
  if (!target || isRoomBusy(target.code)) return

  setPendingAction(target.code, 'archive')
  archiveError.value = ''

  try {
    const updated = await archiveRoom(target.code)
    rooms.value = rooms.value.map((room) =>
      room.code === target.code
        ? { ...room, ...updated, status: 'Archived' }
        : room,
    )
    joinedRooms.value = joinedRooms.value.filter((room) => room.code !== target.code)
    roomToArchive.value = null
    await loadJoinedRooms()
  } catch (err) {
    await handleApiError(err, 'Could not archive room. Please try again.', archiveError)
  } finally {
    setPendingAction(target.code, undefined)
  }
}

async function handleRestoreRoom(room: RoomExtended) {
  if (isRoomBusy(room.code)) return

  setPendingAction(room.code, 'restore')
  errorMessage.value = ''

  try {
    const restored = await restoreRoom(room.code)
    rooms.value = rooms.value.map((item) =>
      item.code === room.code
        ? { ...item, ...restored, archivedAt: null, status: 'Ready' }
        : item,
    )
    await loadJoinedRooms()
  } catch (err) {
    await handleApiError(err, 'Could not restore room. Please try again.')
  } finally {
    setPendingAction(room.code, undefined)
  }
}

function requestDeletePermanent(room: RoomExtended) {
  if (normalizeStatus(room.status) !== 'Archived' || isRoomBusy(room.code)) return
  errorMessage.value = ''
  deleteError.value = ''
  roomToDelete.value = room
}

function cancelDeletePermanent() {
  if (roomToDelete.value && isRoomBusy(roomToDelete.value.code, 'delete')) return
  roomToDelete.value = null
}

async function confirmDeletePermanent() {
  const target = roomToDelete.value
  if (!target || isRoomBusy(target.code)) return

  setPendingAction(target.code, 'delete')
  deleteError.value = ''

  try {
    await deleteRoomPermanently(target.code)
    rooms.value = rooms.value.filter((room) => room.code !== target.code)
    joinedRooms.value = joinedRooms.value.filter((room) => room.code !== target.code)
    roomToDelete.value = null
    await loadJoinedRooms()
  } catch (err) {
    await handleApiError(err, 'Could not delete room permanently. Please try again.', deleteError)
  } finally {
    setPendingAction(target.code, undefined)
  }
}

function handleExportCsv() {
  if (archivedRooms.value.length === 0) {
    errorMessage.value = 'There are no archived sessions to export.'
    return
  }

  errorMessage.value = ''
  const headers = [
    'Session Name',
    'Subject',
    'Room Code',
    'Date & Time',
    'Status',
  ]
  const rows = archivedRooms.value.map((room) => [
    room.name,
    getRoomDescription(room),
    room.code,
    formatDateTime(getRoomDateValue(room), 'pt-PT'),
    normalizeStatus(room.status),
  ])

  const csvBody = [headers, ...rows]
    .map((row) =>
      row
        .map((cell) => `"${String(cell ?? '').replace(/"/g, '""')}"`)
        .join(';'),
    )
    .join('\r\n')

  const blob = new Blob([`\uFEFF${csvBody}`], {
    type: 'text/csv;charset=utf-8;',
  })
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.setAttribute('download', 'hermes-archives.csv')
  document.body.appendChild(link)
  link.click()
  document.body.removeChild(link)
  URL.revokeObjectURL(url)
}

async function handleCopyCode(room: RoomExtended) {
  const key = room.code
  try {
    await navigator.clipboard.writeText(room.code)
    copiedKey.value = key
    window.setTimeout(() => {
      if (copiedKey.value === key) {
        copiedKey.value = null
      }
    }, 2000)
  } catch {
    errorMessage.value = 'Could not copy room code.'
  }
}

async function handleLogout() {
  authStore.logout()
  await router.replace('/login')
}

onMounted(async () => {
  await loadRooms()
  await loadJoinedRooms()
})
</script>

<template>
  <main class="min-h-screen pb-14 sm:pb-16">
    <HermesHeader>
      <ThemeToggle />

      <BaseButton
        type="button"
        variant="danger"
        @click="handleLogout"
      >
        {{ t('Logout') }}
      </BaseButton>
    </HermesHeader>

    <div class="max-w-6xl mx-auto px-4 sm:px-6 pt-8 sm:pt-12">
      <div
        class="flex flex-col sm:flex-row sm:items-end sm:justify-between gap-4 mb-8 sm:mb-10"
      >
        <h1 class="text-[28px] sm:text-4xl font-bold tracking-tight text-ink">
          {{ t('Hello,') }} {{ firstName }}.
        </h1>

        <div class="flex flex-col sm:flex-row gap-2.5 w-full sm:w-auto">
          <BaseButton
            type="button"
            variant="secondary"
            class="w-full sm:w-auto"
            @click="openJoinModal"
          >
            {{ t('Join a room') }}
          </BaseButton>
          <BaseButton
            type="button"
            variant="primary"
            class="w-full sm:w-auto"
            @click="openCreateModal"
          >
            <svg class="h-4 w-4" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.25" stroke-linecap="round" aria-hidden="true">
              <path d="M12 5v14M5 12h14" />
            </svg>
            {{ t('Create a room') }}
          </BaseButton>
        </div>
      </div>

      <p
        v-if="errorMessage"
        role="alert"
        class="mb-6 rounded-lg bg-pen-soft px-4 py-3 text-sm font-medium text-pen"
      >
        {{ translateMessage(errorMessage) }}
      </p>

      <div role="status">
        <p v-if="createdRoomCode" class="mb-6 rounded-lg bg-live-soft px-4 py-3 text-sm font-medium text-live">
          {{ t('Room created successfully.') }}
        </p>
      </div>

      <div
        role="tablist"
        :aria-label="t('Room lists')"
        class="mb-5 grid grid-cols-3 gap-1 border-b border-rule-strong sm:flex sm:pr-44"
        @keydown="handleTabKeydown"
      >
        <button
          v-for="tab in roomTabs"
          :id="`${tab.id}-tab`"
          :key="tab.id"
          type="button"
          role="tab"
          :aria-controls="`${tab.id}-panel`"
          :aria-selected="selectedTab === tab.id"
          :tabindex="selectedTab === tab.id ? 0 : -1"
          class="-mb-px min-h-11 min-w-0 cursor-pointer rounded-t-lg border-b-2 px-2 py-2 text-sm font-semibold transition-colors duration-150 focus-visible:z-10 focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-biro motion-reduce:transition-none sm:px-5"
          :class="selectedTab === tab.id
            ? 'border-b-biro bg-biro-soft text-biro'
            : 'border-transparent text-muted hover:bg-panel-2 hover:text-ink'"
          @click="selectedTab = tab.id"
        >
          {{ t(tab.label) }}
        </button>
      </div>

      <section
        v-show="selectedTab === 'my-rooms'"
        id="my-rooms-panel"
        role="tabpanel"
        aria-labelledby="my-rooms-tab"
        tabindex="0"
        class="sm:relative"
      >
        <div class="mb-4 flex justify-end sm:absolute sm:right-0 sm:bottom-full sm:mb-5 sm:-translate-y-0.5">
          <select
            id="room-filter"
            name="roomFilter"
            v-model="roomFilter"
            :aria-label="t('Filter rooms')"
            class="w-full sm:w-auto min-h-10 rounded-lg border border-rule-strong bg-panel px-3 py-2 text-sm font-medium text-ink focus:outline-none focus:border-biro focus:ring-2 focus:ring-biro/20"
          >
            <option value="all">{{ t('All rooms ({count})', { count: allActivePool.length }) }}</option>
            <option value="Live">{{ t('Live (Active)') }}</option>
          </select>
        </div>

        <p v-if="isLoading" role="status" class="text-sm text-muted">
          {{ t('Loading rooms...') }}
        </p>

        <BaseCard v-else-if="roomsLoadError" class="mb-4 flex flex-col items-center gap-3 py-10">
          <p role="alert" class="text-sm font-medium text-pen">{{ translateMessage(roomsLoadError) }}</p>
          <BaseButton variant="secondary" size="sm" @click="loadRooms()">{{ t('Try again') }}</BaseButton>
        </BaseCard>

        <BaseCard
          v-if="!isLoading && !roomsLoadError && activeRooms.length === 0"
          class="py-10 text-center"
        >
          <p class="text-sm font-medium text-muted">
            {{ t('No active or ready rooms available.') }}
          </p>
        </BaseCard>

        <div
          v-if="visibleRooms.length > 0"
          class="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-4"
        >
          <BaseCard
            v-for="room in visibleRooms"
            :key="room.code"
            :active="normalizeStatus(room.status) === 'Live'"
            class="flex flex-col justify-between gap-5"
          >
            <div>
              <BaseBadge
                :variant="normalizeStatus(room.status) === 'Live' ? 'live' : 'ready'"
                :dot="true"
              >
                {{ t(normalizeStatus(room.status)) }}
              </BaseBadge>

              <h3 class="mt-3 text-lg font-bold text-ink leading-snug break-words">
                {{ room.name }}
              </h3>
              <p
                v-if="getRoomDescription(room)"
                class="text-sm text-muted mt-1 break-words"
              >
                {{ getRoomDescription(room) }}
              </p>

              <div
                class="mt-4 flex items-end justify-between gap-3 border-t border-rule pt-4"
              >
                <div class="min-w-0">
                  <span class="block text-xs font-semibold text-muted">
                    {{ t('Room code') }}
                  </span>
                  <span
                    class="block truncate text-2xl font-bold tracking-[0.08em] text-biro tabular-nums"
                  >
                    {{ room.code }}
                  </span>
                </div>

                <BaseButton
                  type="button"
                  variant="ghost"
                  size="sm"
                  class="shrink-0"
                  @click="handleCopyCode(room)"
                >
                  {{ copiedKey === room.code ? t('Copied!') : t('Copy') }}
                </BaseButton>
              </div>
            </div>

            <div class="flex flex-col gap-2">
              <BaseButton
                v-if="normalizeStatus(room.status) === 'Live'"
                type="button"
                variant="primary"
                block
                @click="openDashboard(room.code)"
              >
                {{ t('Open live dashboard') }}
              </BaseButton>
              <BaseButton
                v-else
                type="button"
                variant="primary"
                block
                @click="requestStartRoom(room)"
              >
                {{ t('Start') }}
              </BaseButton>

              <div class="flex flex-wrap gap-2">
                <BaseButton
                  v-if="normalizeStatus(room.status) === 'Live'"
                  type="button"
                  variant="warning"
                  size="sm"
                  class="flex-1 whitespace-nowrap"
                  @click="requestEndRoom(room)"
                >
                  {{ t('End room') }}
                </BaseButton>

                <BaseButton
                  type="button"
                  variant="secondary"
                  size="sm"
                  class="flex-1 whitespace-nowrap"
                  @click="openHistory(room.code)"
                >
                  {{ t('View history') }}
                </BaseButton>

                <BaseButton
                  type="button"
                  variant="secondary"
                  size="sm"
                  class="flex-1 whitespace-nowrap"
                  :disabled="normalizeStatus(room.status) === 'Live' || isRoomBusy(room.code)"
                  :title="normalizeStatus(room.status) === 'Live' ? t('End the active session before archiving') : undefined"
                  @click="requestArchiveRoom(room)"
                >
                  {{ isRoomBusy(room.code, 'archive') ? t('Archiving...') : t('Archive') }}
                </BaseButton>
              </div>
            </div>
          </BaseCard>
        </div>

        <div v-if="!isLoading && !roomsLoadError && activeRooms.length > roomPreviewLimit" class="mt-5 flex justify-center">
          <BaseButton
            variant="secondary"
            class="w-full sm:w-auto sm:min-w-48"
            :aria-expanded="showAllRooms"
            @click="showAllRooms = !showAllRooms"
          >
            {{ showAllRooms ? t('Show less') : t('Show all rooms') }}
          </BaseButton>
        </div>
      </section>

      <section
        v-show="selectedTab === 'joined-rooms'"
        id="joined-rooms-panel"
        role="tabpanel"
        aria-labelledby="joined-rooms-tab"
        tabindex="0"
      >
        <p v-if="isLoadingJoinedRooms" role="status" class="text-sm text-muted">
          {{ t('Loading joined rooms...') }}
        </p>

        <BaseCard v-else-if="joinedRoomsError" class="flex flex-col items-center gap-3 py-10">
          <p role="alert" class="text-sm font-medium text-pen">{{ translateMessage(joinedRoomsError) }}</p>
          <BaseButton variant="secondary" size="sm" @click="loadJoinedRooms">{{ t('Try again') }}</BaseButton>
        </BaseCard>

        <BaseCard v-else-if="joinedRooms.length === 0" class="py-10 text-center">
          <p class="text-sm font-medium text-muted">{{ t('You haven’t joined any rooms yet.') }}</p>
        </BaseCard>

        <div v-else class="grid grid-cols-1 gap-4 md:grid-cols-2 lg:grid-cols-3">
          <BaseCard
            v-for="room in joinedRooms"
            :key="room.code"
            :active="room.status === 'active'"
            class="flex flex-col justify-between gap-5"
          >
            <div>
              <BaseBadge :variant="room.status === 'active' ? 'live' : 'ended'" dot>
                {{ room.status === 'active' ? t('Live') : t('Ended') }}
              </BaseBadge>
              <h3 class="mt-3 break-words text-lg font-bold leading-snug text-ink">{{ room.name }}</h3>
              <dl class="mt-3 grid gap-2 text-sm">
                <div>
                  <dt class="text-xs font-semibold text-muted">{{ t('Teacher') }}</dt>
                  <dd class="break-words text-ink">{{ room.ownerName }}</dd>
                </div>
                <div>
                  <dt class="text-xs font-semibold text-muted">{{ t('Last joined') }}</dt>
                  <dd class="text-ink">
                    <time :datetime="room.lastJoinedAt">{{ formatDateTime(room.lastJoinedAt) }}</time>
                  </dd>
                </div>
              </dl>
            </div>
            <BaseButton v-if="room.status === 'active'" block @click="openRejoinModal(room)">
              {{ t('Rejoin room') }}
            </BaseButton>
          </BaseCard>
        </div>
      </section>

      <section
        v-show="selectedTab === 'archives'"
        id="archives-panel"
        role="tabpanel"
        aria-labelledby="archives-tab"
        tabindex="0"
      >
        <div
          class="flex flex-col sm:flex-row sm:items-end sm:justify-between gap-3 sm:gap-4 mb-4"
        >
          <div>
            <p class="text-sm text-muted">
              {{ t('Archived rooms and past session history') }}
            </p>
          </div>

          <div class="flex flex-col sm:flex-row items-stretch sm:items-center gap-2 w-full sm:w-auto">
            <select
              id="archive-date-filter"
              name="dateFilter"
              v-model="dateFilter"
              :aria-label="t('Filter by Date')"
              class="w-full sm:w-auto min-h-10 rounded-lg border border-rule-strong bg-panel px-3 py-2 text-sm font-medium text-ink focus:outline-none focus:border-biro focus:ring-2 focus:ring-biro/20"
            >
              <option value="all">{{ t('Filter by Date') }}</option>
              <option value="today">{{ t('Last 24 hours') }}</option>
              <option value="week">{{ t('Last 7 days') }}</option>
              <option value="month">{{ t('Last 30 days') }}</option>
            </select>

            <BaseButton
              type="button"
              variant="secondary"
              class="w-full sm:w-auto"
              :disabled="isLoading || Boolean(roomsLoadError) || archivedRooms.length === 0"
              @click="handleExportCsv"
            >
              {{ t('Export All (.CSV)') }}
            </BaseButton>
          </div>
        </div>

        <BaseCard v-if="isLoading" class="py-10 text-center">
          <p role="status" class="text-sm text-muted">{{ t('Loading archived rooms...') }}</p>
        </BaseCard>
        <BaseCard v-else-if="roomsLoadError" class="flex flex-col items-center gap-3 py-10">
          <p role="alert" class="text-sm font-medium text-pen">{{ translateMessage(roomsLoadError) }}</p>
          <BaseButton variant="secondary" size="sm" @click="loadRooms()">{{ t('Try again') }}</BaseButton>
        </BaseCard>

        <div v-else class="overflow-hidden rounded-xl border border-rule bg-panel">
          <div class="divide-y divide-rule md:hidden">
            <div
              v-if="archivedRooms.length === 0"
              class="px-4 py-8 text-center text-sm text-muted"
            >
              {{ t('No archived rooms yet.') }}
            </div>

            <div
              v-for="room in paginatedArchivedRooms"
              :key="`mobile-${room.code}`"
              class="p-4 flex flex-col gap-3"
            >
              <div class="flex items-start justify-between gap-2">
                <div class="min-w-0">
                  <p class="font-semibold text-sm text-ink break-words">
                    {{ room.name }}
                  </p>
                  <p
                    v-if="getRoomDescription(room)"
                    class="text-xs text-muted mt-0.5 break-words"
                  >
                    {{ getRoomDescription(room) }}
                  </p>
                </div>
                <BaseBadge variant="ended" class="shrink-0">
                  {{ t(normalizeStatus(room.status)) }}
                </BaseBadge>
              </div>

              <div class="flex flex-wrap items-center justify-between gap-2 text-xs text-muted">
                <span class="font-bold tracking-[0.06em] text-biro tabular-nums">{{ room.code }}</span>
                <span class="tabular-nums">{{ formatDateTime(getRoomDateValue(room)) }}</span>
              </div>

              <div class="grid grid-cols-3 gap-2 pt-1">
                <BaseButton
                  type="button"
                  variant="secondary"
                  size="sm"
                  block
                  @click="openHistory(room.code)"
                >
                  {{ t('View history') }}
                </BaseButton>
                <BaseButton
                  type="button"
                  variant="secondary"
                  size="sm"
                  block
                  :disabled="isRoomBusy(room.code)"
                  @click="handleRestoreRoom(room)"
                >
                  {{ isRoomBusy(room.code, 'restore') ? t('Restoring...') : t('Restore') }}
                </BaseButton>
                <BaseButton
                  type="button"
                  variant="danger"
                  size="sm"
                  block
                  :disabled="isRoomBusy(room.code)"
                  @click="requestDeletePermanent(room)"
                >
                  {{ t('Delete') }}
                </BaseButton>
              </div>
            </div>
          </div>

          <div class="hidden md:block overflow-x-auto">
            <table class="w-full text-left text-sm">
              <thead
                class="border-b border-rule bg-panel-2 text-xs font-semibold tracking-wide text-muted"
              >
                <tr>
                  <th class="px-5 py-3">{{ t('SESSION NAME') }}</th>
                  <th class="px-5 py-3">{{ t('ROOM CODE') }}</th>
                  <th class="px-5 py-3">{{ t('DATE & TIME') }}</th>
                  <th class="px-5 py-3">{{ t('STATUS') }}</th>
                  <th class="px-5 py-3 text-right">{{ t('ACTIONS') }}</th>
                </tr>
              </thead>

              <tbody class="divide-y divide-rule">
                <tr v-if="archivedRooms.length === 0">
                  <td
                    colspan="5"
                    class="px-5 py-10 text-center text-sm text-muted"
                  >
                    {{ t('No archived rooms yet.') }}
                  </td>
                </tr>

                <tr
                  v-for="room in paginatedArchivedRooms"
                  :key="`desktop-${room.code}`"
                  class="transition-colors duration-150 hover:bg-panel-2"
                >
                  <td class="px-5 py-3">
                    <p class="font-semibold text-ink">
                      {{ room.name }}
                    </p>
                    <p
                      v-if="getRoomDescription(room)"
                      class="text-xs text-muted"
                    >
                      {{ getRoomDescription(room) }}
                    </p>
                  </td>

                  <td class="px-5 py-3 font-bold tracking-[0.06em] text-biro tabular-nums">
                    {{ room.code }}
                  </td>

                  <td class="px-5 py-3 text-muted whitespace-nowrap tabular-nums">
                    {{ formatDateTime(getRoomDateValue(room)) }}
                  </td>

                  <td class="px-5 py-3">
                    <BaseBadge variant="ended">
                      {{ t(normalizeStatus(room.status)) }}
                    </BaseBadge>
                  </td>

                  <td class="px-5 py-3">
                    <div class="flex items-center justify-end gap-2 flex-wrap">
                      <BaseButton
                        type="button"
                        variant="secondary"
                        size="sm"
                        @click="openHistory(room.code)"
                      >
                        {{ t('View history') }}
                      </BaseButton>

                      <BaseButton
                        type="button"
                        variant="secondary"
                        size="sm"
                        :disabled="isRoomBusy(room.code)"
                        @click="handleRestoreRoom(room)"
                      >
                        {{ isRoomBusy(room.code, 'restore') ? t('Restoring...') : t('Restore') }}
                      </BaseButton>

                      <BaseButton
                        type="button"
                        variant="danger"
                        size="sm"
                        :disabled="isRoomBusy(room.code)"
                        @click="requestDeletePermanent(room)"
                      >
                        {{ t('Delete permanently') }}
                      </BaseButton>
                    </div>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>

          <div
            class="px-4 sm:px-5 py-3 border-t border-rule flex flex-col sm:flex-row sm:items-center sm:justify-between gap-3 text-sm text-muted"
          >
            <span class="tabular-nums">
              {{ t('Showing {start}–{end} of {total} past sessions', { start: archiveRangeStart, end: archiveRangeEnd, total: archivedRooms.length }) }}
            </span>

            <div class="flex items-center gap-2">
              <BaseButton
                type="button"
                variant="secondary"
                size="sm"
                :disabled="currentPage <= 1"
                @click="currentPage = Math.max(1, currentPage - 1)"
              >
                {{ t('Previous') }}
              </BaseButton>
              <BaseButton
                type="button"
                variant="secondary"
                size="sm"
                :disabled="currentPage >= totalPages"
                @click="currentPage = Math.min(totalPages, currentPage + 1)"
              >
                {{ t('Next') }}
              </BaseButton>
            </div>
          </div>
        </div>
      </section>
    </div>

    <JoinRoomModal
      :open="isJoinOpen"
      :rejoin-room="roomToRejoin"
      @close="closeJoinModal"
      @joined="enterStudentRoom"
      @session-unavailable="loadJoinedRooms"
    />

    <BaseModal
      :open="isCreateOpen"
      :title="t('Create a new room')"
      @close="closeCreateModal"
    >
      <form class="flex flex-col gap-4" @submit.prevent="handleCreateRoom">
        <BaseInput
          v-model="roomName"
          type="text"
          :label="t('Room name')"
          :placeholder="t('e.g. Introduction to Biology')"
          required
        />
        <BaseInput
          v-model="roomSubject"
          type="text"
          :label="t('Subject / Description (optional)')"
          :placeholder="t('e.g. BIO 101 · Cell biology')"
        />

        <div class="flex flex-col-reverse sm:flex-row justify-end gap-2.5 pt-2">
          <BaseButton
            type="button"
            variant="secondary"
            class="w-full sm:w-auto"
            @click="closeCreateModal"
          >
            {{ t('Cancel') }}
          </BaseButton>
          <BaseButton
            type="submit"
            variant="primary"
            class="w-full sm:w-auto"
            :disabled="isCreating"
          >
            {{ isCreating ? t('Creating...') : t('Create room') }}
          </BaseButton>
        </div>
      </form>
    </BaseModal>

    <BaseModal
      :open="roomToStart !== null"
      :title="t('Start room')"
      @close="cancelStartRoom"
    >
      <p class="text-sm text-graphite mb-5">
        {{ t('Are you sure you want to start') }}
        <strong class="text-ink">{{ roomToStart?.name }}</strong> {{ t('and open the live dashboard?') }}
      </p>

      <div class="flex flex-col-reverse sm:flex-row justify-end gap-2.5">
        <BaseButton
          type="button"
          variant="secondary"
          class="w-full sm:w-auto"
          @click="cancelStartRoom"
        >
          {{ t('Cancel') }}
        </BaseButton>
        <BaseButton
          type="button"
          variant="primary"
          class="w-full sm:w-auto"
          :disabled="isStarting"
          @click="confirmStartRoom"
        >
          {{ isStarting ? t('Starting...') : t('Start room') }}
        </BaseButton>
      </div>
    </BaseModal>

    <BaseModal
      :open="roomToArchive !== null"
      :close-on-backdrop="!roomToArchive || !isRoomBusy(roomToArchive.code, 'archive')"
      :close-on-escape="!roomToArchive || !isRoomBusy(roomToArchive.code, 'archive')"
      :title="t('Archive room')"
      @close="cancelArchiveRoom"
    >
      <p class="text-sm text-graphite mb-5">
        {{ t('Are you sure you want to archive') }}
        <strong class="text-ink">{{ roomToArchive?.name }}</strong>{{ t('? It will be moved to Archives without losing its data.') }}
      </p>

      <p v-if="archiveError" role="alert" class="mb-5 text-sm font-medium text-pen">
        {{ translateMessage(archiveError) }}
      </p>

      <div class="flex flex-col-reverse sm:flex-row justify-end gap-2.5">
        <BaseButton
          type="button"
          variant="secondary"
          class="w-full sm:w-auto"
          :disabled="Boolean(roomToArchive && isRoomBusy(roomToArchive.code, 'archive'))"
          @click="cancelArchiveRoom"
        >
          {{ t('Cancel') }}
        </BaseButton>
        <BaseButton
          type="button"
          variant="primary"
          class="w-full sm:w-auto"
          :disabled="Boolean(roomToArchive && isRoomBusy(roomToArchive.code, 'archive'))"
          @click="confirmArchiveRoom"
        >
          {{ roomToArchive && isRoomBusy(roomToArchive.code, 'archive') ? t('Archiving...') : t('Archive') }}
        </BaseButton>
      </div>
    </BaseModal>

    <BaseModal
      :open="roomToDelete !== null"
      :close-on-backdrop="!roomToDelete || !isRoomBusy(roomToDelete.code, 'delete')"
      :close-on-escape="!roomToDelete || !isRoomBusy(roomToDelete.code, 'delete')"
      :title="t('Delete permanently')"
      @close="cancelDeletePermanent"
    >
      <p class="text-sm text-graphite mb-5">
        {{ t('This action cannot be undone. Are you sure you want to permanently delete') }}
        <strong class="text-ink">{{ roomToDelete?.name }}</strong> {{ t('and all its history?') }}
      </p>

      <p v-if="deleteError" role="alert" class="mb-5 text-sm font-medium text-pen">
        {{ translateMessage(deleteError) }}
      </p>

      <div class="flex flex-col-reverse sm:flex-row justify-end gap-2.5">
        <BaseButton
          type="button"
          variant="secondary"
          class="w-full sm:w-auto"
          :disabled="Boolean(roomToDelete && isRoomBusy(roomToDelete.code, 'delete'))"
          @click="cancelDeletePermanent"
        >
          {{ t('Cancel') }}
        </BaseButton>
        <BaseButton
          type="button"
          variant="danger"
          class="w-full sm:w-auto"
          :disabled="Boolean(roomToDelete && isRoomBusy(roomToDelete.code, 'delete'))"
          @click="confirmDeletePermanent"
        >
          {{ roomToDelete && isRoomBusy(roomToDelete.code, 'delete') ? t('Deleting...') : t('Delete permanently') }}
        </BaseButton>
      </div>
    </BaseModal>

    <EndSessionModal
      :open="roomToEnd !== null"
      :title="t('End room')"
      :room-name="roomToEnd?.name"
      :ending="isEnding"
      :danger="false"
      :error="errorMessage"
      @close="cancelEndRoom"
      @confirm="confirmEndRoom"
    />
  </main>
</template>
