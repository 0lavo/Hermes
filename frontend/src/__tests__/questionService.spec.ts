import { beforeEach, describe, expect, it, vi } from 'vitest'
import { api } from '@/services/api'
import {
  getQuestions,
  createQuestion,
  voteQuestion,
  unvoteQuestion,
  answerQuestion,
  setQuestionClarification,
} from '@/services/questionService'

vi.mock('@/services/api', () => ({
  api: {
    get: vi.fn<typeof api.get>(),
    post: vi.fn<typeof api.post>(),
    delete: vi.fn<typeof api.delete>(),
    patch: vi.fn<typeof api.patch>(),
  },
}))

describe('questionService', () => {
  beforeEach(() => {
    vi.resetAllMocks()
  })

  it('marca a dúvida como respondida', async () => {
    const data = { id: 12, status: 'answered' }
    vi.mocked(api.patch).mockResolvedValueOnce({ data })

    await expect(answerQuestion(12)).resolves.toEqual(data)
    expect(api.patch).toHaveBeenCalledExactlyOnceWith('/questions/12/status', { status: 'answered' })
  })

  it('consulta as dúvidas pendentes da sala', async () => {
    vi.mocked(api.get).mockResolvedValueOnce({ data: [] })

    const result = await getQuestions('482913')

    expect(api.get).toHaveBeenCalledWith(
      '/sessions/482913/questions',
      { params: { status: 'pending' } },
    )

    expect(result).toEqual([])
  })

  it.each([true, false])('envia a sinalização explícita (%s)', async (needsClarification) => {
    const data = { id: 12, needsClarification }
    vi.mocked(api.patch).mockResolvedValueOnce({ data })

    await expect(setQuestionClarification(12, needsClarification)).resolves.toEqual(data)
    expect(api.patch).toHaveBeenCalledExactlyOnceWith('/questions/12/clarification', { needsClarification })
  })

  it('consulta as dúvidas respondidas', async () => {
    vi.mocked(api.get).mockResolvedValueOnce({ data: [] })

    await getQuestions('482913', 'answered')

    expect(api.get).toHaveBeenCalledWith(
      '/sessions/482913/questions',
      { params: { status: 'answered' } },
    )
  })

  it('submete uma dúvida sem espaços desnecessários', async () => {
    const question = {
      id: 1,
      text: 'Como funciona o SignalR?',
      status: 'pending',
      votes: 1,
      author: null,
      createdAt: '2026-12-02T10:00:00Z',
      answeredAt: null,
      needsClarification: false,
    }

    vi.mocked(api.post).mockResolvedValueOnce({ data: question })

    const result = await createQuestion(
      '482913',
      '  Como funciona o SignalR?  ',
    )

    expect(api.post).toHaveBeenCalledWith(
      '/sessions/482913/questions',
      { text: 'Como funciona o SignalR?' },
    )

    expect(result).toEqual(question)
  })

  it('vota numa dúvida', async () => {
    const response = { id: 1, votes: 2 }

    vi.mocked(api.post).mockResolvedValueOnce({ data: response })

    expect(await voteQuestion(1)).toEqual(response)

    expect(api.post).toHaveBeenCalledWith('/questions/1/votes')
  })

  it('retira um voto de uma dúvida', async () => {
    const response = { id: 1, votes: 1, removed: false }

    vi.mocked(api.delete).mockResolvedValueOnce({ data: response })

    expect(await unvoteQuestion(1)).toEqual(response)

    expect(api.delete).toHaveBeenCalledWith('/questions/1/votes')
  })

  it('identifica quando uma dúvida fica sem votos', async () => {
    const response = { id: 1, votes: 0, removed: true }

    vi.mocked(api.delete).mockResolvedValueOnce({ data: response })

    expect(await unvoteQuestion(1)).toEqual(response)
  })

  it('propaga os erros devolvidos pela API', async () => {
    const error = new Error('Session ended')

    vi.mocked(api.get).mockRejectedValueOnce(error)

    await expect(getQuestions('482913')).rejects.toThrow(
      'Session ended',
    )
  })
})
