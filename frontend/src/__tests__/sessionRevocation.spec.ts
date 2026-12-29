import { AxiosError, type InternalAxiosRequestConfig } from 'axios'
import { flushPromises } from '@vue/test-utils'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import router from '@/router'
import { api } from '@/services/api'
import { login } from '@/services/authService'
import { disconnect } from '@/services/signalRService'
import { useAuthStore } from '@/stores/auth'
import { deferred } from './deferred'

vi.mock('@/views/HomeView.vue', () => ({ default: { render: () => null } }))
vi.mock('@/views/HomeHermes.vue', () => ({ default: { render: () => null } }))
vi.mock('@/services/signalRService', async (importOriginal) => ({
  ...await importOriginal<typeof import('@/services/signalRService')>(),
  disconnect: vi.fn<() => Promise<void>>().mockResolvedValue(undefined),
}))

const user = { id: 1, name: 'Teste', email: 'teste@hermes.pt' }
const originalAdapter = api.defaults.adapter

function httpError(config: InternalAxiosRequestConfig, status: number) {
  return new AxiosError(undefined, undefined, config, undefined, {
    config, status, statusText: '', data: {}, headers: {},
  })
}

describe('Revogação de sessões no frontend', () => {
  beforeAll(async () => {
    sessionStorage.clear()
    vi.stubGlobal('localStorage', { getItem: (key: string) => key === 'hermes-theme' ? 'light' : null })
    document.body.innerHTML = '<div id="app"></div>'
    await import('@/main')
    await router.isReady()
  })

  beforeEach(async () => {
    await router.replace('/')
    const auth = useAuthStore()
    auth.logout()
    auth.setSession({ user, token: 'jwt-atual' })
    vi.mocked(disconnect).mockClear()
  })

  afterEach(() => {
    api.defaults.adapter = originalAdapter
  })

  afterAll(() => {
    document.body.innerHTML = ''
    vi.unstubAllGlobals()
  })

  it('limpa o JWT rejeitado, encerra o SignalR e encaminha a rota protegida para o Login', async () => {
    await router.push('/app')
    const request = api.get('/rooms', {
      adapter: async (config) => {
        expect(config.headers.get('Authorization')).toBe('Bearer jwt-atual')
        throw httpError(config, 401)
      },
    })

    await expect(request).rejects.toMatchObject({ response: { status: 401 } })
    await flushPromises()

    expect(useAuthStore().isAuthenticated).toBe(false)
    expect(sessionStorage.getItem('hermes_token')).toBeNull()
    expect(disconnect).toHaveBeenCalledOnce()
    expect(router.currentRoute.value.name).toBe('login')
  })

  it('mantém a rota pública quando a sessão é rejeitada', async () => {
    const request = api.get('/auth/me', { adapter: async (config) => { throw httpError(config, 401) } })

    await expect(request).rejects.toMatchObject({ response: { status: 401 } })
    await flushPromises()

    expect(useAuthStore().token).toBeNull()
    expect(router.currentRoute.value.name).toBe('home')
  })

  it('mantém a nova sessão após o 401 tardio de um pedido autenticado com outro JWT', async () => {
    await router.push('/app')
    const started = deferred<InternalAxiosRequestConfig>()
    const response = deferred<never>()
    const request = api.get('/rooms', {
      adapter: (config) => {
        started.resolve(config)
        return response.promise
      },
    })
    const config = await started.promise
    expect(config.headers.get('Authorization')).toBe('Bearer jwt-atual')

    const newUser = { ...user, id: 2, email: 'outro@hermes.pt' }
    useAuthStore().setSession({ user: newUser, token: 'jwt-novo' })
    vi.mocked(disconnect).mockClear()
    response.reject(httpError(config, 401))

    await expect(request).rejects.toMatchObject({ response: { status: 401 } })
    await flushPromises()

    expect(useAuthStore().user).toEqual(newUser)
    expect(sessionStorage.getItem('hermes_token')).toBe('jwt-novo')
    expect(disconnect).not.toHaveBeenCalled()
    expect(router.currentRoute.value.name).toBe('app-home')
  })

  it.each([
    { path: '/MyRooms', endpoint: '/sessions/985763/archive', name: 'MyRooms' },
    { path: '/rooms/985763/history', endpoint: '/sessions/985763/history', name: 'room-history' },
  ])('mantém a sessão e a rota $name quando a API rejeita o JWT anterior', async ({ path, endpoint, name }) => {
    const started = deferred<InternalAxiosRequestConfig>()
    const response = deferred<never>()
    api.defaults.adapter = async (config) => {
      if (config.url === endpoint) {
        started.resolve(config)
        return response.promise
      }

      const data = config.url === '/sessions'
        ? [{ code: '985763', name: 'Sala de teste', status: 'ended', createdAt: '2026-01-01', lastActivityAt: '2026-01-01' }]
        : []
      return { config, status: 200, statusText: 'OK', data, headers: {} }
    }
    await router.push(path)
    await flushPromises()

    if (name === 'MyRooms') {
      Array.from(document.querySelectorAll('button')).find((button) => button.textContent?.trim() === 'Arquivar')!.click()
      await flushPromises()
      Array.from(document.querySelectorAll<HTMLButtonElement>('[role="dialog"] button')).find((button) => button.textContent?.trim() === 'Arquivar')!.click()
    }
    const config = await started.promise
    expect(config.headers.get('Authorization')).toBe('Bearer jwt-atual')
    useAuthStore().setSession({ user, token: 'jwt-novo' })
    vi.mocked(disconnect).mockClear()

    response.reject(httpError(config, 401))
    await flushPromises()

    expect(useAuthStore().token).toBe('jwt-novo')
    expect(disconnect).not.toHaveBeenCalled()
    expect(router.currentRoute.value.name).toBe(name)
  })

  it('mantém a sessão quando um pedido público de Login devolve 401', async () => {
    api.defaults.adapter = async (config) => {
      expect(config.headers.toJSON().Authorization).toBeUndefined()
      throw httpError(config, 401)
    }

    await expect(login({ email: user.email, password: 'incorreta' })).rejects.toMatchObject({
      response: { status: 401 },
    })

    expect(useAuthStore().token).toBe('jwt-atual')
    expect(disconnect).not.toHaveBeenCalled()
  })

  it.each([undefined, 503])('mantém a rota e a sessão após uma falha transitória (%s)', async (status) => {
    await router.push('/app')
    const request = api.get('/rooms', {
      adapter: async (config) => {
        throw status ? httpError(config, status) : new AxiosError('Network Error', AxiosError.ERR_NETWORK, config)
      },
    })

    await expect(request).rejects.toBeInstanceOf(AxiosError)
    expect(useAuthStore().isAuthenticated).toBe(true)
    expect(router.currentRoute.value.name).toBe('app-home')
    expect(disconnect).not.toHaveBeenCalled()
  })
})
