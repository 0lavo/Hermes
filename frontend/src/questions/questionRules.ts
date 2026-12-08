export const QUESTION_MAX_LENGTH = 500

interface RankedQuestion {
  id: number
  status: 'pending' | 'answered'
  votes: number
  createdAt: string
}

export function compareQuestions(a: RankedQuestion, b: RankedQuestion): number {
  return (
    Number(a.status === 'answered') - Number(b.status === 'answered') ||
    b.votes - a.votes ||
    Date.parse(a.createdAt) - Date.parse(b.createdAt) ||
    a.id - b.id
  )
}
