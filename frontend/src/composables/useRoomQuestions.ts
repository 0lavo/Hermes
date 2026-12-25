import { computed, onScopeDispose, ref } from 'vue'
import axios from 'axios'
import { compareQuestions, QUESTION_MAX_LENGTH } from '@/questions/questionRules'
import { getRateLimitInfo } from '@/services/api'

import {
  getQuestions,
  createQuestion,
  voteQuestion,
  unvoteQuestion,
  answerQuestion,
  setQuestionClarification,
  deleteQuestion,
  type QuestionItem,
} from '@/services/questionService'

export function useRoomQuestions(code: string) {
  const questions = ref<QuestionItem[]>([])
  const isLoading = ref(false)
  const isSubmitting = ref(false)

  const loadError = ref('')
  const loadStatus = ref<number | null>(null)
  const actionError = ref('')
  const actionStatus = ref<number | null>(null)
  const deleteError = ref('')

  const votingIds = ref(new Set<number>())
  const answeringIds = ref(new Set<number>())
  const clarificationIds = ref(new Set<number>())
  const deletingIds = ref(new Set<number>())

  const controller = new AbortController()
  let requestVersion = 0
  let refreshInFlight: Promise<void> | null = null
  let deferredChange = false
  let disposed = false

  const sortedQuestions = computed(() => [...questions.value].sort(compareQuestions))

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

        const status = axios.isAxiosError(error) ? error.response?.status ?? null : null
        const rateLimit = getRateLimitInfo(error)

        loadStatus.value = status
        loadError.value = rateLimit?.userMessage ?? 'Could not load questions.'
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
    if (
      !refreshInFlight &&
      (isSubmitting.value ||
        votingIds.value.size ||
        answeringIds.value.size ||
        clarificationIds.value.size ||
        deletingIds.value.size)
    ) {
      deferredChange = true
      return
    }

    void resyncQuestions()
  }

  async function handleActionFailure(
    error: unknown,
    message: string | ((status: number | null) => string),
    errorTarget = actionError,
  ) {
    if (disposed) return
    const status = axios.isAxiosError(error) ? error.response?.status ?? null : null
    const rateLimit = getRateLimitInfo(error)

    actionStatus.value = status
    errorTarget.value = rateLimit?.userMessage
      ? rateLimit.userMessage
      : typeof message === 'string'
        ? message
        : message(status)

    if (deferredChange || status === 404 || status === 409) await resyncQuestions()
  }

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

  function isAnswering(id: number): boolean {
    return answeringIds.value.has(id)
  }

  function isUpdatingClarification(id: number): boolean {
    return clarificationIds.value.has(id)
  }

  function isDeleting(id: number): boolean {
    return deletingIds.value.has(id)
  }

  async function toggleClarification(id: number): Promise<void> {
    if (disposed || isUpdatingClarification(id) || isAnswering(id) || isDeleting(id)) return

    const question = questions.value.find((item) => item.id === id && item.status === 'pending')
    if (!question) return

    clarificationIds.value.add(id)
    actionError.value = ''
    actionStatus.value = null

    try {
      const { needsClarification } = await setQuestionClarification(id, !question.needsClarification)
      if (disposed) return

      questions.value = questions.value.map((item) =>
        item.id === id && item.status === 'pending' ? { ...item, needsClarification } : item,
      )
      await resyncQuestions()
    } catch (error) {
      await handleActionFailure(error, 'Could not update the clarification flag. Please try again.')
    } finally {
      clarificationIds.value.delete(id)
      if (deferredChange) questionsChanged()
    }
  }

  async function markAsAnswered(id: number): Promise<void> {
    if (disposed || isAnswering(id) || isUpdatingClarification(id) || isDeleting(id)) return
    if (!questions.value.some((question) => question.id === id && question.status === 'pending')) return

    answeringIds.value.add(id)
    actionError.value = ''
    actionStatus.value = null

    try {
      const { status } = await answerQuestion(id)
      if (disposed) return

      questions.value = questions.value.map((question) =>
        question.id === id ? { ...question, status, needsClarification: false } : question,
      )
      await resyncQuestions()
    } catch (error) {
      await handleActionFailure(error, (status) => {
        if (status === 404 || status === 409) return 'This question is no longer available to answer.'
        if (status === 403) return 'You do not have permission to mark this question as answered.'
        return 'Could not mark the question as answered. Please try again.'
      })
    } finally {
      answeringIds.value.delete(id)
      if (deferredChange) questionsChanged()
    }
  }

  async function removeQuestion(id: number): Promise<boolean> {
    if (disposed || isDeleting(id)) return false

    deletingIds.value.add(id)
    actionError.value = ''
    actionStatus.value = null
    deleteError.value = ''

    try {
      await deleteQuestion(id)
      if (disposed) return false

      questions.value = questions.value.filter((question) => question.id !== id)
      await resyncQuestions()
      return !disposed
    } catch (error) {
      await handleActionFailure(error, (status) => {
        if (status === 403) return 'Only the room owner can remove questions.'
        if (status === 404) return 'Question not found.'
        if (status === 409) {
          return 'Could not remove the question due to a conflict. If the session is still active, please try again.'
        }
        return 'Could not remove the question. Please try again.'
      }, deleteError)
      return false
    } finally {
      deletingIds.value.delete(id)
      if (deferredChange) questionsChanged()
    }
  }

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
    deleteError,
    refreshQuestions,
    resyncQuestions,
    questionsChanged,
    submitQuestion,
    toggleVote,
    isVoting,
    isAnswering,
    markAsAnswered,
    isUpdatingClarification,
    toggleClarification,
    isDeleting,
    removeQuestion,
  }
}
