import { AxiosError, AxiosHeaders } from 'axios'
import { createPinia, setActivePinia } from 'pinia'
import { describe, expect, it } from 'vitest'
import { api, getRateLimitInfo } from '@/services/api'

describe('API rate limit messages', () => {
  it.each([
    ['30', 'Limite de pedidos atingido. Aguarda 30s e tenta novamente.'],
    [undefined, 'Limite de pedidos atingido.'],
  ])('preserves the server message with Retry-After %s', async (retryAfter, message) => {
    setActivePinia(createPinia())
    const request = api.get('/rate-limited', {
      adapter: async (config) => {
        const headers = new AxiosHeaders()
        if (retryAfter) headers.set('retry-after', retryAfter)
        const response = {
          config,
          data: { message: 'Limite de pedidos atingido.' },
          headers,
          status: 429,
          statusText: 'Too Many Requests',
        }
        throw new AxiosError(undefined, AxiosError.ERR_BAD_REQUEST, config, undefined, response)
      },
    })

    await expect(request).rejects.toMatchObject({
      response: { status: 429, data: { message } },
    })
    const error: unknown = await request.catch((reason: unknown) => reason)
    expect(getRateLimitInfo(error)?.userMessage).toBe(message)
  })
})
