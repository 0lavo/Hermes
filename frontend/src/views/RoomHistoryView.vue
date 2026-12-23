<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref, watch } from 'vue'
import axios from 'axios'
import { useRouter } from 'vue-router'
import HermesHeader from '@/components/ui/HermesHeader.vue'
import ThemeToggle from '@/components/ui/ThemeToggle.vue'
import BaseButton from '@/components/ui/BaseButton.vue'
import BaseCard from '@/components/ui/BaseCard.vue'
import StudentQuestionCard from '@/components/ui/StudentQuestionCard.vue'
import {
  getRoomHistory,
  getSessionHistory,
  type SessionHistoryDto,
  type SessionSummaryDto,
} from '@/services/roomService'
import {
  connect,
  joinRoomGroup,
  leaveRoomGroup,
  onRoomQuestionsChanged,
  onRoomRecovery,
  onSessionEnded,
} from '@/services/signalRService'
import { useAuthStore } from '@/stores/auth'

const props = defineProps<{ code: string }>()
const router = useRouter()
const auth = useAuthStore()

const sessions = ref<SessionSummaryDto[]>([])
const selectedSessionId = ref<number | null>(null)
const sessionDetail = ref<SessionHistoryDto | null>(null)

const loadingList = ref(false)
const loadingDetail = ref(false)
const errorMessage = ref('')
const accessDenied = ref(false)
const notFound = ref(false)

let disposed = false
let groupJoined = false
const unsubscribe: (() => void)[] = []

function resolveSessionId(item: SessionSummaryDto): number | null {
  const candidate = item.sessionId ?? item.id
  return typeof candidate === 'number' && Number.isFinite(candidate) ? candidate : null
}

function resolveQuestionCount(item: SessionSummaryDto): number | null {
  const candidate = item.questionCount ?? item.questionsCount ?? item.totalQuestions
  return typeof candidate === 'number' && Number.isFinite(candidate) ? candidate : null
}

function handleHttpError(err: unknown, fallback: string) {
  accessDenied.value = false
  notFound.value = false

  if (axios.isAxiosError(err)) {
    const status = err.response?.status
    if (status === 401) {
      auth.logout()
      void router.replace('/login')
      return
    }
    if (status === 403) {
      accessDenied.value = true
      errorMessage.value = 'Não tens permissão para consultar o histórico desta sala.'
      return
    }
    if (status === 404) {
      notFound.value = true
      errorMessage.value = 'Sala ou sessão não encontrada (pode ter sido eliminada).'
      return
    }
  }
  errorMessage.value = fallback
}

async function loadSessions(preserveSelection = false) {
  if (disposed) return
  loadingList.value = true
  errorMessage.value = ''

  try {
    const list = await getRoomHistory(props.code)
    if (disposed) return

    sessions.value = list
    const validIds = list
      .map(resolveSessionId)
      .filter((id): id is number => id !== null)

    if (preserveSelection && selectedSessionId.value !== null && validIds.includes(selectedSessionId.value)) {
      await loadSessionDetail(selectedSessionId.value, true)
      return
    }

    const firstId = validIds[0] ?? null
    selectedSessionId.value = firstId
    if (firstId === null) sessionDetail.value = null
  } catch (err) {
    if (disposed) return
    sessionDetail.value = null
    handleHttpError(err, 'Não foi possível carregar o histórico da sala.')
  } finally {
    if (!disposed) loadingList.value = false
  }
}

async function loadSessionDetail(sessionId: number, silent = false) {
  if (!Number.isFinite(sessionId) || disposed) return

  if (!silent) loadingDetail.value = true
  errorMessage.value = ''

  try {
    const detail = await getSessionHistory(props.code, sessionId)
    if (disposed || selectedSessionId.value !== sessionId) return
    sessionDetail.value = detail
  } catch (err) {
    if (disposed) return
    sessionDetail.value = null
    handleHttpError(err, 'Não foi possível carregar os detalhes da sessão.')
  } finally {
    if (!disposed && !silent) loadingDetail.value = false
  }
}

async function syncHistoryLive() {
  if (disposed) return
  await loadSessions(true)
}

async function setupSignalR() {
  try {
    await connect()
    if (disposed) return
    await joinRoomGroup(props.code)
    if (disposed) return
    groupJoined = true
  } catch {
    // Mantém a vista funcional via API mesmo que o hub não esteja disponível no momento.
  }
}

watch(selectedSessionId, (id) => {
  if (id !== null && Number.isFinite(id)) void loadSessionDetail(id)
  else sessionDetail.value = null
})

onMounted(() => {
  unsubscribe.push(
    onRoomQuestionsChanged(() => {
      void syncHistoryLive()
    }),
    onSessionEnded((event) => {
      if (event.code === props.code) {
        groupJoined = false
        void syncHistoryLive()
      }
    }),
    onRoomRecovery((event) => {
      if (event.code === props.code) {
        void setupSignalR().then(() => syncHistoryLive())
      }
    }),
  )

  void loadSessions()
  void setupSignalR()
})

onBeforeUnmount(() => {
  disposed = true
  for (const stop of unsubscribe) stop()
  if (groupJoined) {
    groupJoined = false
    void leaveRoomGroup(props.code).catch(() => undefined)
  }
})
</script>

<template>
  <div class="min-h-dvh flex flex-col">
    <HermesHeader>
      <ThemeToggle />
      <BaseButton variant="secondary" @click="router.push({ name: 'MyRooms' })">
        My Rooms
      </BaseButton>
    </HermesHeader>

    <main class="mx-auto w-full max-w-5xl flex-1 px-4 py-8 sm:px-6">
      <div class="mb-6 flex flex-wrap items-center justify-between gap-3">
        <div>
          <p class="text-xs font-semibold uppercase tracking-wider text-muted">
            Sala {{ code }}
          </p>
          <h1 class="text-2xl font-bold text-ink sm:text-3xl">Histórico de sessões</h1>
        </div>
      </div>

      <p v-if="loadingList" role="status" class="text-sm text-muted">
        A carregar sessões encerradas...
      </p>

      <BaseCard v-else-if="errorMessage" class="p-6">
        <p role="alert" class="text-sm font-medium text-pen">{{ errorMessage }}</p>
        <div class="mt-4 flex flex-wrap gap-2">
          <BaseButton v-if="!accessDenied && !notFound" variant="secondary" size="sm" @click="loadSessions()">
            Tentar novamente
          </BaseButton>
          <BaseButton variant="primary" size="sm" @click="router.push({ name: 'MyRooms' })">
            Voltar a My Rooms
          </BaseButton>
        </div>
      </BaseCard>

      <BaseCard v-else-if="sessions.length === 0" class="p-8 text-center">
        <p class="font-semibold text-ink">Sem sessões encerradas</p>
        <p class="mt-1 text-sm text-muted">Esta sala ainda não tem histórico registado.</p>
      </BaseCard>

      <div v-else class="grid grid-cols-1 gap-6 lg:grid-cols-[18rem_minmax(0,1fr)]">
        <aside aria-label="Sessões encerradas" class="flex flex-col gap-2">
          <button
            v-for="(s, idx) in sessions"
            :key="resolveSessionId(s) ?? `session-${idx}`"
            type="button"
            :disabled="resolveSessionId(s) === null"
            class="w-full cursor-pointer rounded-lg border px-4 py-3 text-left transition-colors disabled:cursor-not-allowed disabled:opacity-60"
            :class="selectedSessionId === resolveSessionId(s)
              ? 'border-biro bg-biro-soft text-ink'
              : 'border-rule bg-panel text-ink hover:bg-panel-2'"
            @click="selectedSessionId = resolveSessionId(s)"
          >
            <div class="flex items-center justify-between gap-2">
              <span class="text-sm font-semibold">
                Sessão{{ resolveSessionId(s) !== null ? ` #${resolveSessionId(s)}` : '' }}
              </span>
              <span
                v-if="resolveQuestionCount(s) !== null"
                class="rounded-md bg-panel-2 px-2 py-1 text-xs font-semibold text-muted tabular-nums"
              >
                {{ resolveQuestionCount(s) }} dúvidas
              </span>
            </div>
            <p class="mt-1 text-xs text-muted tabular-nums">
              {{ new Date(s.startedAt).toLocaleString('pt-PT') }}
            </p>
          </button>
        </aside>

        <section aria-live="polite" class="flex flex-col gap-3">
          <p v-if="loadingDetail" role="status" class="text-sm text-muted">
            A carregar dúvidas da sessão...
          </p>

          <template v-else-if="sessionDetail">
            <BaseCard v-if="sessionDetail.questions.length === 0" class="p-6 text-center">
              <p class="text-sm text-muted">Esta sessão não teve dúvidas registadas.</p>
            </BaseCard>

            <div
              v-else
              class="divide-y divide-rule overflow-hidden rounded-xl border border-rule bg-panel"
            >
              <StudentQuestionCard
                v-for="q in sessionDetail.questions"
                :key="q.id"
                :author="q.author ?? undefined"
                :anonymous="q.author === null"
                :question="q.text"
                :votes="q.votes"
                :status="q.status"
                :status-text="q.status === 'answered' ? 'Answered' : 'Pending'"
                disabled
              >
                <template #metadata>
                  <span class="text-xs text-muted tabular-nums">
                    {{ new Date(q.createdAt).toLocaleString('pt-PT') }}
                    <template v-if="q.answeredAt">
                      · Answered {{ new Date(q.answeredAt).toLocaleString('pt-PT') }}
                    </template>
                  </span>
                </template>
              </StudentQuestionCard>
            </div>
          </template>
        </section>
      </div>
    </main>
  </div>
</template>