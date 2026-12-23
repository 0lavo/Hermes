import { beforeEach, describe, expect, it, vi } from 'vitest'
import { api } from '@/services/api'
import {
  archiveRoom,
  deleteRoomPermanently,
  getRoomHistory,
  getSessionHistory,
  restoreRoom,
  type SessionHistoryDto,
  type SessionSummaryDto,
} from '@/services/roomService'

describe('roomService archive & history endpoints', () => {
  beforeEach(() => {
    vi.restoreAllMocks()
  })

  it('calls archive endpoint and returns updated room', async () => {
    const mockRoom = {
      code: '985763',
      name: 'Software Engineering',
      status: 'archived' as const,
      archivedAt: '2026-12-23T10:00:00Z',
      createdAt: '2026-12-01T10:00:00Z',
      lastActivityAt: '2026-12-23T10:00:00Z',
    }
    const postSpy = vi.spyOn(api, 'post').mockResolvedValue({ data: mockRoom })

    const result = await archiveRoom('985763')

    expect(postSpy).toHaveBeenCalledWith('/sessions/985763/archive')
    expect(result.status).toBe('archived')
  })

  it('calls restore endpoint without starting a session', async () => {
    const mockRoom = {
      code: '985763',
      name: 'Software Engineering',
      status: 'ended' as const,
      archivedAt: null,
      createdAt: '2026-12-01T10:00:00Z',
      lastActivityAt: '2026-12-23T10:05:00Z',
    }
    const postSpy = vi.spyOn(api, 'post').mockResolvedValue({ data: mockRoom })

    const result = await restoreRoom('985763')

    expect(postSpy).toHaveBeenCalledWith('/sessions/985763/restore')
    expect(result.archivedAt).toBeNull()
  })

  it('calls delete endpoint for permanent room removal', async () => {
    const deleteSpy = vi.spyOn(api, 'delete').mockResolvedValue({ status: 204, data: undefined })

    await deleteRoomPermanently('985763')

    expect(deleteSpy).toHaveBeenCalledWith('/sessions/985763')
  })

  it('fetches room history summary and session detail', async () => {
    const summaries: SessionSummaryDto[] = [
      {
        id: 3002,
        startedAt: '2026-12-21T21:30:20Z',
        endedAt: '2026-12-21T22:00:00Z',
        participants: 2,
        questions: 1,
        answeredQuestions: 0,
      },
    ]
    const detail: SessionHistoryDto = {
      id: 3002,
      startedAt: '2026-12-21T21:30:20Z',
      endedAt: '2026-12-21T22:00:00Z',
      questions: [
        {
          id: 1,
          text: 'Anonymous question',
          status: 'pending',
          votes: 5,
          author: null,
          createdAt: '2026-12-21T21:35:00Z',
          answeredAt: null,
          needsClarification: false,
        },
      ],
    }

    const getSpy = vi
      .spyOn(api, 'get')
      .mockResolvedValueOnce({ data: summaries })
      .mockResolvedValueOnce({ data: detail })

    const { signal } = new AbortController()
    const list = await getRoomHistory('985763', signal)
    const session = await getSessionHistory('985763', list[0]!.id, signal)

    expect(getSpy).toHaveBeenNthCalledWith(1, '/sessions/985763/history', { signal })
    expect(getSpy).toHaveBeenNthCalledWith(2, '/sessions/985763/history/3002', { signal })
    expect(list).toEqual(summaries)
    expect(session).toEqual(detail)
  })
})
