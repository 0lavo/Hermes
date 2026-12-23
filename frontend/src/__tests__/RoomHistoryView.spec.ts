import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createMemoryHistory, createRouter } from 'vue-router'
import { createPinia } from 'pinia'
import RoomHistoryView from '@/views/RoomHistoryView.vue'
import * as roomService from '@/services/roomService'
import * as signalRService from '@/services/signalRService'
import { deferred } from './deferred'

vi.mock('@/services/roomService', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/services/roomService')>()
  return {
    ...actual,
    getRoomHistory: vi.fn<typeof actual.getRoomHistory>(),
    getSessionHistory: vi.fn<typeof actual.getSessionHistory>(),
  }
})

vi.mock('@/services/signalRService', () => ({
  connect: vi.fn<typeof signalRService.connect>().mockResolvedValue(undefined),
  joinRoomGroup: vi.fn<typeof signalRService.joinRoomGroup>().mockResolvedValue(undefined),
  leaveRoomGroup: vi.fn<typeof signalRService.leaveRoomGroup>().mockResolvedValue(undefined),
  onRoomQuestionsChanged: vi.fn<typeof signalRService.onRoomQuestionsChanged>(() => () => undefined),
  onRoomRecovery: vi.fn<typeof signalRService.onRoomRecovery>(() => () => undefined),
  onSessionEnded: vi.fn<typeof signalRService.onSessionEnded>(() => () => undefined),
}))

enableAutoUnmount(afterEach)

async function mountHistory() {
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: { template: '<div />' } },
      { path: '/rooms/:code/history', name: 'room-history', component: RoomHistoryView, props: true },
    ],
  })
  await router.push('/rooms/985763/history')
  return mount(RoomHistoryView, {
    props: { code: '985763' },
    global: { plugins: [createPinia(), router] },
  })
}

const session: roomService.SessionSummaryDto = {
  id: 3002,
  startedAt: '2026-12-21T21:30:20Z',
  endedAt: '2026-12-21T22:00:00Z',
  participants: 3,
  questions: 2,
  answeredQuestions: 1,
}

describe('RoomHistoryView', () => {
  beforeEach(() => {
    vi.resetAllMocks()
  })

  it('renderiza o contrato da API e carrega o primeiro detalhe uma vez sem ligar ao SignalR', async () => {
    vi.mocked(roomService.getRoomHistory).mockResolvedValue([session])
    vi.mocked(roomService.getSessionHistory).mockResolvedValue({
      id: session.id,
      startedAt: session.startedAt,
      endedAt: session.endedAt,
      questions: [
        {
          id: 10,
          text: 'Dúvida anónima',
          status: 'pending',
          votes: 8,
          author: null,
          createdAt: '2026-12-21T21:35:00Z',
          answeredAt: null,
          needsClarification: false,
        },
        {
          id: 11,
          text: 'Dúvida pública',
          status: 'answered',
          votes: 13,
          author: 'Mariana Silva',
          createdAt: '2026-12-21T21:40:00Z',
          answeredAt: '2026-12-21T21:50:00Z',
          needsClarification: false,
        },
      ],
    })

    const wrapper = await mountHistory()
    await flushPromises()
    await wrapper.get('aside button').trigger('click')
    await flushPromises()

    expect(roomService.getRoomHistory).toHaveBeenCalledExactlyOnceWith('985763', expect.any(AbortSignal))
    expect(roomService.getSessionHistory).toHaveBeenCalledExactlyOnceWith('985763', 3002, expect.any(AbortSignal))
    expect(wrapper.text()).toContain('Sessão #3002')
    expect(wrapper.text()).toContain('2 dúvidas')
    for (const date of [session.startedAt, session.endedAt]) {
      expect(wrapper.get(`time[datetime="${date}"]`).text()).toBe(new Date(date).toLocaleString('pt-PT'))
    }
    expect(wrapper.text()).toContain('Anonymous')
    expect(wrapper.text()).toContain('Mariana Silva')
    expect(wrapper.text()).toContain('Dúvida anónima')
    expect(signalRService.connect).not.toHaveBeenCalled()
    expect(signalRService.joinRoomGroup).not.toHaveBeenCalled()
    expect(signalRService.onRoomQuestionsChanged).not.toHaveBeenCalled()
    expect(signalRService.onRoomRecovery).not.toHaveBeenCalled()
    expect(signalRService.onSessionEnded).not.toHaveBeenCalled()
  })

  it('mostra o estado vazio quando não há sessões encerradas', async () => {
    vi.mocked(roomService.getRoomHistory).mockResolvedValue([])

    const wrapper = await mountHistory()
    await flushPromises()

    expect(roomService.getSessionHistory).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain('Sem sessões encerradas')
  })

  it.each(['success', 'failure'])('ignores a stale detail request (%s) when returning to the same session', async (outcome) => {
    const otherSession = { ...session, id: 3003, questions: 0 }
    const oldRequest = deferred<roomService.SessionHistoryDto>()
    const currentRequest = deferred<roomService.SessionHistoryDto>()
    const detail = { id: session.id, startedAt: session.startedAt, endedAt: session.endedAt, questions: [] }
    vi.mocked(roomService.getRoomHistory).mockResolvedValue([session, otherSession])
    vi.mocked(roomService.getSessionHistory)
      .mockReturnValueOnce(oldRequest.promise)
      .mockResolvedValueOnce({ ...detail, id: otherSession.id })
      .mockReturnValueOnce(currentRequest.promise)
    const wrapper = await mountHistory()
    await flushPromises()
    const choose = (id: number) => wrapper.findAll('aside button').find((button) => button.text().includes(`#${id}`))!

    await choose(otherSession.id).trigger('click')
    await flushPromises()
    await choose(session.id).trigger('click')
    expect(vi.mocked(roomService.getSessionHistory).mock.calls[0]?.[2]?.aborted).toBe(true)

    if (outcome === 'success') oldRequest.resolve(detail)
    else oldRequest.reject(new Error('old request failed'))
    await flushPromises()

    expect(wrapper.get('[role="status"]').text()).toContain('A carregar dúvidas')
    expect(wrapper.find('[role="alert"]').exists()).toBe(false)
    expect(wrapper.text()).not.toContain('Esta sessão não teve dúvidas registadas.')

    currentRequest.resolve(detail)
    await flushPromises()
    expect(wrapper.find('[role="status"]').exists()).toBe(false)
    expect(wrapper.text()).toContain('Esta sessão não teve dúvidas registadas.')
    expect(roomService.getRoomHistory).toHaveBeenCalledOnce()
    expect(roomService.getSessionHistory).toHaveBeenCalledTimes(3)
  })

  it('repete apenas o detalhe depois de uma falha', async () => {
    vi.mocked(roomService.getRoomHistory).mockResolvedValue([session])
    vi.mocked(roomService.getSessionHistory)
      .mockRejectedValueOnce(new Error('request failed'))
      .mockResolvedValueOnce({ ...session, questions: [] })
    const wrapper = await mountHistory()
    await flushPromises()

    expect(wrapper.get('[role="alert"]').text()).toContain('detalhes da sessão')
    await wrapper.get('section button').trigger('click')
    await flushPromises()

    expect(wrapper.find('[role="alert"]').exists()).toBe(false)
    expect(wrapper.text()).toContain('Esta sessão não teve dúvidas registadas.')
    expect(roomService.getRoomHistory).toHaveBeenCalledOnce()
    expect(roomService.getSessionHistory).toHaveBeenCalledTimes(2)
  })
})
