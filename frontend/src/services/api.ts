import axios, { AxiosError } from 'axios'
import { useAuthStore } from '../stores/auth'

export interface RateLimitErrorInfo {
  isRateLimited: boolean
  retryAfterSeconds: number | null
  userMessage: string
}

export const api = axios.create({
  baseURL: import.meta.env.VITE_API_BASE_URL || '/api',
  timeout: 10000,
})

api.interceptors.request.use((config) => {
  // Preserva o JWT explícito de /auth/me ou a opção false dos pedidos públicos.
  if (config.headers.has('Authorization')) return config

  const auth = useAuthStore()

  if (auth.token) {
    config.headers.set('Authorization', `Bearer ${auth.token}`)
  }

  return config
})

function parseRetryAfter(headerValue: unknown): number | null {
  if (typeof headerValue !== 'string' && typeof headerValue !== 'number') {
    return null
  }

  const seconds = Number(headerValue)
  if (Number.isFinite(seconds) && seconds > 0) {
    return Math.ceil(seconds)
  }

  const dateMs = Date.parse(String(headerValue))
  if (!Number.isNaN(dateMs)) {
    const diffSeconds = Math.ceil((dateMs - Date.now()) / 1000)
    return diffSeconds > 0 ? diffSeconds : null
  }

  return null
}

export function getRateLimitInfo(error: unknown): RateLimitErrorInfo | null {
  if (!axios.isAxiosError(error) || error.response?.status !== 429) {
    return null
  }

  const retryAfterSeconds = parseRetryAfter(error.response.headers?.['retry-after'])
  const serverMessage =
    typeof error.response.data === 'object' &&
    error.response.data !== null &&
    'message' in error.response.data &&
    typeof (error.response.data as { message?: unknown }).message === 'string'
      ? (error.response.data as { message: string }).message
      : null

  const retryMessage = retryAfterSeconds
    ? `Aguarda ${retryAfterSeconds}s e tenta novamente.`
    : 'Aguarda um momento e tenta novamente.'
  const message = serverMessage || 'Demasiados pedidos.'
  // The response interceptor and its callers can format the same error.
  const userMessage = (retryAfterSeconds || !serverMessage) && !message.endsWith(retryMessage)
    ? `${message} ${retryMessage}`
    : message

  return {
    isRateLimited: true,
    retryAfterSeconds,
    userMessage,
  }
}

api.interceptors.response.use(
  (response) => response,
  (error: AxiosError) => {
    if (error.response?.status === 401) {
      const authorization = error.config?.headers.get('Authorization')
      if (typeof authorization === 'string' && authorization.startsWith('Bearer ')) {
        useAuthStore().invalidateSession(authorization.slice('Bearer '.length))
      }
    }

    const rateLimit = getRateLimitInfo(error)

    if (rateLimit && error.response) {
      const currentData =
        typeof error.response.data === 'object' && error.response.data !== null
          ? error.response.data
          : {}

      error.response.data = {
        ...currentData,
        message: rateLimit.userMessage,
        retryAfterSeconds: rateLimit.retryAfterSeconds,
      }
    }

    return Promise.reject(error)
  },
)
