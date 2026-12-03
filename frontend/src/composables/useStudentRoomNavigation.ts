import { useRouter } from 'vue-router'

export function useStudentRoomNavigation() {
  const router = useRouter()

  function enterStudentRoom({ code }: { code: string }) {
    return router.push({
      name: 'student-room',
      params: { code },
    })
  }

  return { enterStudentRoom }
}
