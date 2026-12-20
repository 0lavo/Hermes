import { AxiosError, AxiosHeaders } from 'axios'
import { createPinia, setActivePinia } from 'pinia'
import { describe, expect, it, vi } from 'vitest'
import { api, getRateLimitInfo } from '@/services/api'
import * as authService from '@/services/authService'
import { useAuthStore } from '@/stores/auth'

describe('Cabeçalho de autenticação', () => {
  it('omite o JWT nos pedidos públicos e envia-o em /auth/me', async () => {
    setActivePinia(createPinia())
    const email = 'teste@hermes.pt'
    const auth = useAuthStore()
    auth.setSession({ token: 'jwt-teste', user: { id: 1, name: 'Teste', email } })
    const originalAdapter = api.defaults.adapter
    const adapter = vi.fn<import('axios').AxiosAdapter>(async (config) => ({
      config, data: {}, headers: {}, status: 200, statusText: '',
    }))
    api.defaults.adapter = adapter

    try {
      await authService.login({ email, password: 'password' })
      await authService.register({ email, password: 'password', name: 'Teste' })
      await authService.loginWithGoogle('token-google')
      await authService.requestEmailCode(email)
      await authService.confirmEmail(email, '012345')
      await authService.requestPasswordCode(email)
      await authService.resetPassword(email, '012345', 'nova-password')
      await authService.getCurrentUser()

      expect(adapter.mock.calls.map(([config]) => ({
        path: config.url,
        authorization: config.headers.toJSON().Authorization,
      }))).toEqual([
        { path: '/auth/login', authorization: undefined },
        { path: '/auth/register', authorization: undefined },
        { path: '/auth/google', authorization: undefined },
        { path: '/auth/email/request', authorization: undefined },
        { path: '/auth/email/confirm', authorization: undefined },
        { path: '/auth/password/request', authorization: undefined },
        { path: '/auth/password/reset', authorization: undefined },
        { path: '/auth/me', authorization: 'Bearer jwt-teste' },
      ])
    } finally {
      api.defaults.adapter = originalAdapter
      auth.logout()
    }
  })
})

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
