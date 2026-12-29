<script setup lang="ts">
import { locale, t, translateMessage } from '@/i18n'
import { ref, watch } from 'vue'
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

const props = defineProps<{ code: string }>()
const router = useRouter()

const sessions = ref<SessionSummaryDto[]>([])
const selectedSessionId = ref<number | null>(null)
const sessionDetail = ref<SessionHistoryDto | null>(null)

const loadingList = ref(false)
const loadingDetail = ref(false)
const listError = ref<HistoryError | null>(null)
const detailError = ref<HistoryError | null>(null)
const listRetry = ref(0)
const detailRetry = ref(0)

interface HistoryError {
  message: string
  retryable: boolean
}

function historyError(err: unknown, fallback: string): HistoryError {
  const status = axios.isAxiosError(err) ? err.response?.status : undefined
  if (status === 403) {
    return { message: 'Não tens permissão para consultar o histórico desta sala.', retryable: false }
  }
  if (status === 404) {
    return { message: 'Sala ou sessão não encontrada (pode ter sido eliminada).', retryable: false }
  }
  return { message: fallback, retryable: true }
}

watch(
  [() => props.code, listRetry],
  async ([code], _, onCleanup) => {
    const controller = new AbortController()
    onCleanup(() => controller.abort())
    const { signal } = controller

    loadingList.value = true
    listError.value = null
    sessions.value = []
    selectedSessionId.value = null

    try {
      const list = await getRoomHistory(code, signal)
      if (signal.aborted) return
      sessions.value = list
      selectedSessionId.value = list[0]?.id ?? null
    } catch (err) {
      if (!signal.aborted) {
        listError.value = historyError(err, 'Não foi possível carregar o histórico da sala.')
      }
    } finally {
      if (!signal.aborted) loadingList.value = false
    }
  },
  { immediate: true },
)

watch([() => props.code, selectedSessionId, detailRetry], async ([code, id], _, onCleanup) => {
  sessionDetail.value = null
  detailError.value = null
  loadingDetail.value = id !== null
  if (id === null) return

  const controller = new AbortController()
  onCleanup(() => controller.abort())
  const { signal } = controller

  try {
    const detail = await getSessionHistory(code, id, signal)
    if (!signal.aborted) sessionDetail.value = detail
  } catch (err) {
    if (!signal.aborted) {
      detailError.value = historyError(err, 'Não foi possível carregar os detalhes da sessão.')
    }
  } finally {
    if (!signal.aborted) loadingDetail.value = false
  }
})
</script>

<template>
  <div class="min-h-dvh flex flex-col">
    <HermesHeader>
      <ThemeToggle />
      <BaseButton variant="secondary" @click="router.push({ name: 'MyRooms' })">
        {{ t('My Rooms') }}
      </BaseButton>
    </HermesHeader>

    <main class="mx-auto w-full max-w-5xl flex-1 px-4 py-8 sm:px-6">
      <div class="mb-6 flex flex-wrap items-center justify-between gap-3">
        <div>
          <p class="text-xs font-semibold uppercase tracking-wider text-muted">
            {{ t('Sala') }} {{ code }}
          </p>
          <h1 class="text-2xl font-bold text-ink sm:text-3xl">{{ t('Histórico de sessões') }}</h1>
        </div>
      </div>

      <p v-if="loadingList" role="status" class="text-sm text-muted">
        {{ t('A carregar sessões encerradas...') }}
      </p>

      <BaseCard v-else-if="listError" class="p-6">
        <p role="alert" class="text-sm font-medium text-pen">{{ translateMessage(listError.message) }}</p>
        <div class="mt-4 flex flex-wrap gap-2">
          <BaseButton v-if="listError.retryable" variant="secondary" size="sm" @click="listRetry++">
            {{ t('Tentar novamente') }}
          </BaseButton>
          <BaseButton variant="primary" size="sm" @click="router.push({ name: 'MyRooms' })">
            {{ t('Voltar a My Rooms') }}
          </BaseButton>
        </div>
      </BaseCard>

      <BaseCard v-else-if="sessions.length === 0" class="p-8 text-center">
        <p class="font-semibold text-ink">{{ t('Sem sessões encerradas') }}</p>
        <p class="mt-1 text-sm text-muted">{{ t('Esta sala ainda não tem histórico registado.') }}</p>
      </BaseCard>

      <div v-else class="grid grid-cols-1 gap-6 lg:grid-cols-[18rem_minmax(0,1fr)]">
        <aside :aria-label="t('Sessões encerradas')" class="flex flex-col gap-2">
          <button
            v-for="session in sessions"
            :key="session.id"
            type="button"
            class="w-full cursor-pointer rounded-lg border px-4 py-3 text-left transition-colors"
            :class="selectedSessionId === session.id
              ? 'border-biro bg-biro-soft text-ink'
              : 'border-rule bg-panel text-ink hover:bg-panel-2'"
            @click="selectedSessionId = session.id"
          >
            <div class="flex items-center justify-between gap-2">
              <span class="text-sm font-semibold">
                {{ t('Sessão #') }}{{ session.id }}
              </span>
              <span
                class="rounded-md bg-panel-2 px-2 py-1 text-xs font-semibold text-muted tabular-nums"
              >
                {{ t(session.questions === 1 ? '{count} question' : '{count} questions', { count: session.questions }) }}
              </span>
            </div>
            <p class="mt-1 text-xs text-muted tabular-nums">
              {{ t('Início') }} <time :datetime="session.startedAt">{{ new Date(session.startedAt).toLocaleString(locale) }}</time>
            </p>
            <p class="mt-1 text-xs text-muted tabular-nums">
              {{ t('Fim') }} <time :datetime="session.endedAt">{{ new Date(session.endedAt).toLocaleString(locale) }}</time>
            </p>
          </button>
        </aside>

        <section aria-live="polite" class="flex flex-col gap-3">
          <p v-if="loadingDetail" role="status" class="text-sm text-muted">
            {{ t('A carregar dúvidas da sessão...') }}
          </p>

          <BaseCard v-else-if="detailError" class="p-6">
            <p role="alert" class="text-sm font-medium text-pen">{{ translateMessage(detailError.message) }}</p>
            <BaseButton
              v-if="detailError.retryable"
              class="mt-4"
              variant="secondary"
              size="sm"
              @click="detailRetry++"
            >
              {{ t('Tentar novamente') }}
            </BaseButton>
          </BaseCard>

          <template v-else-if="sessionDetail">
            <BaseCard v-if="sessionDetail.questions.length === 0" class="p-6 text-center">
              <p class="text-sm text-muted">{{ t('Esta sessão não teve dúvidas registadas.') }}</p>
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
                :status-text="t(q.status === 'answered' ? 'Answered' : 'Pending')"
                disabled
              >
                <template #metadata>
                  <span class="text-xs text-muted tabular-nums">
                    {{ new Date(q.createdAt).toLocaleString(locale) }}
                    <template v-if="q.answeredAt">
                      {{ t('· Answered') }} {{ new Date(q.answeredAt).toLocaleString(locale) }}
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
