import { onBeforeUnmount, onMounted, ref } from 'vue'
import type { useRoomQuestions } from './useRoomQuestions'
import {
  joinRoomGroup,
  leaveRoomGroup,
  onRoomQuestionsChanged,
  onRoomRecovery,
  onSessionEnded,
} from '@/services/signalRService'

export function useRoomLiveSync(
  code: string,
  questions: Pick<ReturnType<typeof useRoomQuestions>, 'isLoading' | 'questionsChanged' | 'resyncQuestions'>,
  options: {
    isCurrentRoom: () => boolean
    checkRoom: () => Promise<boolean>
    sessionEnded: () => void
  },
) {
  const { isCurrentRoom, checkRoom, sessionEnded } = options
  const checkingSession = ref(false)
  const connectionError = ref('')
  let groupRequested = false
  let questionChangeDuringSync = false
  let syncInFlight: Promise<void> | undefined
  const unsubscribe: (() => void)[] = []

  async function leaveGroup() {
    if (!groupRequested) return
    groupRequested = false
    await leaveRoomGroup(code).catch(() => {
      console.error('Could not leave the classroom group.')
    })
  }

  async function loadRoom(rejoin: boolean) {
    const authorized = await checkRoom()
    if (!isCurrentRoom()) return

    if (authorized && rejoin) {
      groupRequested = true
      try {
        await joinRoomGroup(code)
      } catch {
        if (isCurrentRoom()) connectionError.value = 'Live updates are unavailable.'
      }
    }

    if (isCurrentRoom() && (authorized || (groupRequested && questionChangeDuringSync))) {
      questionChangeDuringSync = false
      await questions.resyncQuestions()
    }
  }

  async function syncRoom(rejoin: boolean) {
    if (!isCurrentRoom()) return
    if (syncInFlight) return syncInFlight

    checkingSession.value = true
    connectionError.value = ''
    questionChangeDuringSync = false
    syncInFlight = loadRoom(rejoin)
    try {
      await syncInFlight
    } finally {
      syncInFlight = undefined
      checkingSession.value = false
    }
  }

  onMounted(() => {
    unsubscribe.push(
      onSessionEnded((event) => {
        if (event.code !== code || !isCurrentRoom()) return
        // The SignalR service already schedules the group leave.
        groupRequested = false
        sessionEnded()
      }),
      onRoomRecovery(async (event) => {
        if (event.code !== code || !isCurrentRoom()) return
        if (syncInFlight) await syncInFlight
        await syncRoom(!event.recovered)
      }),
      onRoomQuestionsChanged(() => {
        if (!groupRequested || !isCurrentRoom()) return
        if (checkingSession.value && !questions.isLoading.value) questionChangeDuringSync = true
        else questions.questionsChanged()
      }),
    )
    void syncRoom(true)
  })

  onBeforeUnmount(() => {
    for (const stop of unsubscribe) stop()
    void leaveGroup()
  })

  return { checkingSession, connectionError, syncRoom, leaveGroup }
}
