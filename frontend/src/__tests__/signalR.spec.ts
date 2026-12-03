import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { HubConnectionState } from '@microsoft/signalr'

import { api } from '@/services/api'
import { useAuthStore } from '@/stores/auth'

import {
  connect,
  disconnect,
  joinRoomGroup,
  leaveRoomGroup,
  onSessionEnded,
  onRoomRecovery,
  onRoomQuestionsChanged,
  getConnectionState,
  type SessionEndedEvent,
  type RoomRecoveryEvent,
} from '@/services/signalRService'

type EventPayload = SessionEndedEvent | { id: number }
type EventHandler = (event: EventPayload) => void

const withUrl = vi.fn<
  (url: string, options: { accessTokenFactory: () => string }) => void
>()

let hub: ReturnType<typeof createMockConnection>

// Simula o cliente SignalR.
vi.mock('@microsoft/signalr', async (importOriginal) => {
  const actual =
    await importOriginal<typeof import('@microsoft/signalr')>()

  return {
    ...actual,

    HubConnectionBuilder: class {
      withUrl(
        url: string,
        options: { accessTokenFactory: () => string },
      ) {
        withUrl(url, options)
        return this
      }

      withAutomaticReconnect() {
        return this
      }

      configureLogging() {
        return this
      }

      build() {
        return hub
      }
    },
  }
})

// Cria uma ligação simulada.
function createMockConnection() {
  const handlers = new Map<string, Set<EventHandler>>()

  const current = {
    state: HubConnectionState.Disconnected as HubConnectionState,

    start: vi.fn<() => Promise<void>>(async () => {
      current.state = HubConnectionState.Connected
    }),

    stop: vi.fn<() => Promise<void>>(async () => {
      current.state = HubConnectionState.Disconnected
    }),

    invoke: vi
      .fn<(method: string, code: string) => Promise<void>>()
      .mockResolvedValue(undefined),

    on: vi.fn<(event: string, handler: EventHandler) => void>((event, handler) => {
      const registered = handlers.get(event) ?? new Set<EventHandler>()

      registered.add(handler)
      handlers.set(event, registered)
    }),

    off: vi.fn<(event: string, handler?: EventHandler) => void>((event, handler) => {
      if (handler) {
        handlers.get(event)?.delete(handler)
      } else {
        handlers.delete(event)
      }
    }),

    onreconnecting: vi.fn<(callback: () => void) => void>(),

    onreconnected: vi.fn<(callback: () => void) => void>(),

    onclose: vi.fn<(callback: () => void) => void>(),

    // Simula um evento enviado pelo servidor.
    emit(event: string, payload: EventPayload) {
      for (const handler of handlers.get(event) ?? []) {
        handler(payload)
      }
    },
  }

  return current
}

// Simula uma reconexão bem-sucedida.
function simulateReconnect() {
  hub.state = HubConnectionState.Reconnecting
  hub.onreconnecting.mock.calls[0]?.[0]()

  hub.state = HubConnectionState.Connected
  hub.onreconnected.mock.calls[0]?.[0]()
}

const testUser = {
  id: 1,
  name: 'Utilizador Teste',
  email: 'teste@hermes.pt',
}

describe('Serviço SignalR', () => {
  const originalBaseUrl = api.defaults.baseURL

  beforeEach(() => {
    vi.clearAllMocks()

    sessionStorage.clear()
    setActivePinia(createPinia())

    hub = createMockConnection()

    api.defaults.baseURL = 'http://localhost:5187/api'

    useAuthStore().setSession({
      user: testUser,
      token: 'token-teste',
    })
  })

  afterEach(async () => {
    await disconnect()

    api.defaults.baseURL = originalBaseUrl
    sessionStorage.clear()
  })

  it('estabelece uma ligação autenticada', async () => {
    await connect()

    expect(hub.start).toHaveBeenCalledOnce()

    expect(withUrl).toHaveBeenCalledWith(
      'http://localhost:5187/hubs/rooms',
      expect.objectContaining({
        accessTokenFactory: expect.any(Function),
      }),
    )

    const options = withUrl.mock.calls[0]?.[1]

    expect(options?.accessTokenFactory()).toBe('token-teste')

    expect(getConnectionState()).toBe(
      HubConnectionState.Connected,
    )
  })

  it('impede a ligação sem autenticação', async () => {
    useAuthStore().logout()

    await expect(connect()).rejects.toThrow(
      'É necessário estar autenticado.',
    )

    expect(hub.start).not.toHaveBeenCalled()
  })

  it('evita ligações duplicadas', async () => {
    await Promise.all([
      connect(),
      connect(),
      connect(),
    ])

    expect(hub.start).toHaveBeenCalledOnce()
  })

  it('permite tentar novamente após uma falha inicial', async () => {
    hub.start.mockRejectedValueOnce(new Error('Network Error'))

    await expect(connect()).rejects.toThrow('Network Error')

    await connect()

    expect(hub.start).toHaveBeenCalledTimes(2)

    expect(getConnectionState()).toBe(
      HubConnectionState.Connected,
    )
  })

  it('entra no grupo de uma sala', async () => {
    await joinRoomGroup(' 482913 ')

    expect(hub.start).toHaveBeenCalledOnce()

    expect(hub.invoke).toHaveBeenCalledWith(
      'JoinRoom',
      '482913',
    )
  })

  it('propaga os erros de entrada num grupo', async () => {
    hub.invoke.mockRejectedValueOnce(
      new Error('Sem permissões'),
    )

    await expect(
      joinRoomGroup('482913'),
    ).rejects.toThrow('Sem permissões')
  })

  it('sai do grupo de uma sala', async () => {
    await joinRoomGroup('482913')
    await leaveRoomGroup('482913')

    expect(hub.invoke).toHaveBeenCalledWith(
      'LeaveRoom',
      '482913',
    )
  })

  it('notifica alterações e remoções apenas enquanto houver subscrição', async () => {
    const handler = vi.fn<() => void>()
    const stop = onRoomQuestionsChanged(handler)
    await joinRoomGroup('482913')

    hub.emit('QuestionChanged', { id: 1 })
    hub.emit('QuestionRemoved', { id: 1 })
    expect(handler).toHaveBeenCalledTimes(2)

    stop()
    hub.emit('QuestionRemoved', { id: 2 })
    expect(handler).toHaveBeenCalledTimes(2)
  })

  it('recebe o evento SessionEnded', async () => {
    const handler = vi.fn<EventHandler>()

    onSessionEnded(handler)

    await joinRoomGroup('482913')

    hub.emit('SessionEnded', {
      code: '482913',
    })

    await connect()

    expect(handler).toHaveBeenCalledExactlyOnceWith({
        code: '482913',
        })

    expect(hub.invoke).toHaveBeenCalledWith(
      'LeaveRoom',
      '482913',
    )
  })

  it('permite cancelar uma subscrição', async () => {
    const handler = vi.fn<EventHandler>()

    const unsubscribe = onSessionEnded(handler)

    await connect()

    unsubscribe()

    hub.emit('SessionEnded', {
      code: '482913',
    })

    await connect()

    expect(handler).not.toHaveBeenCalled()
  })

  it('recupera os grupos após uma reconexão', async () => {
    await joinRoomGroup('482913')
    await joinRoomGroup('123456')

    hub.invoke.mockClear()

    simulateReconnect()

    await connect()

    expect(hub.invoke).toHaveBeenCalledTimes(2)

    expect(hub.invoke).toHaveBeenCalledWith(
      'JoinRoom',
      '482913',
    )

    expect(hub.invoke).toHaveBeenCalledWith(
      'JoinRoom',
      '123456',
    )
  })

  it('notifica os subscritores após recuperar um grupo', async () => {
    const handler = vi.fn<(event: RoomRecoveryEvent) => void>()

    onRoomRecovery(handler)

    await joinRoomGroup('482913')

    simulateReconnect()

    await connect()

    expect(handler).toHaveBeenCalledWith({
      code: '482913',
      recovered: true,
    })
  })

  it('notifica quando não consegue recuperar um grupo', async () => {
    const handler = vi.fn<(event: RoomRecoveryEvent) => void>()
    const error = new Error('Sessão terminada')

    onRoomRecovery(handler)

    await joinRoomGroup('482913')

    hub.invoke.mockRejectedValueOnce(error)

    simulateReconnect()

    await connect()

    expect(handler).toHaveBeenCalledWith({
      code: '482913',
      recovered: false,
      error,
    })
  })

  it('não recupera grupos dos quais já saiu', async () => {
    await joinRoomGroup('482913')
    await leaveRoomGroup('482913')

    hub.invoke.mockClear()

    simulateReconnect()

    await connect()

    expect(hub.invoke).not.toHaveBeenCalled()
  })

  it('não utiliza o token de outra conta numa ligação antiga', async () => {
    await connect()

    const options = withUrl.mock.calls[0]?.[1]

    useAuthStore().setSession({
      user: {
        ...testUser,
        id: 2,
      },
      token: 'outro-token',
    })

    expect(options?.accessTokenFactory()).toBe('')
  })

  it('encerra a ligação e remove as subscrições', async () => {
    const handler = vi.fn<EventHandler>()

    onSessionEnded(handler)

    await joinRoomGroup('482913')

    await disconnect()

    expect(hub.stop).toHaveBeenCalledOnce()

    expect(getConnectionState()).toBe(
      HubConnectionState.Disconnected,
    )

    hub.emit('SessionEnded', {
      code: '482913',
    })

    expect(handler).not.toHaveBeenCalled()
  })
})
