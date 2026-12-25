import { api } from './api'

export type QuestionStatus = 'pending' | 'answered'

export interface Question {
  id: number
  text: string
  status: QuestionStatus
  votes: number
  author: string | null
  createdAt: string
  answeredAt: string | null
  needsClarification: boolean
}

export interface QuestionItem extends Question {
  votedByMe: boolean
}

export interface VoteResponse {
  id: number
  votes: number
}

export interface UnvoteResponse extends VoteResponse {
  removed: boolean
}

export interface AnswerQuestionResponse {
  id: number
  status: 'answered'
}

interface QuestionClarificationResponse {
  id: number
  needsClarification: boolean
}

export async function setQuestionClarification(
  id: number,
  needsClarification: boolean,
): Promise<QuestionClarificationResponse> {
  const { data } = await api.patch<QuestionClarificationResponse>(
    `/questions/${id}/clarification`,
    { needsClarification },
  )
  return data
}

export async function answerQuestion(id: number): Promise<AnswerQuestionResponse> {
  const { data } = await api.patch<AnswerQuestionResponse>(
    `/questions/${id}/status`,
    { status: 'answered' },
  )
  return data
}

export async function deleteQuestion(id: number): Promise<void> {
  await api.delete(`/questions/${id}`)
}

// Consultar dúvidas da sessão
export async function getQuestions(
  code: string,
  status: QuestionStatus = 'pending',
  signal?: AbortSignal,
): Promise<QuestionItem[]> {
  const { data } = await api.get<QuestionItem[]>(
    `/sessions/${encodeURIComponent(code)}/questions`,
    { params: { status }, ...(signal && { signal }) },
  )

  return data
}

// Submeter uma dúvida
export async function createQuestion(
  code: string,
  text: string,
): Promise<Question> {
  const { data } = await api.post<Question>(
    `/sessions/${encodeURIComponent(code)}/questions`,
    { text: text.trim() },
  )

  return data
}

// Votar numa dúvida
export async function voteQuestion(
  id: number,
): Promise<VoteResponse> {
  const { data } = await api.post<VoteResponse>(
    `/questions/${id}/votes`,
  )

  return data
}

// Retirar o voto
export async function unvoteQuestion(
  id: number,
): Promise<UnvoteResponse> {
  const { data } = await api.delete<UnvoteResponse>(
    `/questions/${id}/votes`,
  )

  return data
}