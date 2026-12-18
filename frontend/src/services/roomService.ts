import { api } from './api'

export type RoomStatus = 'created' | 'active' | 'ended' | 'archived'

export interface Room {
  code: string
  name: string
  subject?: string
  status: RoomStatus
  createdAt: string
  lastActivityAt: string
}

export interface JoinedRoom {
  code: string
  name: string
  status: 'active' | 'ended'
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
  status: 'created' | 'active' | 'ended'
  ownerName: string
  anonymous: boolean | null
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
