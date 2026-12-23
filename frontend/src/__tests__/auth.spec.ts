
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { AxiosError } from 'axios'
import { deferred } from './deferred'

import router from '@/router'
import { useAuthStore } from '@/stores/auth'
import { getCurrentUser } from '@/services/authService'

// Simulamos a resposta da API, sem precisar do backend
vi.mock('@/services/authService', () => ({
  getCurrentUser: vi.fn<typeof getCurrentUser>(),
}))

const testUser = {
  id: 1,
  name: 'Utilizador Teste',
  email: 'teste@hermes.pt',
}

describe('Store de autenticação', () => {
  beforeEach(() => {
    sessionStorage.clear()
    setActivePinia(createPinia())
    vi.clearAllMocks()
  })

  it('guarda a sessão após o login', () => {
    const auth = useAuthStore()

    auth.setSession({
      user: testUser,
      token: 'token-teste',
    })

    expect(auth.isAuthenticated).toBe(true)
    expect(auth.user?.name).toBe('Utilizador Teste')
    expect(sessionStorage.getItem('hermes_token')).toBe('token-teste')
  })

  it('remove a sessão ao fazer logout', () => {
    const auth = useAuthStore()

    auth.setSession({
      user: testUser,
      token: 'token-teste',
    })

    auth.logout()

    expect(auth.isAuthenticated).toBe(false)
    expect(auth.token).toBeNull()
    expect(auth.user).toBeNull()
    expect(sessionStorage.getItem('hermes_token')).toBeNull()
  })

  it('recupera uma sessão válida ao carregar diretamente o dashboard', async () => {
    sessionStorage.setItem('hermes_token', 'token-guardado')

    const auth = useAuthStore()

    vi.mocked(getCurrentUser).mockResolvedValue(testUser)

    await router.push('/dashboard/482913')

    expect(getCurrentUser).toHaveBeenCalledOnce()
    expect(auth.user).toEqual(testUser)
    expect(auth.isAuthenticated).toBe(true)
    expect(router.currentRoute.value.name).toBe('teacher-dashboard')
  })

  it('termina a sessão quando o backend devolve 401', async () => {
    sessionStorage.setItem('hermes_token', 'token-invalido')

    const auth = useAuthStore()

    const error = Object.assign(new AxiosError('Unauthorized'), {
      response: { status: 401 },
    })

    vi.mocked(getCurrentUser).mockRejectedValue(error)

    await auth.restoreSession()

    expect(auth.isAuthenticated).toBe(false)
    expect(auth.token).toBeNull()
    expect(sessionStorage.getItem('hermes_token')).toBeNull()
  })

  it('mantém o token quando existe um erro de rede', async () => {
    sessionStorage.setItem('hermes_token', 'token-guardado')

    const auth = useAuthStore()

    vi.mocked(getCurrentUser).mockRejectedValue(
      new Error('Network Error'),
    )

    await auth.restoreSession()

    expect(auth.isAuthenticated).toBe(false)
    expect(auth.token).toBe('token-guardado')
    expect(sessionStorage.getItem('hermes_token')).toBe('token-guardado')
  })

  it.each([200, 401])('ignora um restauro tardio (%i) depois de iniciar outra sessão', async (status) => {
    sessionStorage.setItem('hermes_token', 'token-antigo')
    const auth = useAuthStore()
    const response = deferred<typeof testUser>()
    vi.mocked(getCurrentUser).mockReturnValueOnce(response.promise)

    const restoring = auth.restoreSession()
    expect(getCurrentUser).toHaveBeenCalledWith('token-antigo')
    const newUser = { ...testUser, id: 2, email: 'outro@hermes.pt' }
    auth.setSession({ token: 'token-novo', user: newUser })

    if (status === 200) response.resolve(testUser)
    else response.reject(Object.assign(new AxiosError('Unauthorized'), { response: { status } }))
    await restoring

    expect(auth.user).toEqual(newUser)
    expect(auth.token).toBe('token-novo')
    expect(sessionStorage.getItem('hermes_token')).toBe('token-novo')
  })

  it('partilha pedidos de validação e ignora uma resposta após o logout', async () => {
    sessionStorage.setItem('hermes_token', 'token-guardado')
    const auth = useAuthStore()
    const response = deferred<typeof testUser>()
    vi.mocked(getCurrentUser).mockReturnValueOnce(response.promise)

    const restoring = auth.restoreSession()
    const validating = auth.revalidateSession()
    expect(getCurrentUser).toHaveBeenCalledOnce()
    auth.logout()
    response.resolve(testUser)
    await Promise.all([restoring, validating])

    expect(auth.user).toBeNull()
    expect(auth.token).toBeNull()
    expect(sessionStorage.getItem('hermes_token')).toBeNull()
  })
})
