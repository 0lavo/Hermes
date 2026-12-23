import { api } from './api'

export type RoomStatus = 'created' | 'active' | 'ended' | 'archived'

export interface Room {
  code: string
  name: string
  subject?: string
  status: RoomStatus
  archivedAt?: string | null
  createdAt: string
  lastActivityAt: string
}

export interface JoinedRoom {
  code: string
  name: string
  status: 'active' | 'ended' | 'archived'
  ownerName: string
  anonymous: boolean
  lastJoinedAt: string
}

export interface CreateRoomPayload {
  name: string
  subject?: string
}

export interface JoinRoomResponse {
  anonymous: boolean
}

export interface RoomDetails {
  code: string
  name: string
  status: 'created' | 'active' | 'ended' | 'archived'
  ownerName: string
  anonymous: boolean | null
}

export interface HistoryQuestion {
  id: number
  text: string
  status: 'pending' | 'answered'
  votes: number
  author: string | null
  createdAt: string
  answeredAt: string | null
}

export interface SessionSummaryDto {
  id?: number
  sessionId?: number
  startedAt: string
  endedAt: string | null
  questionCount?: number
  questionsCount?: number
  totalQuestions?: number
}

export interface SessionHistoryDto {
  id?: number
  sessionId?: number
  startedAt: string
  endedAt: string | null
  questions: HistoryQuestion[]
}

export async function getRoomDetails(code: string, signal?: AbortSignal): Promise<RoomDetails> {
  const { data } = await api.get<RoomDetails>(`/sessions/${encodeURIComponent(code)}`, { signal })
  return data
}

export async function getMyRooms(): Promise<Room[]> {
  const { data } = await api.get<Room[]>('/sessions')
  return data
}

export async function getJoinedRooms(): Promise<JoinedRoom[]> {
  const { data } = await api.get<JoinedRoom[]>('/sessions/joined')
  return data
}

export async function createRoom(payload: CreateRoomPayload): Promise<Room> {
  const { data } = await api.post<Room>('/sessions', payload)
  return data
}

export async function joinRoom(
  code: string,
  anonymous: boolean,
): Promise<JoinRoomResponse> {
  const response = await api.post<JoinRoomResponse>(
    `/sessions/${encodeURIComponent(code)}/join`,
    { anonymous },
  )

  return response.data
}

export async function startRoom(code: string): Promise<Room> {
  const { data } = await api.post<Room>(`/sessions/${encodeURIComponent(code)}/start`)
  return data
}

export async function endRoom(code: string): Promise<void> {
  await api.post(`/sessions/${encodeURIComponent(code)}/end`)
}

export async function archiveRoom(code: string): Promise<Room> {
  const { data } = await api.post<Room>(`/sessions/${encodeURIComponent(code)}/archive`)
  return data
}

export async function restoreRoom(code: string): Promise<Room> {
  const { data } = await api.post<Room>(`/sessions/${encodeURIComponent(code)}/restore`)
  return data
}

export async function deleteRoomPermanently(code: string): Promise<void> {
  await api.delete(`/sessions/${encodeURIComponent(code)}`)
}

export async function getRoomHistory(code: string): Promise<SessionSummaryDto[]> {
  const { data } = await api.get<SessionSummaryDto[]>(
    `/sessions/${encodeURIComponent(code)}/history`,
  )
  return data
}

export async function getSessionHistory(
  code: string,
  sessionId: number,
): Promise<SessionHistoryDto> {
  const { data } = await api.get<SessionHistoryDto>(
    `/sessions/${encodeURIComponent(code)}/history/${sessionId}`,
  )
  return data
}