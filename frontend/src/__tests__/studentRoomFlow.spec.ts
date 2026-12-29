import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { AxiosError } from 'axios'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia } from 'pinia'
import App from '@/App.vue'
import BaseCard from '@/components/ui/BaseCard.vue'
import StudentQuestionCard from '@/components/ui/StudentQuestionCard.vue'
import router from '@/router'
import { setLanguage } from '@/i18n'
import { archiveRoom, createRoom, deleteRoomPermanently, getJoinedRooms, getMyRooms, getRoomDetails, startRoom, endRoom, joinRoom, type JoinedRoom, type Room, type RoomDetails } from '@/services/roomService'
import { answerQuestion, createQuestion, deleteQuestion, getQuestions, setQuestionClarification, type AnswerQuestionResponse, type QuestionItem } from '@/services/questionService'
import { joinRoomGroup, leaveRoomGroup, onRoomQuestionsChanged, onRoomRecovery, onSessionEnded } from '@/services/signalRService'
import { deferred } from './deferred'

vi.mock('@/stores/auth', () => ({
  useAuthStore: () => ({
    isAuthenticated: auth.authenticated, user: { name: 'Hermes User' }, logout: auth.logout,
  }),
}))
vi.mock('@/services/roomService', () => ({
  archiveRoom: vi.fn<typeof archiveRoom>(),
  createRoom: vi.fn<typeof createRoom>(),
  deleteRoomPermanently: vi.fn<typeof deleteRoomPermanently>(),
  getJoinedRooms: vi.fn<typeof getJoinedRooms>(),
  getMyRooms: vi.fn<typeof getMyRooms>(),
  getRoomDetails: vi.fn<typeof getRoomDetails>(),
  startRoom: vi.fn<typeof startRoom>(),
  endRoom: vi.fn<typeof endRoom>(),
  joinRoom: vi.fn<typeof joinRoom>(),
}))
vi.mock('@/services/questionService', () => ({
  answerQuestion: vi.fn<typeof answerQuestion>(),
  createQuestion: vi.fn<typeof createQuestion>(),
  deleteQuestion: vi.fn<typeof deleteQuestion>(),
  getQuestions: vi.fn<typeof getQuestions>(),
  setQuestionClarification: vi.fn<typeof setQuestionClarification>(),
}))
vi.mock('@/services/signalRService', () => ({
  joinRoomGroup: vi.fn<typeof joinRoomGroup>(),
  leaveRoomGroup: vi.fn<typeof leaveRoomGroup>(),
  onRoomRecovery: vi.fn<typeof onRoomRecovery>(),
  onRoomQuestionsChanged: vi.fn<typeof onRoomQuestionsChanged>(),
  onSessionEnded: vi.fn<typeof onSessionEnded>(),
}))

const auth = vi.hoisted(() => ({
  authenticated: true,
  logout: vi.fn<() => void>(),
}))
const stopEnded = vi.fn<() => void>()
const stopRecovery = vi.fn<() => void>()
const stopQuestions = vi.fn<() => void>()
const code = '482913'
const otherCode = '543210'

function details(roomCode: string, anonymous: boolean | null = false): RoomDetails {
  return { code: roomCode, name: 'Computer Science', status: 'active', ownerName: 'Teacher', anonymous }
}

function question(id: number, votes: number): QuestionItem {
  return {
    id, votes, text: `Question ${id}`, author: null, status: 'pending',
    createdAt: '2026-01-01', answeredAt: null, votedByMe: false, needsClarification: false,
  }
}

function room(index: number, status: Room['status'] = 'created', lastActivityAt = '2026-01-01'): Room {
  return {
    code: String(100000 + index), name: `Test room ${index}`, status,
    createdAt: '2026-01-01', lastActivityAt,
  }
}

const activeJoinedRoom: JoinedRoom = {
  code,
  name: 'Computer Science',
  status: 'active',
  ownerName: 'Ada Lovelace',
  anonymous: true,
  lastJoinedAt: '2026-02-01T10:00:00Z',
}

describe('Student classroom navigation', () => {
  let wrapper: ReturnType<typeof mount>

  beforeEach(async () => {
    setLanguage('en')
    vi.resetAllMocks()
    auth.authenticated = true
    auth.logout.mockImplementation(() => { auth.authenticated = false })
    vi.mocked(getMyRooms).mockResolvedValue([])
    vi.mocked(getJoinedRooms).mockResolvedValue([])
    vi.mocked(getRoomDetails).mockImplementation(async (roomCode) => {
      if (router.currentRoute.value.name !== 'teacher-dashboard') return details(roomCode)
      return { ...details(roomCode, null), name: room(Number(roomCode) - 100000).name }
    })
    vi.mocked(getQuestions).mockResolvedValue([])
    vi.mocked(joinRoomGroup).mockResolvedValue(undefined)
    vi.mocked(leaveRoomGroup).mockResolvedValue(undefined)
    vi.mocked(onSessionEnded).mockReturnValue(stopEnded)
    vi.mocked(onRoomRecovery).mockReturnValue(stopRecovery)
    vi.mocked(onRoomQuestionsChanged).mockReturnValue(stopQuestions)
    await router.replace('/app')
    wrapper = mount(App, {
      global: {
        plugins: [createPinia(), router],
        // O TransitionGroup real mantém o <ul> > <li> do dashboard.
        stubs: { teleport: true, ThemeToggle: true, 'transition-group': false },
      },
    })
  })

  afterEach(() => {
    wrapper.unmount()
    setLanguage('pt')
    vi.restoreAllMocks()
  })

  function button(label: string) {
    const found = wrapper.findAll('button').find((item) => item.text() === label)
    if (!found) throw new Error(`Missing button: ${label}`)
    return found
  }

  it('lets visitors use the homepage demo with the classroom question rules', async () => {
    auth.authenticated = false
    await router.push('/')
    await flushPromises()

    const form = wrapper.get('form:has(#quick-question-input)')
    const input = wrapper.get<HTMLInputElement>('#quick-question-input')
    const cards = () => wrapper.findAllComponents(StudentQuestionCard)
    const valid = 'a'.repeat(500)

    expect(input.element.maxLength).toBe(500)
    const initialCards = cards()
    expect(initialCards[initialCards.length - 1]?.get('button').element.disabled).toBe(true)
    const firstVote = cards()[0]!.get('button')
    expect(firstVote.attributes('aria-pressed')).toBe('true')
    await firstVote.trigger('click')
    expect(cards()[0]?.props('votes')).toBe(12)
    await firstVote.trigger('click')
    expect(cards()[0]?.props('votes')).toBe(13)

    for (const invalid of ['', '   ', valid + 'a']) {
      await input.setValue(invalid)
      await form.trigger('submit')
      expect(cards()).toHaveLength(4)
    }

    await input.setValue(valid)
    await form.trigger('submit')
    expect(input.element.value).toBe('')
    await input.setValue('Another question')
    await form.trigger('submit')

    expect(cards().map((card) => card.props('votes'))).toEqual([13, 8, 5, 1, 1, 7])
    const submitted = cards()[3]!
    expect(submitted.props('question')).toBe(valid)
    expect(submitted.text()).toContain('Anonymous to teacher & peers')
    expect(cards()[4]?.props('question')).toBe('Another question')
    await submitted.get('button').trigger('click')
    expect(cards().some((card) => card.props('question') === valid)).toBe(false)
    expect(getQuestions).not.toHaveBeenCalled()
    expect(joinRoomGroup).not.toHaveBeenCalled()

    await button('Login').trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.name).toBe('login')
  })

  it('opens My Rooms from the homepage header when authenticated', async () => {
    await router.push('/')
    await flushPromises()
    await button('My Rooms').trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.name).toBe('MyRooms')
  })

  function roomTitles() {
    return wrapper.findAll('h3')
      .map((heading) => heading.text())
      .filter((title) => title.startsWith('Test room'))
  }

  function roomTab(id: 'my-rooms' | 'joined-rooms' | 'archives') {
    return wrapper.get<HTMLButtonElement>(`#${id}-tab`)
  }

  async function openRoom(roomCode: string, anonymous?: boolean) {
    await router.push({
      name: 'student-room',
      params: { code: roomCode },
      state: anonymous === undefined ? {} : { studentRoomCode: roomCode, studentRoomAnonymous: anonymous },
    })
    await flushPromises()
  }

  it.each(['/app', '/MyRooms', '/session-ended'])(
    'enters the confirmed classroom from %s',
    async (path) => {
      vi.mocked(joinRoom).mockResolvedValue({ anonymous: true })
      vi.mocked(getRoomDetails).mockResolvedValueOnce(details(code, true))
      await router.push(path)
      await flushPromises()
      const label = path === '/session-ended' ? 'Join another classroom' : 'Join a room'
      await button(label).trigger('click')
      await wrapper.get('#join-room-code').setValue(code)
      await wrapper.findAll('input[type="radio"]')[0]!.setValue()
      await wrapper.get('[role="dialog"] form').trigger('submit')
      await flushPromises()

      expect(joinRoom).toHaveBeenCalledWith(code, false)
      expect(router.currentRoute.value.name).toBe('student-room')
      expect(wrapper.get('h1').text()).toBe('Computer Science')
      expect(wrapper.get('[aria-label="Room options"] [aria-live="polite"]').text()).toBe('Anonymous')
      expect(joinRoomGroup).toHaveBeenCalledExactlyOnceWith(code)
    },
  )

  it('opens Joined Rooms with a fresh API list after the student chooses Leave room', async () => {
    vi.mocked(getJoinedRooms)
      .mockResolvedValueOnce([])
      .mockResolvedValueOnce([activeJoinedRoom])
    await router.push('/MyRooms')
    await flushPromises()
    expect(roomTab('my-rooms').attributes('aria-selected')).toBe('true')
    expect(getJoinedRooms).toHaveBeenCalledOnce()

    await openRoom(code)
    await button('Leave room').trigger('click')
    await flushPromises()

    expect(router.currentRoute.value.fullPath).toBe('/MyRooms?tab=joined')
    expect(roomTab('joined-rooms').attributes('aria-selected')).toBe('true')
    expect(roomTab('my-rooms').attributes('aria-selected')).toBe('false')
    expect(getJoinedRooms).toHaveBeenCalledTimes(2)
    const joined = wrapper.get<HTMLElement>('#joined-rooms-panel')
    expect(joined.element.style.display).not.toBe('none')
    expect(joined.get('h3').text()).toBe(activeJoinedRoom.name)
    expect(leaveRoomGroup).toHaveBeenCalledExactlyOnceWith(code)
  })

  it('protects the student, teacher and ended routes', async () => {
    auth.authenticated = false
    await router.push(`/rooms/${code}`)
    expect(router.currentRoute.value.name).toBe('login')
    await router.push('/session-ended')
    expect(router.currentRoute.value.name).toBe('login')
    await router.push(`/dashboard/${code}`)
    expect(router.currentRoute.value.name).toBe('login')
  })

  it('sorts questions by votes and clears context on a room change', async () => {
    vi.mocked(getQuestions).mockImplementation(async (roomCode, status) =>
      roomCode === code && status === 'pending' ? [question(1, 2), question(2, 5)] : [],
    )
    await openRoom(code, true)
    expect(wrapper.text()).toContain('Question 2')
    expect(wrapper.text()).toContain('Question 1')
    expect(wrapper.text().indexOf('Question 2')).toBeLessThan(wrapper.text().indexOf('Question 1'))
    await wrapper.get('textarea').setValue('Draft')
    await openRoom(otherCode)

    expect(wrapper.get('textarea').element.value).toBe('')
    expect(wrapper.text()).not.toContain('Question 1')
    expect(wrapper.get('[aria-label="Room options"] [aria-live="polite"]').text()).toBe('Visible')
    expect(leaveRoomGroup).toHaveBeenCalledExactlyOnceWith(code)
    expect(joinRoomGroup).toHaveBeenLastCalledWith(otherCode)
    expect(stopEnded).toHaveBeenCalledOnce()
    expect(stopRecovery).toHaveBeenCalledOnce()
    expect(stopQuestions).toHaveBeenCalledOnce()
  })

  it('keeps the draft on 429 and sends only one request while submission is pending', async () => {
    const rateLimitError = {
      isAxiosError: true,
      response: {
        status: 429,
        headers: { 'retry-after': '30' },
        data: { message: 'Limite de pedidos atingido.' },
      },
    }
    let rejectRequest!: (error: typeof rateLimitError) => void
    vi.mocked(createQuestion).mockReturnValueOnce(new Promise((_, reject) => {
      rejectRequest = reject
    }))
    await openRoom(code)

    const input = wrapper.get<HTMLTextAreaElement>('#question-text')
    const form = wrapper.get('form:has(#question-text)')
    const draft = '  Can you repeat the example?  '
    await input.setValue(draft)
    await form.trigger('submit')
    await form.trigger('submit')
    expect(createQuestion).toHaveBeenCalledExactlyOnceWith(code, draft.trim())

    rejectRequest(rateLimitError)
    await flushPromises()
    expect(wrapper.get('[role="alert"]').text()).toContain(
      'Rate limit reached. Wait 30s and try again.',
    )
    expect(input.element.value).toBe(draft)

    vi.mocked(createQuestion).mockResolvedValueOnce(question(1, 0))
    await form.trigger('submit')
    await flushPromises()
    expect(createQuestion).toHaveBeenCalledTimes(2)
    expect(input.element.value).toBe('')
  })

  it('recovers identity via GET and changes it from the explicit join response', async () => {
    vi.mocked(getRoomDetails).mockResolvedValueOnce(details(code, true))
    await openRoom(code, false)
    const identity = wrapper.get('[aria-label="Room options"] [aria-live="polite"]')
    expect(identity.text()).toBe('Anonymous')
    expect(joinRoom).not.toHaveBeenCalled()
    vi.mocked(joinRoom).mockResolvedValue({ anonymous: false })
    const changeIdentity = wrapper.get('button[aria-label="Change identity (currently Anonymous)"]')
    expect(changeIdentity.get('svg').attributes('aria-hidden')).toBe('true')
    await changeIdentity.trigger('click')
    expect(wrapper.find('#join-room-code').exists()).toBe(false)
    expect(wrapper.findAll<HTMLInputElement>('input[type="radio"]')[1]!.element.checked).toBe(true)
    await wrapper.findAll('input[type="radio"]')[0]!.setValue()
    await wrapper.get('[role="dialog"] form').trigger('submit')
    await flushPromises()

    expect(joinRoom).toHaveBeenCalledExactlyOnceWith(code, false)
    expect(identity.text()).toBe('Visible')
    expect(changeIdentity.attributes('aria-label')).toBe('Change identity (currently Visible)')
    expect(router.currentRoute.value.params.code).toBe(code)
  })

  it('copies the student room code with an icon button and announces success or failure', async () => {
    await openRoom(code)
    const writeText = vi.fn<(text: string) => Promise<void>>()
      .mockResolvedValueOnce(undefined)
      .mockRejectedValueOnce(new Error('Clipboard unavailable'))
    vi.stubGlobal('navigator', Object.create(navigator, { clipboard: { value: { writeText } } }))
    vi.useFakeTimers()

    try {
      const copy = wrapper.get(`button[aria-label="Copy room code ${code}"]`)
      const feedback = wrapper.get('span.sr-only[aria-live="polite"]')
      expect(copy.get('svg').attributes('aria-hidden')).toBe('true')
      expect(copy.text()).toBe('')

      await copy.trigger('click')
      await vi.advanceTimersByTimeAsync(0)
      expect(writeText).toHaveBeenCalledExactlyOnceWith(code)
      expect(copy.attributes('title')).toBe('Copied!')
      expect(feedback.text()).toBe('Room code copied to clipboard.')

      await vi.advanceTimersByTimeAsync(2000)
      expect(copy.attributes('title')).toBe('Copy')
      expect(feedback.text()).toBe('')

      await copy.trigger('click')
      await vi.advanceTimersByTimeAsync(0)
      expect(copy.attributes('title')).toBe('Failed')
      expect(feedback.text()).toBe('Could not copy room code.')
    } finally {
      vi.useRealTimers()
      vi.unstubAllGlobals()
    }
  })

  it('filters SignalR events, resyncs on recovery, and uses the automatic leave on ending', async () => {
    await openRoom(code)
    const ended = vi.mocked(onSessionEnded).mock.calls[0]![0]
    const recovery = vi.mocked(onRoomRecovery).mock.calls[0]![0]
    vi.mocked(getQuestions).mockClear()

    ended({ code: otherCode })
    await recovery({ code: otherCode, recovered: true })
    expect(getQuestions).not.toHaveBeenCalled()
    expect(router.currentRoute.value.name).toBe('student-room')

    await recovery({ code, recovered: true })
    expect(getRoomDetails).toHaveBeenCalledTimes(2)
    expect(getQuestions).toHaveBeenCalledTimes(2)
    ended({ code })
    await flushPromises()

    expect(router.currentRoute.value.name).toBe('session-ended')
    expect(leaveRoomGroup).not.toHaveBeenCalled()
    expect(stopEnded).toHaveBeenCalledOnce()
    expect(stopRecovery).toHaveBeenCalledOnce()
  })

  it('only treats a failed recovery as ended after REST confirms it', async () => {
    await openRoom(code, false)
    const recovery = vi.mocked(onRoomRecovery).mock.calls[0]![0]
    vi.mocked(getRoomDetails).mockRejectedValueOnce(new Error('Offline'))
    await recovery({ code, recovered: false, error: new Error('Offline') })
    expect(router.currentRoute.value.name).toBe('student-room')

    vi.mocked(getRoomDetails).mockResolvedValueOnce({ ...details(code), status: 'ended' })
    await recovery({ code, recovered: false, error: new Error('Offline') })
    expect(joinRoom).not.toHaveBeenCalled()
    expect(router.currentRoute.value.name).toBe('session-ended')
  })

  it('recovers a failed hub group after confirming active participation by GET', async () => {
    await openRoom(code)
    const recovery = vi.mocked(onRoomRecovery).mock.calls[0]![0]
    vi.mocked(getRoomDetails).mockImplementationOnce(async () => {
      vi.mocked(onRoomQuestionsChanged).mock.calls[0]![0]()
      return details(code, true)
    })
    vi.mocked(getQuestions).mockClear()

    await recovery({ code, recovered: false, error: new Error('Hub error') })
    await flushPromises()

    expect(joinRoomGroup).toHaveBeenCalledTimes(2)
    expect(joinRoom).not.toHaveBeenCalled()
    expect(getQuestions).toHaveBeenCalledTimes(2)
    expect(wrapper.get('[aria-label="Room options"] [aria-live="polite"]').text()).toBe('Anonymous')
  })

  it('disallows opening the student view as the owner', async () => {
    vi.mocked(getRoomDetails).mockResolvedValueOnce({ ...details(code), anonymous: null })
    await openRoom(code)

    expect(router.currentRoute.value.name).toBe('MyRooms')
    expect(joinRoomGroup).not.toHaveBeenCalled()
    expect(getQuestions).not.toHaveBeenCalled()
  })

  it('redirects when the session ends between the details and question reads', async () => {
    vi.mocked(getQuestions).mockRejectedValueOnce({ isAxiosError: true, response: { status: 409 } })
    await openRoom(code)

    expect(router.currentRoute.value.name).toBe('session-ended')
    expect(leaveRoomGroup).toHaveBeenCalledExactlyOnceWith(code)
    expect(joinRoom).not.toHaveBeenCalled()
  })

  it.each([403, 404])(
    'redirects an invalid classroom access (%s) without joining',
    async (status) => {
      vi.mocked(getRoomDetails).mockRejectedValueOnce({ isAxiosError: true, response: { status } })
      await openRoom(code)
      expect(router.currentRoute.value.name).toBe('MyRooms')
      expect(joinRoomGroup).not.toHaveBeenCalled()
      expect(joinRoom).not.toHaveBeenCalled()
      expect(getQuestions).not.toHaveBeenCalled()
    },
  )

  it('keeps the active session when a classroom request rejects without invalidating its JWT', async () => {
    vi.mocked(getRoomDetails).mockRejectedValueOnce({ isAxiosError: true, response: { status: 401 } })
    await openRoom(code)

    expect(router.currentRoute.value.name).toBe('student-room')
    expect(auth.logout).not.toHaveBeenCalled()
    expect(joinRoomGroup).not.toHaveBeenCalled()
  })

  it('moves an answered question below pending questions on a hub event and preserves its author and votes', async () => {
    await openRoom(code)
    const changed = vi.mocked(onRoomQuestionsChanged).mock.calls[0]![0]
    let status: QuestionItem['status'] = 'pending'
    vi.mocked(getQuestions).mockClear().mockImplementation(async (_, filter) => [
      ...(filter === status ? [{ ...question(1, 5), status }] : []),
      ...(filter === 'pending' ? [{ ...question(2, 1), author: 'Named Student' }] : []),
    ])
    changed()
    await flushPromises()
    expect(getQuestions).toHaveBeenCalledTimes(2)
    expect(wrapper.text()).toContain('Anonymous')
    expect(wrapper.text()).toContain('Named Student')
    const cards = () => wrapper.findAllComponents(StudentQuestionCard)
    expect(cards().map((card) => card.props('question'))).toEqual(['Question 1', 'Question 2'])

    status = 'answered'
    changed()
    await flushPromises()

    expect(cards().map((card) => card.props('question'))).toEqual(['Question 2', 'Question 1'])
    const answered = cards()[1]!
    expect(answered.props('votes')).toBe(5)
    expect(answered.attributes('data-status')).toBe('answered')
    expect(answered.text()).toContain('Answered')
    expect(answered.classes()).toEqual(expect.arrayContaining(['bg-panel-2', 'border-l-live']))
    expect(answered.get('button').element.disabled).toBe(true)
  })

  it('updates the student clarification badge on room events without exposing teacher actions', async () => {
    let needsClarification = false
    vi.mocked(getQuestions).mockImplementation(async (_, filter) =>
      filter === 'pending' ? [{ ...question(1, 5), needsClarification }] : [],
    )
    await openRoom(code)
    const changed = vi.mocked(onRoomQuestionsChanged).mock.calls[0]![0]
    const card = () => wrapper.getComponent(StudentQuestionCard)

    needsClarification = true
    changed()
    await flushPromises()
    expect(card().text()).toContain('Needs clarification')
    expect(card().text()).toContain('Anonymous')
    expect(card().props('votes')).toBe(5)
    expect(card().findAll('button')).toHaveLength(1)

    needsClarification = false
    changed()
    await flushPromises()
    expect(card().text()).not.toContain('Needs clarification')
  })

  it('selects one labelled panel at a time and supports keyboard navigation between all tabs', async () => {
    await router.push('/MyRooms')
    await flushPromises()

    const tabs = wrapper.get('[role="tablist"]').findAll<HTMLButtonElement>('[role="tab"]')
    const panels = wrapper.findAll<HTMLElement>('[role="tabpanel"]')
    expect(tabs.map((tab) => tab.text())).toEqual(['My Rooms', 'Joined Rooms', 'Archives'])

    function expectSelected(index: number) {
      expect(tabs.map((tab) => tab.attributes('aria-selected')))
        .toEqual(tabs.map((_, i) => String(i === index)))
      expect(tabs.map((tab) => tab.element.tabIndex)).toEqual(tabs.map((_, i) => i === index ? 0 : -1))
      expect(panels.map((panel) => panel.element.style.display !== 'none'))
        .toEqual(panels.map((_, i) => i === index))
    }

    for (const [index, tab] of tabs.entries()) {
      expect(tab.attributes('aria-controls')).toBe(panels[index]?.attributes('id'))
      expect(panels[index]?.attributes('aria-labelledby')).toBe(tab.attributes('id'))
    }
    expectSelected(0)
    await roomTab('my-rooms').trigger('keydown', { key: 'ArrowRight' })
    expectSelected(1)
    await roomTab('joined-rooms').trigger('keydown', { key: 'End' })
    expectSelected(2)
    expect(panels[2]?.text()).toContain('No archived rooms yet.')
    await roomTab('archives').trigger('keydown', { key: 'Home' })
    expectSelected(0)
    await roomTab('my-rooms').trigger('keydown', { key: 'ArrowLeft' })
    expectSelected(2)
  })

  it('shows owned and joined rooms in API timestamp order and preserves the Live filter between tabs', async () => {
    const liveRoom = room(1, 'active', '2026-01-02')
    const endedRoom = room(2, 'ended', '2026-01-03')
    vi.mocked(getMyRooms).mockResolvedValue([liveRoom, endedRoom])
    const latestJoinedRoom: JoinedRoom = {
      ...activeJoinedRoom,
      code: otherCode,
      name: 'Mathematics',
      status: 'ended',
      lastJoinedAt: '2026-03-01T10:00:00Z',
    }
    vi.mocked(getJoinedRooms).mockResolvedValue([activeJoinedRoom, latestJoinedRoom])

    await router.push('/MyRooms')
    await flushPromises()

    const owned = wrapper.get('#my-rooms-panel')
    const joined = wrapper.get('#joined-rooms-panel')
    const joinedTitles = () => joined.findAll('h3').map((heading) => heading.text())
    expect(owned.findAll('h3').map((heading) => heading.text())).toEqual([endedRoom.name, liveRoom.name])
    await wrapper.get('#room-filter').setValue('Live')
    await roomTab('joined-rooms').trigger('click')
    expect(joinedTitles()).toEqual([latestJoinedRoom.name, activeJoinedRoom.name])
    expect(joined.text()).toContain('Ada Lovelace')
    expect(joined.text()).toContain('Live')
    expect(joined.text()).toContain('Ended')
    expect(joined.findAll('time').map((time) => time.attributes('datetime'))).toEqual([
      latestJoinedRoom.lastJoinedAt,
      activeJoinedRoom.lastJoinedAt,
    ])
    expect(joined.findAll('button').map((action) => action.text())).toEqual(['Rejoin room'])

    await roomTab('my-rooms').trigger('click')
    expect(owned.findAll('h3').map((heading) => heading.text())).toEqual([liveRoom.name])
  })

  it('distinguishes loading, failure and an empty archive after retry', async () => {
    const request = deferred<Room[]>()
    vi.mocked(getMyRooms).mockReturnValueOnce(request.promise).mockResolvedValueOnce([])
    await router.push('/MyRooms?tab=archives')
    await flushPromises()

    const archives = wrapper.get('#archives-panel')
    expect(archives.get('[role="status"]').text()).toBe('Loading archived rooms...')
    expect(archives.text()).not.toContain('No archived rooms yet.')

    request.reject(new Error('request failed'))
    await flushPromises()
    expect(archives.find('[role="status"]').exists()).toBe(false)
    expect(archives.get('[role="alert"]').text()).toBe('Could not load rooms.')
    expect(archives.text()).not.toContain('No archived rooms yet.')

    await archives.findAll('button').find((item) => item.text() === 'Try again')!.trigger('click')
    await flushPromises()
    expect(archives.find('[role="alert"]').exists()).toBe(false)
    expect(archives.text()).toContain('No archived rooms yet.')
    expect(getMyRooms).toHaveBeenCalledTimes(2)
  })

  it.each([
    { status: 'ended', tab: '', label: 'Archive', service: archiveRoom, errorStatus: 409 },
    { status: 'archived', tab: '?tab=archives', label: 'Delete permanently', service: deleteRoomPermanently, errorStatus: 403 },
  ] as const)('shows a $label failure inside its confirmation modal and clears it on reopening', async ({
    status, tab, label, service, errorStatus,
  }) => {
    const target = room(1, status)
    vi.mocked(getMyRooms).mockResolvedValue([target])
    const error = new AxiosError('request failed')
    const message = 'Room state changed.'
    Object.assign(error, { response: { status: errorStatus, data: { message } } })
    vi.mocked(service).mockRejectedValueOnce(error)
    await router.push(`/MyRooms${tab}`)
    await flushPromises()

    await button(label).trigger('click')
    const dialog = () => wrapper.get('[role="dialog"]')
    await dialog().findAll('button').find((item) => item.text() === label)!.trigger('click')
    await flushPromises()

    expect(service).toHaveBeenCalledExactlyOnceWith(target.code)
    const expected = errorStatus === 409 ? message : 'You do not have permission to perform this action.'
    expect(dialog().get('[role="alert"]').text()).toBe(expected)
    expect(wrapper.findAll('[role="alert"]')).toHaveLength(1)

    await dialog().findAll('button').find((item) => item.text() === 'Cancel')!.trigger('click')
    expect(wrapper.find('[role="dialog"]').exists()).toBe(false)
    await button(label).trigger('click')
    expect(wrapper.get('[role="dialog"]').find('[role="alert"]').exists()).toBe(false)
  })

  it('retries a joined rooms error independently and shows the empty state', async () => {
    const owned = room(1)
    vi.mocked(getMyRooms).mockResolvedValue([owned])
    let rejectJoinedRooms!: (error: Error) => void
    vi.mocked(getJoinedRooms).mockImplementationOnce(
      () => new Promise((_, reject) => { rejectJoinedRooms = reject }),
    )

    await router.push('/MyRooms')
    await flushPromises()

    await roomTab('joined-rooms').trigger('click')
    const joined = wrapper.get('#joined-rooms-panel')
    expect(joined.get('[role="status"]').text()).toBe('Loading joined rooms...')
    expect(roomTitles()).toEqual([owned.name])

    rejectJoinedRooms(new Error('Offline'))
    await flushPromises()
    expect(joined.get('[role="alert"]').text()).toBe('Could not load joined rooms.')
    await joined.get('button').trigger('click')
    await flushPromises()

    expect(joined.find('[role="alert"]').exists()).toBe(false)
    expect(joined.text()).toContain('You haven’t joined any rooms yet.')
    expect(getJoinedRooms).toHaveBeenCalledTimes(2)
    expect(getMyRooms).toHaveBeenCalledOnce()
  })

  it('switches to My Rooms and shows the newly created room despite the Live filter and preview limit', async () => {
    const existing = [1, 2, 3].map((index) => room(index, 'active', '2026-01-02'))
    const created = room(4)
    vi.mocked(getMyRooms).mockResolvedValue(existing)
    vi.mocked(createRoom).mockResolvedValue(created)
    await router.push('/MyRooms')
    await flushPromises()
    await wrapper.get('#room-filter').setValue('Live')
    await roomTab('archives').trigger('click')

    await button('Create a room').trigger('click')
    const form = wrapper.get('[role="dialog"] form')
    await form.get('input[placeholder="e.g. Introduction to Biology"]').setValue(created.name)
    await form.trigger('submit')
    await flushPromises()

    expect(createRoom).toHaveBeenCalledExactlyOnceWith({ name: created.name, subject: undefined })
    expect(wrapper.find('[role="dialog"]').exists()).toBe(false)
    expect(roomTab('my-rooms').attributes('aria-selected')).toBe('true')
    expect(wrapper.get<HTMLSelectElement>('#room-filter').element.value).toBe('all')
    expect(roomTitles()).toEqual([existing[0]!.name, existing[1]!.name, created.name])
    expect(wrapper.get('[role="status"]').text()).toBe('Room created successfully.')
  })

  it('keeps the created room when an earlier room list request resolves', async () => {
    const created = room(2)
    let resolveRooms!: (rooms: Room[]) => void
    vi.mocked(getMyRooms).mockImplementationOnce(
      () => new Promise((resolve) => { resolveRooms = resolve }),
    )
    vi.mocked(createRoom).mockResolvedValue(created)
    await router.push('/MyRooms?tab=joined')
    await flushPromises()

    await button('Create a room').trigger('click')
    const form = wrapper.get('[role="dialog"] form')
    await form.get('input[placeholder="e.g. Introduction to Biology"]').setValue(created.name)
    await form.trigger('submit')
    await flushPromises()
    expect(roomTab('my-rooms').attributes('aria-selected')).toBe('true')
    expect(roomTitles()).toEqual([created.name])

    resolveRooms([room(1)])
    await flushPromises()
    expect(roomTitles()).toEqual([created.name, room(1).name])
  })

  it.each([true, false])('confirms a rejoin without entering a code (anonymous=%s)', async (anonymous) => {
    vi.mocked(getJoinedRooms).mockResolvedValue([{ ...activeJoinedRoom, anonymous }])
    vi.mocked(joinRoom).mockResolvedValue({ anonymous })
    vi.mocked(getRoomDetails).mockResolvedValue(details(code, anonymous))
    await router.push('/MyRooms')
    await flushPromises()

    await roomTab('joined-rooms').trigger('click')
    await button('Rejoin room').trigger('click')
    const modal = wrapper.get('[role="dialog"]')
    expect(modal.text()).toContain(activeJoinedRoom.name)
    expect(modal.find('#join-room-code').exists()).toBe(false)
    expect(modal.findAll<HTMLInputElement>('input[type="radio"]').map((input) => input.element.checked))
      .toEqual([!anonymous, anonymous])
    expect(joinRoom).not.toHaveBeenCalled()
    expect(router.currentRoute.value.name).toBe('MyRooms')

    await button('Cancel').trigger('click')
    await button('Join a room').trigger('click')
    expect(wrapper.find('#join-room-code').exists()).toBe(true)
    expect(wrapper.findAll<HTMLInputElement>('[role="dialog"] input[type="radio"]:checked')).toHaveLength(0)
    await button('Cancel').trigger('click')
    expect(joinRoom).not.toHaveBeenCalled()

    await button('Rejoin room').trigger('click')
    await wrapper.get('[role="dialog"] form').trigger('submit')
    await flushPromises()

    expect(joinRoom).toHaveBeenCalledExactlyOnceWith(code, anonymous)
    expect(router.currentRoute.value.name).toBe('student-room')
    expect(router.currentRoute.value.params.code).toBe(code)
  })

  it('shows the 409 and refreshes the joined rooms without entering a session that just ended', async () => {
    vi.mocked(getJoinedRooms)
      .mockResolvedValueOnce([activeJoinedRoom])
      .mockResolvedValueOnce([{ ...activeJoinedRoom, status: 'ended' }])
    vi.mocked(joinRoom).mockRejectedValue({ isAxiosError: true, response: { status: 409 } })
    await router.push('/MyRooms')
    await flushPromises()

    await roomTab('joined-rooms').trigger('click')
    await button('Rejoin room').trigger('click')
    await wrapper.get('[role="dialog"] form').trigger('submit')
    await flushPromises()

    expect(joinRoom).toHaveBeenCalledExactlyOnceWith(code, true)
    const modal = wrapper.get('[role="dialog"]')
    expect(modal.get('[role="alert"]').text()).toBe('This room does not have an active session.')
    expect(modal.get<HTMLButtonElement>('button[type="submit"]').element.disabled).toBe(true)
    await modal.get('form').trigger('submit')
    expect(joinRoom).toHaveBeenCalledExactlyOnceWith(code, true)
    expect(getJoinedRooms).toHaveBeenCalledTimes(2)
    expect(router.currentRoute.value.name).toBe('MyRooms')
    expect(joinRoomGroup).not.toHaveBeenCalled()

    await button('Cancel').trigger('click')
    const joined = wrapper.get('#joined-rooms-panel')
    expect(joined.text()).toContain('Ended')
    expect(joined.findAll('button')).toHaveLength(0)
  })

  it('shows three rooms, opens the started room dashboard and can end it from My Rooms', async () => {
    const rooms = [room(1), room(2, 'active', '2026-01-02'), room(3), room(4)]
    const started = room(4, 'active', '2026-01-03')
    vi.mocked(getMyRooms).mockResolvedValue(rooms)
    vi.mocked(startRoom).mockImplementation(async () => {
      vi.mocked(getMyRooms).mockResolvedValue([...rooms.slice(0, 3), started])
      return started
    })
    vi.mocked(endRoom).mockResolvedValue(undefined)
    await router.push('/MyRooms')
    await flushPromises()
    expect(roomTitles()).toEqual(['Test room 2', 'Test room 1', 'Test room 3'])
    await button('Show all rooms').trigger('click')
    expect(roomTitles()).toHaveLength(4)
    await button('Show less').trigger('click')
    expect(roomTitles()).toHaveLength(3)
    await button('Show all rooms').trigger('click')
    const fourthRoom = wrapper.findAllComponents(BaseCard)
      .find((card) => card.find('h3').exists() && card.get('h3').text() === 'Test room 4')
    if (!fourthRoom) throw new Error('Missing fourth room')
    const start = fourthRoom.findAll('button').find((item) => item.text() === 'Start')
    if (!start) throw new Error('Missing start button')
    await start.trigger('click')
    await button('Start room').trigger('click')
    await flushPromises()
    expect(startRoom).toHaveBeenCalledExactlyOnceWith(started.code)
    expect(router.currentRoute.value.path).toBe(`/dashboard/${started.code}`)
    expect(wrapper.get('h1').text()).toBe(started.name)
    const copy = wrapper.get(`button[aria-label="Copy room code ${started.code}"]`)
    expect(copy.text()).toBe('Copy')
    expect(copy.element.parentElement?.textContent).toContain(started.code)

    await router.push('/MyRooms')
    await flushPromises()
    expect(roomTitles()[0]).toBe('Test room 4')

    vi.mocked(getMyRooms).mockResolvedValue([...rooms.slice(0, 3), room(4, 'ended', '2026-01-04')])
    await button('End room').trigger('click')
    await flushPromises()
    const confirmEnd = wrapper.findAll('[role="dialog"] button').find((item) => item.text() === 'End room')
    if (!confirmEnd) throw new Error('Missing end confirmation')
    await confirmEnd.trigger('click')
    await flushPromises()
    expect(endRoom).toHaveBeenCalledExactlyOnceWith(room(4).code)
    expect(roomTitles()[0]).toBe('Test room 4')

    await wrapper.get('#room-filter').setValue('Live')
    expect(roomTitles()).toEqual(['Test room 2'])
    expect(wrapper.text()).toContain('Archives')
  })

  it('opens the live dashboard for an active room from My Rooms', async () => {
    const liveRoom = room(1, 'active')
    vi.mocked(getMyRooms).mockResolvedValue([liveRoom])
    await router.push('/MyRooms')
    await flushPromises()
    await button('Open live dashboard').trigger('click')
    await flushPromises()

    expect(router.currentRoute.value.path).toBe(`/dashboard/${liveRoom.code}`)
    expect(wrapper.get('h1').text()).toBe(liveRoom.name)
    expect(startRoom).not.toHaveBeenCalled()
  })

  it('moves an already active room to the top after ending it from its dashboard', async () => {
    const first = room(1, 'active')
    const second = room(2, 'active')
    vi.mocked(getMyRooms).mockResolvedValue([first, second])
    await router.push(`/dashboard/${second.code}`)
    await flushPromises()
    vi.mocked(endRoom).mockImplementation(async () => {
      vi.mocked(getMyRooms).mockResolvedValue([first, room(2, 'ended', '2026-01-02')])
    })

    await button('End session').trigger('click')
    const confirmEnd = wrapper.get('[role="dialog"]').findAll('button')
      .find((item) => item.text() === 'End session')
    await confirmEnd!.trigger('click')
    await flushPromises()

    expect(endRoom).toHaveBeenCalledExactlyOnceWith(second.code)
    expect(router.currentRoute.value.name).toBe('MyRooms')
    expect(roomTitles()).toEqual([second.name, first.name])

    await wrapper.get('#room-filter').setValue('Live')
    expect(roomTitles()).toEqual([first.name])
  })

  it('keeps the teacher dashboard closed to a user who does not own the room', async () => {
    vi.mocked(getMyRooms).mockResolvedValue([room(1, 'active')])
    vi.mocked(getRoomDetails).mockResolvedValueOnce(details(code, true))
    await router.push(`/dashboard/${code}`)
    await flushPromises()

    expect(wrapper.get('[role="alert"]').text()).toContain('This classroom is unavailable')
    expect(button('End session').element.disabled).toBe(true)
    expect(joinRoomGroup).not.toHaveBeenCalled()
    expect(getQuestions).not.toHaveBeenCalled()
  })

  it('shows visible authors and anonymous labels without vote controls and refreshes after recovery', async () => {
    const liveRoom = room(1, 'active')
    vi.mocked(getMyRooms).mockResolvedValue([liveRoom])
    vi.mocked(getQuestions).mockImplementation(async (_, status) =>
      status === 'pending'
        ? [{ ...question(1, 2), author: 'Visible author' }]
        : [{ ...question(2, 5), status: 'answered' }],
    )
    await router.push(`/dashboard/${liveRoom.code}`)
    await flushPromises()

    const cards = wrapper.findAll('ul[aria-labelledby="questions-heading"] > li')
    expect(cards.map((card) => card.text())).toEqual([
      expect.stringMatching(/2votes.*Question 1.*Pending/),
      expect.stringMatching(/5votes.*Question 2.*Answered/),
    ])
    expect(cards[0]?.text()).toContain('Visible author')
    expect(cards[1]?.text()).toContain('Anonymous')
    expect(cards.flatMap((card) => card.findAll('button')).map((item) => item.text()))
      .toEqual([
        'Flag for clarification',
        'Mark as Answered',
        'Delete question',
        'Delete question',
      ])

    vi.mocked(getQuestions).mockClear()
    vi.mocked(getRoomDetails).mockResolvedValueOnce({ ...details(liveRoom.code, null), name: 'Updated name' })
    const recover = vi.mocked(onRoomRecovery).mock.calls[0]![0]
    await recover({ code: liveRoom.code, recovered: true })
    await flushPromises()
    expect(wrapper.get('h1').text()).toBe('Updated name')
    expect(vi.mocked(getQuestions).mock.calls.map(([, status]) => status))
      .toEqual(['pending', 'answered'])
  })

  it('keeps the question pending until PATCH confirms and avoids duplicate requests', async () => {
    const liveRoom = room(1, 'active')
    vi.mocked(getMyRooms).mockResolvedValue([liveRoom])
    let status: QuestionItem['status'] = 'pending'
    vi.mocked(getQuestions).mockImplementation(async (_, filter) => [
      ...(filter === status ? [{ ...question(1, 5), status }] : []),
      ...(filter === 'pending' ? [question(2, 1)] : []),
    ])
    let confirm!: (response: AnswerQuestionResponse) => void
    vi.mocked(answerQuestion).mockReturnValue(new Promise((resolve) => { confirm = resolve }))
    await router.push(`/dashboard/${liveRoom.code}`)
    await flushPromises()
    vi.mocked(getQuestions).mockClear()

    await button('Mark as Answered').trigger('click')
    expect(wrapper.text()).toContain('Pending')
    expect(button('Marking...').element.disabled).toBe(true)
    await button('Marking...').trigger('click')
    expect(answerQuestion).toHaveBeenCalledExactlyOnceWith(1)
    vi.mocked(onRoomQuestionsChanged).mock.calls[0]![0]()
    expect(getQuestions).not.toHaveBeenCalled()

    status = 'answered'
    confirm({ id: 1, status })
    await flushPromises()
    expect(getQuestions).toHaveBeenCalledTimes(2)
    const cards = wrapper.findAllComponents(StudentQuestionCard)
    expect(cards[1]?.findAll('button').map((btn) => btn.text())).toEqual(['Delete question'])
    expect(cards.map((card) => card.props('question'))).toEqual(['Question 2', 'Question 1'])
    expect(cards[1]?.text()).toContain('Answered')
    expect(cards[1]?.classes()).toEqual(expect.arrayContaining(['bg-panel-2', 'border-l-live']))
  })

  it('refreshes after a removed-question conflict and handles live removals', async () => {
    const liveRoom = room(1, 'active')
    vi.mocked(getMyRooms).mockResolvedValue([liveRoom])
    vi.mocked(getQuestions).mockImplementation(async (_, filter) =>
      filter === 'pending' ? [question(1, 2)] : [],
    )
    vi.mocked(answerQuestion).mockImplementationOnce(async () => {
      vi.mocked(getQuestions).mockResolvedValue([])
      throw { isAxiosError: true, response: { status: 409 } }
    })
    await router.push(`/dashboard/${liveRoom.code}`)
    await flushPromises()
    await button('Mark as Answered').trigger('click')
    await flushPromises()

    expect(wrapper.get('[role="alert"]').text()).toContain('no longer available')
    expect(wrapper.text()).not.toContain('Question 1')
    vi.mocked(getQuestions).mockResolvedValueOnce([question(2, 1)])
    const changed = vi.mocked(onRoomQuestionsChanged).mock.calls[0]![0]
    changed()
    await flushPromises()
    expect(wrapper.text()).toContain('Question 2')
    changed()
    await flushPromises()
    expect(wrapper.text()).not.toContain('Question 2')
  })

  it('lets the teacher flag and clear a pending question and clears the badge on answering after a failed refresh', async () => {
    const liveRoom = room(1, 'active')
    vi.mocked(getMyRooms).mockResolvedValue([liveRoom])
    let needsClarification = false
    vi.mocked(getQuestions).mockImplementation(async (_, filter) =>
      filter === 'pending' ? [{ ...question(1, 5), needsClarification }] : [],
    )
    vi.mocked(setQuestionClarification).mockImplementation(async (id, flag) => {
      needsClarification = flag
      return { id, needsClarification }
    })
    await router.push(`/dashboard/${liveRoom.code}`)
    await flushPromises()

    await button('Flag for clarification').trigger('click')
    await flushPromises()
    expect(wrapper.getComponent(StudentQuestionCard).text()).toContain('Needs clarification')
    await button('Clear clarification flag').trigger('click')
    await flushPromises()
    expect(wrapper.getComponent(StudentQuestionCard).text()).not.toContain('Needs clarification')
    expect(vi.mocked(setQuestionClarification).mock.calls).toEqual([[1, true], [1, false]])

    await button('Flag for clarification').trigger('click')
    await flushPromises()
    vi.mocked(getQuestions).mockRejectedValue(new Error('Offline'))
    vi.mocked(answerQuestion).mockResolvedValue({ id: 1, status: 'answered' })
    await button('Mark as Answered').trigger('click')
    await flushPromises()

    const answered = wrapper.getComponent(StudentQuestionCard)
    expect(answered.findAll('button').map((btn) => btn.text())).toEqual(['Delete question'])
    expect(answered.text()).toContain('Answered')
    expect(answered.props('needsClarification')).toBe(false)
    expect(answered.text()).not.toContain('Needs clarification')
    expect(answered.props('votes')).toBe(5)
  })

  describe('Teacher question removal', () => {
    const liveRoom = room(1, 'active')
    const pending = question(1, 5)
    const answered: QuestionItem = { ...question(2, 1), status: 'answered' }

    beforeEach(async () => {
      vi.mocked(getMyRooms).mockResolvedValue([liveRoom])
      vi.mocked(getQuestions).mockImplementation(async (_, filter) =>
        filter === 'pending' ? [pending] : [answered],
      )
      await router.push(`/dashboard/${liveRoom.code}`)
      await flushPromises()
      vi.mocked(getQuestions).mockClear()
    })

    function deleteButton(index = 0) {
      const card = wrapper.findAllComponents(StudentQuestionCard)[index]!
      return card.findAll('button').find((item) => item.text() === 'Delete question')!
    }

    function dialog() {
      return wrapper.get('[role="dialog"]')
    }

    function confirmButton(label = 'Delete question') {
      return dialog().findAll('button').find((item) => item.text() === label)!
    }

    it('shows the selected question and waits for confirmation', async () => {
      await deleteButton().trigger('click')

      expect(dialog().get('h2').text()).toBe('Delete question')
      expect(dialog().text()).toContain(pending.text)
      expect(dialog().text()).toContain('permanently remove this question and its votes')
      expect(confirmButton().text()).toBe('Delete question')
      expect(deleteQuestion).not.toHaveBeenCalled()
    })

    it('cancels the removal without sending a request', async () => {
      await deleteButton().trigger('click')
      await button('Cancel').trigger('click')

      expect(wrapper.find('[role="dialog"]').exists()).toBe(false)
      expect(wrapper.getComponent(StudentQuestionCard).props('question')).toBe(pending.text)
      expect(deleteQuestion).not.toHaveBeenCalled()
    })

    it('removes the confirmed question, refreshes the lists and closes the dialog', async () => {
      vi.mocked(deleteQuestion).mockImplementationOnce(async () => {
        vi.mocked(getQuestions).mockImplementation(async (_, filter) =>
          filter === 'pending' ? [pending] : [],
        )
      })
      await deleteButton(1).trigger('click')
      await confirmButton().trigger('click')
      await flushPromises()

      expect(deleteQuestion).toHaveBeenCalledExactlyOnceWith(answered.id)
      expect(getQuestions).toHaveBeenCalledWith(liveRoom.code, 'pending', expect.any(AbortSignal))
      expect(getQuestions).toHaveBeenCalledWith(liveRoom.code, 'answered', expect.any(AbortSignal))
      expect(wrapper.find('[role="dialog"]').exists()).toBe(false)
      expect(wrapper.findAllComponents(StudentQuestionCard).map((card) => card.props('question')))
        .toEqual([pending.text])
    })

    it.each([
      {
        status: 503,
        message: 'Could not remove the question. Please try again.',
        listRequests: 0,
      },
      {
        status: 409,
        message: 'Could not remove the question due to a conflict. If the session is still active, please try again.',
        listRequests: 2,
      },
    ])('shows HTTP $status inside the dialog and lets the teacher retry', async ({ status, message, listRequests }) => {
      const retry = deferred<void>()
      vi.mocked(deleteQuestion)
        .mockRejectedValueOnce({ isAxiosError: true, response: { status } })
        .mockReturnValueOnce(retry.promise)
      await deleteButton().trigger('click')
      await confirmButton().trigger('click')
      await flushPromises()

      expect(dialog().get('[role="alert"]').text()).toBe(message)
      expect(wrapper.findAll('[role="alert"]')).toHaveLength(1)
      expect(dialog().text()).toContain(pending.text)
      expect(wrapper.getComponent(StudentQuestionCard).props('question')).toBe(pending.text)
      expect(confirmButton().element.disabled).toBe(false)
      expect(getQuestions).toHaveBeenCalledTimes(listRequests)

      await confirmButton().trigger('click')
      expect(dialog().find('[role="alert"]').exists()).toBe(false)
      expect(vi.mocked(deleteQuestion).mock.calls).toEqual([[pending.id], [pending.id]])
      vi.mocked(getQuestions).mockImplementation(async (_, filter) =>
        filter === 'answered' ? [answered] : [],
      )
      retry.resolve(undefined)
      await flushPromises()
      expect(wrapper.find('[role="dialog"]').exists()).toBe(false)
      expect(wrapper.getComponent(StudentQuestionCard).props('question')).toBe(answered.text)
    })

    it('blocks duplicate confirmation and defers live updates while removal is pending', async () => {
      const request = deferred<void>()
      vi.mocked(deleteQuestion).mockReturnValueOnce(request.promise)
      await deleteButton().trigger('click')
      const confirm = confirmButton()
      await Promise.all([confirm.trigger('click'), confirm.trigger('click')])

      expect(confirmButton('Removing...').element.disabled).toBe(true)
      expect(button('Cancel').element.disabled).toBe(true)
      expect(deleteQuestion).toHaveBeenCalledExactlyOnceWith(pending.id)
      vi.mocked(onRoomQuestionsChanged).mock.calls[0]![0]()
      expect(getQuestions).not.toHaveBeenCalled()
      expect(wrapper.getComponent(StudentQuestionCard).props('question')).toBe(pending.text)

      vi.mocked(getQuestions).mockImplementation(async (_, filter) =>
        filter === 'answered' ? [answered] : [],
      )
      request.resolve(undefined)
      await flushPromises()
      expect(getQuestions).toHaveBeenCalledTimes(2)
      expect(wrapper.find('[role="dialog"]').exists()).toBe(false)
      expect(wrapper.getComponent(StudentQuestionCard).props('question')).toBe(answered.text)
    })
  })

  it('disables the end confirmation while pending and lets the teacher retry after a failure', async () => {
    const liveRoom = room(1, 'active')
    let rejectEnd!: (error: Error) => void
    const request = new Promise<void>((_, reject) => {
      rejectEnd = reject
    })
    vi.mocked(getMyRooms).mockResolvedValue([liveRoom])
    vi.mocked(endRoom).mockReturnValue(request)
    await router.push(`/dashboard/${liveRoom.code}`)
    await flushPromises()
    await button('End session').trigger('click')

    const dialog = wrapper.get('[role="dialog"]')
    const confirm = dialog.findAll('button').find((item) => item.text() === 'End session')!
    await confirm.trigger('click')
    await flushPromises()
    expect(endRoom).toHaveBeenCalledExactlyOnceWith(liveRoom.code)
    const pending = button('Ending...')
    expect(pending.element.disabled).toBe(true)
    await pending.trigger('click')
    expect(endRoom).toHaveBeenCalledExactlyOnceWith(liveRoom.code)

    rejectEnd(new Error('Offline'))
    await flushPromises()
    const failedDialog = wrapper.get('[role="dialog"]')
    expect(failedDialog.get('[role="alert"]').text()).toContain('Could not end the session')
    const retry = failedDialog.findAll('button').find((item) => item.text() === 'End session')
    expect(retry?.element.disabled).toBe(false)
    expect(router.currentRoute.value.name).toBe('teacher-dashboard')
    expect(leaveRoomGroup).not.toHaveBeenCalled()
  })

  it('reacts only to the current room ending through SignalR and removes its listeners', async () => {
    const liveRoom = room(1, 'active')
    vi.mocked(getMyRooms).mockResolvedValue([liveRoom])
    await router.push(`/dashboard/${liveRoom.code}`)
    await flushPromises()

    const ended = vi.mocked(onSessionEnded).mock.calls[0]![0]
    ended({ code: otherCode })
    await flushPromises()
    expect(router.currentRoute.value.name).toBe('teacher-dashboard')

    vi.mocked(getMyRooms).mockResolvedValue([room(1, 'ended')])
    ended({ code: liveRoom.code })
    await flushPromises()
    expect(router.currentRoute.value.name).toBe('MyRooms')
    expect(endRoom).not.toHaveBeenCalled()
    expect(stopEnded).toHaveBeenCalledOnce()
    expect(stopRecovery).toHaveBeenCalledOnce()
    expect(stopQuestions).toHaveBeenCalledOnce()
  })
})
