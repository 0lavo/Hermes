import { defineStore } from 'pinia'
import { reactive } from 'vue'

export const useRoomActivityStore = defineStore('roomActivity', () => {
  const activityByCode = reactive(new Map<string, { timestamp: number; order: number }>())
  let order = 0

  function recordActivity(code: string, timestamp = Date.now()) {
    activityByCode.set(code, { timestamp, order: ++order })
  }

  return { activityByCode, recordActivity }
})
