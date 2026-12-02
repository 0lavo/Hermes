import { useRouter } from 'vue-router'

export function useStudentRoomNavigation() {
  const router = useRouter()

  function enterStudentRoom({ code, anonymous }: { code: string; anonymous: boolean }) {
    return router.push({
      name: 'student-room',
      params: { code },
      state: { studentRoomCode: code, studentRoomAnonymous: anonymous },
    })
  }

  return { enterStudentRoom }
}
