import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { effectScope } from 'vue'
import { useRoomQuestions } from '@/composables/useRoomQuestions'
import { QUESTION_MAX_LENGTH } from '@/questions/questionRules'
import { createQuestion, getQuestions, voteQuestion, unvoteQuestion, type QuestionItem } from '@/services/questionService'

vi.mock('@/services/questionService', () => ({
  createQuestion: vi.fn<typeof createQuestion>(),
  getQuestions: vi.fn<typeof getQuestions>(),
  voteQuestion: vi.fn<typeof voteQuestion>(),
  unvoteQuestion: vi.fn<typeof unvoteQuestion>(),
}))

const code = '482913'
const previousQuestion: QuestionItem = {
  id: 1, text: 'Previous question', status: 'pending', votes: 0,
  author: null, createdAt: '2026-01-01', answeredAt: null, votedByMe: false, needsClarification: false,
}

function delayRead() {
  let complete!: (questions: QuestionItem[]) => void
  const response = new Promise<QuestionItem[]>((resolve) => { complete = resolve })
  vi.mocked(getQuestions).mockReturnValueOnce(response)
  return complete
}

describe('useRoomQuestions', () => {
  let scope: ReturnType<typeof effectScope>
  let state: ReturnType<typeof useRoomQuestions>

  beforeEach(() => {
    vi.resetAllMocks()
    vi.mocked(getQuestions).mockResolvedValue([])
    scope = effectScope()
    state = scope.run(() => useRoomQuestions(code))!
  })

  afterEach(() => scope.stop())

  it('orders pending first, then orders both states by votes and oldest first', async () => {
    const older = '2026-01-01'
    const newer = '2026-01-02'
    vi.mocked(getQuestions).mockImplementation(async (_, status) => {
      const entries = status === 'answered'
        ? [{ id: 4, votes: 10, createdAt: newer }, { id: 5, votes: 10, createdAt: older }, { id: 6, votes: 11, createdAt: newer }]
        : [{ id: 1, votes: 2, createdAt: newer }, { id: 2, votes: 2, createdAt: older }, { id: 3, votes: 3, createdAt: newer }]
      return entries.map((entry) => ({ ...previousQuestion, ...entry, status: status ?? 'pending' }))
    })

    await state.refreshQuestions()

    expect(state.sortedQuestions.value.map(({ id }) => id)).toEqual([3, 2, 1, 6, 5, 4])
  })

  it('shares a pending read and discards it when a resync is requested', async () => {
    const complete = delayRead()
    const first = state.refreshQuestions()
    expect(state.refreshQuestions()).toBe(first)
    expect(getQuestions).toHaveBeenCalledTimes(2)
    state.questionsChanged()
    state.questionsChanged()
    complete([previousQuestion])
    await first

    expect(getQuestions).toHaveBeenCalledTimes(4)
    expect(state.sortedQuestions.value).toEqual([])
  })

  it('cancels the read and ignores late responses when the scope closes', async () => {
    const complete = delayRead()
    const refresh = state.refreshQuestions()
    const signal = vi.mocked(getQuestions).mock.calls[0]?.[2]
    scope.stop()
    expect(signal?.aborted).toBe(true)
    complete([previousQuestion])
    await refresh
    expect(state.sortedQuestions.value).toEqual([])
  })

  it('votes and removes votes once per question, leaving answered questions unchanged', async () => {
    const answered: QuestionItem = { ...previousQuestion, id: 2, status: 'answered' }
    let pending = [previousQuestion]
    vi.mocked(getQuestions).mockImplementation(async (_, status) =>
      status === 'answered' ? [answered] : pending,
    )
    vi.mocked(voteQuestion).mockImplementation(async (id) => {
      pending = [{ ...previousQuestion, votes: 1, votedByMe: true }]
      return { id, votes: 1 }
    })
    vi.mocked(unvoteQuestion).mockImplementation(async (id) => {
      pending = []
      return { id, votes: 0, removed: true }
    })

    await state.refreshQuestions()
    await state.toggleVote(answered.id)
    expect(voteQuestion).not.toHaveBeenCalled()
    const voting = state.toggleVote(previousQuestion.id)
    expect(state.isVoting(previousQuestion.id)).toBe(true)
    await state.toggleVote(previousQuestion.id)
    await voting

    expect(voteQuestion).toHaveBeenCalledExactlyOnceWith(previousQuestion.id)
    expect(state.pendingQuestions.value).toEqual(pending)
    expect(state.answeredQuestions.value).toEqual([answered])
    await state.toggleVote(previousQuestion.id)
    expect(unvoteQuestion).toHaveBeenCalledExactlyOnceWith(previousQuestion.id)
    expect(state.isVoting(previousQuestion.id)).toBe(false)
    expect(state.pendingQuestions.value).toEqual([])
  })

  it('coalesces a question event broadcast before the local write returns', async () => {
    vi.mocked(createQuestion).mockImplementationOnce(async () => {
      state.questionsChanged()
      expect(getQuestions).not.toHaveBeenCalled()
      return previousQuestion
    })

    expect(await state.submitQuestion('A new question')).toBe(true)
    expect(getQuestions).toHaveBeenCalledTimes(2)
  })

  it('preserves the REST status when a read fails', async () => {
    vi.mocked(getQuestions).mockRejectedValueOnce({ isAxiosError: true, response: { status: 409 } })
    await state.refreshQuestions()
    expect(state.loadStatus.value).toBe(409)
    expect(state.loadError.value).toBe('Could not load questions.')

    await state.refreshQuestions()
    expect(state.loadStatus.value).toBeNull()
    expect(state.loadError.value).toBe('')
  })

  it('validates trimmed text and submits up to the shared limit', async () => {
    vi.mocked(createQuestion).mockResolvedValue(previousQuestion)
    const valid = 'a'.repeat(QUESTION_MAX_LENGTH)
    expect(await state.submitQuestion('  ')).toBe(false)
    expect(await state.submitQuestion(valid + 'a')).toBe(false)
    expect(createQuestion).not.toHaveBeenCalled()
    expect(await state.submitQuestion(` ${valid} `)).toBe(true)
    expect(createQuestion).toHaveBeenCalledExactlyOnceWith(code, valid)
    expect(getQuestions).toHaveBeenCalledTimes(2)
  })
})
