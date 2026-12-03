import { computed, onScopeDispose, ref } from 'vue'
import axios from 'axios'

import {
  getQuestions,
  createQuestion,
  voteQuestion,
  unvoteQuestion,
  type QuestionItem,
} from '@/services/questionService'

export const QUESTION_MAX_LENGTH = 500

export function useRoomQuestions(code: string) {
  const questions = ref<QuestionItem[]>([])
  const isLoading = ref(false)
  const isSubmitting = ref(false)

  const loadError = ref('')
  const loadStatus = ref<number | null>(null)
  const actionError = ref('')
  const actionStatus = ref<number | null>(null)

  const votingIds = ref(new Set<number>())

  const controller = new AbortController()
  let requestVersion = 0
  let refreshInFlight: Promise<void> | null = null
  let deferredChange = false
  let disposed = false

  // Ordenar por votos e, em caso de empate, por antiguidade.
  const sortedQuestions = computed(() =>
    [...questions.value].sort(
      (a, b) =>
        b.votes - a.votes ||
        Date.parse(a.createdAt) - Date.parse(b.createdAt) ||
        a.id - b.id,
    ),
  )

  const pendingQuestions = computed(() =>
    sortedQuestions.value.filter(
      (question) => question.status === 'pending',
    ),
  )

  const answeredQuestions = computed(() =>
    sortedQuestions.value.filter(
      (question) => question.status === 'answered',
    ),
  )

  // Consultar as dúvidas pendentes e respondidas.
  function refreshQuestions(): Promise<void> {
    if (disposed) return Promise.resolve()
    if (refreshInFlight) return refreshInFlight

    isLoading.value = true
    loadError.value = ''
    loadStatus.value = null

    refreshInFlight = loadQuestions()

    return refreshInFlight
  }

  async function loadQuestions(): Promise<void> {
    try {
      while (!disposed) {
        const version = requestVersion
        const [pending, answered] = await Promise.allSettled([
          getQuestions(code, 'pending', controller.signal),
          getQuestions(code, 'answered', controller.signal),
        ])

        if (disposed) return
        // A resync requested during this read needs a fresh snapshot.
        if (version !== requestVersion) continue

        if (pending.status === 'fulfilled' && answered.status === 'fulfilled') {
          const answeredIds = new Set(answered.value.map((question) => question.id))
          questions.value = [
            ...pending.value.filter((question) => !answeredIds.has(question.id)),
            ...answered.value,
          ]
          return
        }

        const error = pending.status === 'rejected' ? pending.reason
          : answered.status === 'rejected' ? answered.reason : null

        loadStatus.value = axios.isAxiosError(error) ? error.response?.status ?? null : null
        loadError.value = 'Could not load questions.'
        return
      }
    } finally {
      refreshInFlight = null
      if (!disposed) isLoading.value = false
    }
  }

  function resyncQuestions() {
    deferredChange = false
    requestVersion++
    return refreshQuestions()
  }

  function questionsChanged() {
    if (disposed) return
    // A write can broadcast its event before returning the REST response.
    if (!refreshInFlight && (isSubmitting.value || votingIds.value.size > 0)) {
      deferredChange = true
      return
    }

    void resyncQuestions()
  }

  async function handleActionFailure(error: unknown, message: string) {
    if (disposed) return
    const status = axios.isAxiosError(error) ? error.response?.status ?? null : null
    actionStatus.value = status
    actionError.value = message

    if (deferredChange || status === 404 || status === 409) await resyncQuestions()
  }

  // Submeter uma nova dúvida.
  async function submitQuestion(text: string): Promise<boolean> {
    if (disposed || isSubmitting.value) return false

    actionError.value = ''
    actionStatus.value = null

    const normalizedText = text.trim()

    if (!normalizedText) {
      actionError.value = 'Please write a question.'
      return false
    }

    if (normalizedText.length > QUESTION_MAX_LENGTH) {
      actionError.value =
        `Questions cannot exceed ${QUESTION_MAX_LENGTH} characters.`
      return false
    }

    isSubmitting.value = true

    try {
      await createQuestion(code, normalizedText)

      await resyncQuestions()

      return !disposed
    } catch (error) {
      await handleActionFailure(error, 'Could not submit the question. Please try again.')
      return false
    } finally {
      isSubmitting.value = false
      if (deferredChange) questionsChanged()
    }
  }

  // Dar ou retirar o voto de uma dúvida.
  async function toggleVote(id: number): Promise<void> {
    if (disposed || votingIds.value.has(id)) return

    const question = questions.value.find(
      (item) => item.id === id,
    )

    if (!question || question.status !== 'pending') return

    votingIds.value.add(id)
    actionError.value = ''
    actionStatus.value = null

    try {
      if (question.votedByMe) {
        await unvoteQuestion(id)
      } else {
        await voteQuestion(id)
      }
      await resyncQuestions()
    } catch (error) {
      await handleActionFailure(error, 'Could not update your vote. Please try again.')
    } finally {
      votingIds.value.delete(id)
      if (deferredChange) questionsChanged()
    }
  }

  function isVoting(id: number): boolean {
    return votingIds.value.has(id)
  }

  // Impedir atualizações tardias após sair da vista.
  onScopeDispose(() => {
    disposed = true
    controller.abort()
  })

  return {
    sortedQuestions,
    pendingQuestions,
    answeredQuestions,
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
  }
}
