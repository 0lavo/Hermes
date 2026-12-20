import {
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
  type HubConnection,
} from '@microsoft/signalr'

import { api } from './api'
import type { Question } from './questionService'
import { useAuthStore } from '@/stores/auth'

export interface SessionEndedEvent {
  code: string
}

type SessionEndedHandler = (event: SessionEndedEvent) => void

export type RoomRecoveryEvent =
  | { code: string; recovered: true }
  | { code: string; recovered: false; error: unknown }

type RoomRecoveryHandler = (
  event: RoomRecoveryEvent,
) => void | Promise<void>

let connection: HubConnection | null = null
let pendingOperation: Promise<void> = Promise.resolve()

const joinedRooms = new Set<string>()
const sessionEndedHandlers = new Set<SessionEndedHandler>()
const roomRecoveryHandlers = new Set<RoomRecoveryHandler>()
const questionHandlers = new Set<() => void>()

let needsRecovery = false
let recoveryVersion = 0
let sessionVersion = 0

// Obtém o endereço do Hub.
function getHubUrl(): string {
  const apiBaseUrl = api.defaults.baseURL ?? '/api'

  const backendUrl = apiBaseUrl
    .replace(/\/+$/, '')
    .replace(/\/api$/, '')

  return `${backendUrl}/hubs/rooms`
}

// Configura a ligação SignalR.
function createRoomConnection(): HubConnection {
  const auth = useAuthStore()
  const token = auth.token

  const current = new HubConnectionBuilder()
    .withUrl(getHubUrl(), {
      accessTokenFactory: () =>
        auth.token === token ? (auth.token ?? '') : '',
    })
    .withAutomaticReconnect()
    .configureLogging(LogLevel.Warning)
    .build()

  function handleConnectionLoss() {
    if (connection !== current || !token || auth.token !== token) return

    needsRecovery = true
    recoveryVersion++
    // O SignalR também fecha por falhas de transporte. Confirmar a sessão via REST.
    void auth.revalidateSession()
  }

  current.onreconnecting(handleConnectionLoss)

  current.onreconnected(() => {
    if (connection !== current) return

    void enqueueOperation(async () => {
      if (connection !== current) return

      await restoreRoomGroups(current)
    }).catch(() => {
      console.error('Erro ao recuperar os grupos SignalR.')
    })
  })

  current.onclose(handleConnectionLoss)

  current.on('SessionEnded', (event: SessionEndedEvent) => {
    if (connection !== current) return

    void enqueueOperation(async () => {
      if (connection !== current) return

      await leaveGroup(event.code)
    }).catch(() => {
      console.error('Erro ao sair do grupo SignalR.')
    })
  })

  for (const handler of sessionEndedHandlers) {
    current.on('SessionEnded', handler)
  }

  // The backend sends these payloads to the room group without its code or votedByMe.
  function notifyQuestionsChanged() {
    if (connection !== current) return
    for (const handler of questionHandlers) handler()
  }

  current.on('QuestionChanged', (_question: Question) => notifyQuestionsChanged())
  current.on('QuestionRemoved', (_event: { id: number }) => notifyQuestionsChanged())

  return current
}

// Executa as operações sequencialmente.
function enqueueOperation(
  operation: () => Promise<void>,
): Promise<void> {
  const version = sessionVersion

  const result = pendingOperation.then(() => {
    if (version !== sessionVersion) {
      throw new Error('A sessão foi alterada.')
    }

    return operation()
  })

  pendingOperation = result.catch(() => undefined)

  return result
}

// Garante uma ligação ativa.
async function ensureConnected(): Promise<HubConnection> {
  const auth = useAuthStore()

  if (!auth.isAuthenticated) {
    throw new Error('É necessário estar autenticado.')
  }

  const current = (connection ??= createRoomConnection())

  if (current.state === HubConnectionState.Disconnected) {
    const token = auth.token
    try {
      await current.start()
    } catch (error) {
      // Uma negociação inicial rejeitada pode chegar sem o estado HTTP original.
      if (connection === current && token && auth.token === token) {
        void auth.revalidateSession()
      }
      throw error
    }
  } else if (current.state !== HubConnectionState.Connected) {
    throw new Error('A ligação SignalR está em transição.')
  }

  await restoreRoomGroups(current)

  if (
    connection !== current ||
    current.state !== HubConnectionState.Connected ||
    !auth.isAuthenticated
  ) {
    throw new Error('A ligação SignalR deixou de estar disponível.')
  }

  return current
}

// Estabelece a ligação ao servidor.
export function connect(): Promise<void> {
  return enqueueOperation(async () => {
    await ensureConnected()
  })
}

// Encerra a ligação e limpa os recursos.
export function disconnect(): Promise<void> {
  sessionVersion++
  recoveryVersion++
  needsRecovery = false

  joinedRooms.clear()
  sessionEndedHandlers.clear()
  roomRecoveryHandlers.clear()
  questionHandlers.clear()

  const current = connection
  connection = null

  current?.off('SessionEnded')
  current?.off('QuestionChanged')
  current?.off('QuestionRemoved')

  const stopping = current?.stop() ?? Promise.resolve()

  const result = Promise.all([
    pendingOperation,
    stopping,
  ]).then(() => undefined)

  pendingOperation = result.catch(() => undefined)

  return result
}

// Entra no grupo de uma sala.
export function joinRoomGroup(code: string): Promise<void> {
  return enqueueOperation(async () => {
    const normalizedCode = code.trim()

    const current = await ensureConnected()
    if (joinedRooms.has(normalizedCode)) return

    await current.invoke('JoinRoom', normalizedCode)

    if (
      connection !== current ||
      current.state !== HubConnectionState.Connected
    ) {
      throw new Error('A ligação SignalR deixou de estar disponível.')
    }

    joinedRooms.add(normalizedCode)
  })
}

// Remove a associação a um grupo.
async function leaveGroup(code: string): Promise<void> {
  const normalizedCode = code.trim()

  joinedRooms.delete(normalizedCode)

  if (connection?.state === HubConnectionState.Connected) {
    await connection.invoke('LeaveRoom', normalizedCode)
  }
}

// Agenda a saída de um grupo.
export function leaveRoomGroup(code: string): Promise<void> {
  return enqueueOperation(() => leaveGroup(code))
}

// Subscreve o encerramento de sessões.
export function onSessionEnded(
  handler: SessionEndedHandler,
): () => void {
  const version = sessionVersion

  if (!sessionEndedHandlers.has(handler)) {
    sessionEndedHandlers.add(handler)
    connection?.on('SessionEnded', handler)
  }

  return () => {
    if (version !== sessionVersion) return

    sessionEndedHandlers.delete(handler)
    connection?.off('SessionEnded', handler)
  }
}

// Notifica os subscritores da recuperação.
function notifyRoomRecovery(event: RoomRecoveryEvent): void {
  const version = recoveryVersion

  for (const handler of roomRecoveryHandlers) {
    void Promise.resolve()
      .then(() => {
        if (
          recoveryVersion === version &&
          roomRecoveryHandlers.has(handler)
        ) {
          return handler(event)
        }
      })
      .catch(() => {
        console.error('Erro ao ressincronizar a sala.')
      })
  }
}

// Recupera os grupos após uma reconexão.
async function restoreRoomGroups(
  current: HubConnection,
): Promise<void> {
  if (!needsRecovery) return

  const version = recoveryVersion

  // Confirma se a recuperação continua válida.
  const canRecover = () =>
    connection === current &&
    current.state === HubConnectionState.Connected &&
    recoveryVersion === version &&
    useAuthStore().isAuthenticated

  for (const code of joinedRooms) {
    if (!canRecover()) return

    try {
      await current.invoke('JoinRoom', code)

      if (!canRecover()) return

      notifyRoomRecovery({
        code,
        recovered: true,
      })
    } catch (error) {
      if (!canRecover()) return

      joinedRooms.delete(code)

      notifyRoomRecovery({
        code,
        recovered: false,
        error,
      })
    }
  }

  if (canRecover()) {
    needsRecovery = false
  }
}

// Subscreve os resultados da recuperação.
export function onRoomRecovery(
  handler: RoomRecoveryHandler,
): () => void {
  const version = sessionVersion

  roomRecoveryHandlers.add(handler)

  return () => {
    if (version !== sessionVersion) return

    roomRecoveryHandlers.delete(handler)
  }
}

export function onRoomQuestionsChanged(handler: () => void): () => void {
  const version = sessionVersion
  questionHandlers.add(handler)

  return () => {
    if (version === sessionVersion) questionHandlers.delete(handler)
  }
}

// Obtém o estado atual da ligação.
export function getConnectionState(): HubConnectionState {
  return connection?.state ?? HubConnectionState.Disconnected
}
