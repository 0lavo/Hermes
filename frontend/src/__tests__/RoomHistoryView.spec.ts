import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createMemoryHistory, createRouter } from 'vue-router'
import { createPinia, setActivePinia } from 'pinia'
import RoomHistoryView from '@/views/RoomHistoryView.vue'
import * as roomService from '@/services/roomService'
import * as signalRService from '@/services/signalRService'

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

function makeRouter() {
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: { template: '<div />' } },
      { path: '/login', name: 'login', component: { template: '<div />' } },
      { path: '/MyRooms', name: 'MyRooms', component: { template: '<div />' } },
      { path: '/rooms/:code/history', name: 'room-history', component: RoomHistoryView, props: true },
    ],
  })
}

describe('RoomHistoryView', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.clearAllMocks()
  })

  it('renderiza sessões encerradas, aceita fallback de id e mantém autoria anónima oculta', async () => {
    vi.mocked(roomService.getRoomHistory).mockResolvedValue([
      { id: 3002, startedAt: '2026-12-21T21:30:20Z', endedAt: '2026-12-21T22:00:00Z', questionsCount: 2 },
    ])
    vi.mocked(roomService.getSessionHistory).mockResolvedValue({
      sessionId: 3002,
      startedAt: '2026-12-21T21:30:20Z',
      endedAt: '2026-12-21T22:00:00Z',
      questions: [
        {
          id: 10,
          text: 'Dúvida anónima',
          status: 'pending',
          votes: 8,
          author: null,
          createdAt: '2026-12-21T21:35:00Z',
          answeredAt: null,
        },
        {
          id: 11,
          text: 'Dúvida pública',
          status: 'answered',
          votes: 13,
          author: 'Mariana Silva',
          createdAt: '2026-12-21T21:40:00Z',
          answeredAt: '2026-12-21T21:50:00Z',
        },
      ],
    })

    const router = makeRouter()
    await router.push('/rooms/985763/history')
    await router.isReady()

    const wrapper = mount(RoomHistoryView, {
      props: { code: '985763' },
      global: { plugins: [router] },
    })

    await flushPromises()

    expect(roomService.getSessionHistory).toHaveBeenCalledWith('985763', 3002)
    expect(wrapper.text()).toContain('Sessão #3002')
    expect(wrapper.text()).toContain('Anonymous')
    expect(wrapper.text()).toContain('Mariana Silva')
    expect(wrapper.text()).toContain('Dúvida anónima')
    expect(signalRService.connect).toHaveBeenCalled()
    expect(signalRService.joinRoomGroup).toHaveBeenCalledWith('985763')
  })

  it('não chama o detalhe com undefined quando a sessão não tem id válido', async () => {
    vi.mocked(roomService.getRoomHistory).mockResolvedValue([
      { startedAt: '2026-12-21T21:30:20Z', endedAt: null },
    ])

    const router = makeRouter()
    await router.push('/rooms/985763/history')
    await router.isReady()

    const wrapper = mount(RoomHistoryView, {
      props: { code: '985763' },
      global: { plugins: [router] },
    })

    await flushPromises()

    expect(roomService.getSessionHistory).not.toHaveBeenCalled()
    expect(wrapper.text()).not.toContain('undefined')
  })
})