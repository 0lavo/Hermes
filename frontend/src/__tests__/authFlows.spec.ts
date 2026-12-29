import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils'
import { AxiosError, type AxiosResponse, type InternalAxiosRequestConfig } from 'axios'
import { createPinia, setActivePinia } from 'pinia'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from '@/App.vue'
import GoogleLoginButton from '@/components/auth/GoogleLoginButton.vue'
import router from '@/router'
import { setLanguage } from '@/i18n'
import { api } from '@/services/api'
import { useAuthStore } from '@/stores/auth'

vi.mock('@/views/MyRooms.vue', () => ({ default: { render: () => null } }))

enableAutoUnmount(afterEach)

const email = 'teste@hermes.pt'
const password = 'uma-password'
const otp = '012345'
const issuedMessage = 'Se o e-mail existir, receberás um código.'
const requestNotice = 'Pedido recebido. Consulta a tua caixa de correio para veres se recebeste um código.'
const user = { id: 1, name: 'Utilizador Teste', email }
const adapter = vi.fn<(config: InternalAxiosRequestConfig) => Promise<AxiosResponse>>()
const defaultAdapter = api.defaults.adapter
const writeLocalStorage = vi.fn<Storage['setItem']>()
let pinia: ReturnType<typeof createPinia>

function respond(status: number, data: object, headers = {}) {
  adapter.mockImplementationOnce(async (config) => {
    const response = { status, data, headers, config, statusText: '' }
    if (status >= 400) throw new AxiosError(undefined, undefined, config, undefined, response)
    return response
  })
}

function bodyAt(index: number) {
  return JSON.parse(adapter.mock.calls[index]?.[0].data)
}

function expectNoStoredCredentials() {
  expect(sessionStorage.getItem('hermes_token')).toBeNull()
  const entries = Array.from({ length: sessionStorage.length }, (_, index) => {
    const key = sessionStorage.key(index)
    return key ? { key, value: sessionStorage.getItem(key) } : null
  })
  expect(JSON.stringify(entries)).not.toContain(otp)
  expect(JSON.stringify(entries)).not.toContain(password)
  expect(writeLocalStorage).not.toHaveBeenCalled()
}

async function open(path: string) {
  await router.push(path)
  return mount(App, { attachTo: document.body, global: { plugins: [pinia, router] } })
}

function button(wrapper: Awaited<ReturnType<typeof open>>, text: string) {
  const match = wrapper.findAll('button').find((candidate) => candidate.text() === text)
  if (!match) throw new Error(`Botão em falta: ${text}`)
  return match
}

async function submit(wrapper: Awaited<ReturnType<typeof open>>) {
  await wrapper.get('form').trigger('submit')
  await flushPromises()
}

async function requestPasswordCode(wrapper: Awaited<ReturnType<typeof open>>) {
  respond(202, { message: issuedMessage })
  await wrapper.get('input[type="email"]').setValue(email)
  await submit(wrapper)
}

beforeEach(() => {
  sessionStorage.clear()
  writeLocalStorage.mockClear()
  vi.stubGlobal('localStorage', { setItem: writeLocalStorage })
  pinia = createPinia()
  setActivePinia(pinia)
  adapter.mockReset()
  api.defaults.adapter = adapter
})

afterEach(() => {
  api.defaults.adapter = defaultAdapter
  document.documentElement.classList.remove('dark')
  vi.unstubAllGlobals()
  vi.unstubAllEnvs()
  vi.useRealTimers()
})

it('alterna PT e EN no login sem perder a palavra-passe introduzida', async () => {
  const wrapper = await open('/login')
  const input = wrapper.get<HTMLInputElement>('[autocomplete="current-password"]')
  const eye = wrapper.get('button[aria-label="Mostrar palavra-passe"]')
  const selector = wrapper.get('select[aria-label="Idioma"]')

  try {
    expect(document.documentElement.lang).toBe('pt-PT')
    await input.setValue(password)
    expect(input.attributes('type')).toBe('password')
    await eye.trigger('click')
    expect(input.attributes('type')).toBe('text')
    expect(eye.attributes('aria-label')).toBe('Ocultar palavra-passe')

    await selector.setValue('en')
    expect(document.documentElement.lang).toBe('en-GB')
    expect(writeLocalStorage).toHaveBeenLastCalledWith('hermes-language', 'en')
    expect(wrapper.get('h1').text()).toBe('Sign in')
    expect(eye.attributes('aria-label')).toBe('Hide password')
    expect(input.element.value).toBe(password)

    await eye.trigger('click')
    expect(input.attributes('type')).toBe('password')
    expect(eye.attributes('aria-label')).toBe('Show password')
    expect(adapter).not.toHaveBeenCalled()

    await selector.setValue('pt')
    expect(wrapper.get('h1').text()).toBe('Iniciar sessão')
  } finally {
    setLanguage('pt')
  }
})

describe('Confirmação de e-mail', () => {
  it('encaminha o registo para confirmação e mantém as rotas privadas bloqueadas', async () => {
    const wrapper = await open('/register')
    respond(201, { message: 'Conta criada. Confirma o teu e-mail para entrares.' })
    await wrapper.get('[autocomplete="name"]').setValue(user.name)
    await wrapper.get('[autocomplete="email"]').setValue(email)
    for (const input of wrapper.findAll('[autocomplete="new-password"]')) {
      await input.setValue(password)
    }
    await submit(wrapper)

    expect(router.currentRoute.value.path).toBe('/verify-email')
    expect(wrapper.text()).toContain(email)
    expect(wrapper.get('[role="status"]').text()).toContain('Conta criada.')
    expect(button(wrapper, 'Pedir código em 60s').attributes('disabled')).toBeDefined()
    expect(adapter).toHaveBeenCalledOnce()
    expect(useAuthStore().isAuthenticated).toBe(false)
    expect(useAuthStore().pendingEmailConfirmation).toBeNull()
    expect(sessionStorage.getItem('hermes_token')).toBeNull()

    await router.push('/app')
    expect(router.currentRoute.value.name).toBe('login')
  })

  it('encaminha o 403 do login, permite pedir o código e regressa ao login após confirmar', async () => {
    const wrapper = await open('/login')
    respond(403, { message: 'Confirma o teu e-mail antes de entrar.' })
    await wrapper.get('[autocomplete="email"]').setValue(email)
    await wrapper.get('[autocomplete="current-password"]').setValue(password)
    await submit(wrapper)

    expect(adapter).toHaveBeenCalledOnce()
    expect(router.currentRoute.value.path).toBe('/verify-email')
    expect(router.currentRoute.value.fullPath).not.toContain(email)
    respond(202, { message: issuedMessage })
    await button(wrapper, 'Pedir código').trigger('click')
    await flushPromises()
    expect(adapter.mock.calls[1]?.[0].url).toBe('/auth/email/request')
    expect(bodyAt(1)).toEqual({ email })
    expect(wrapper.get('[role="status"]').text()).toBe(requestNotice)

    respond(200, { message: 'E-mail confirmado. Já podes entrar.' })
    await wrapper.get('[autocomplete="one-time-code"]').setValue(otp)
    await submit(wrapper)
    expect(adapter.mock.calls[2]?.[0].url).toBe('/auth/email/confirm')
    expect(bodyAt(2)).toEqual({ email, code: otp })
    expect(router.currentRoute.value.name).toBe('login')
    expect(wrapper.get('[role="status"]').text()).toContain('E-mail confirmado.')
    expect(useAuthStore().isAuthenticated).toBe(false)
  })

  it('permite usar um código já recebido ao abrir diretamente a vista', async () => {
    const wrapper = await open('/verify-email')
    expect(wrapper.text()).toContain('10 minutos')
    expect(wrapper.text()).toContain('60 segundos')
    expect(wrapper.text()).toContain('código mais recente')
    await wrapper.get('[autocomplete="email"]').setValue(email)
    const code = wrapper.get('[autocomplete="one-time-code"]')
    expect(code.attributes('type')).toBe('text')
    expect(code.attributes('inputmode')).toBe('numeric')

    await code.setValue('01234a')
    await submit(wrapper)
    expect(code.attributes('aria-invalid')).toBe('true')
    expect(document.activeElement).toBe(code.element)
    expect(adapter).not.toHaveBeenCalled()

    respond(400, { message: 'Código inválido ou expirado.' })
    await code.setValue(otp)
    await submit(wrapper)
    expect(wrapper.text()).toContain('Código inválido ou expirado.')
    expect(wrapper.get('[role="alert"]').text()).toContain('pede outro')
    expect(wrapper.get<HTMLInputElement>('[autocomplete="one-time-code"]').element.value).toBe('')
    expect(router.currentRoute.value.name).toBe('verify-email')
  })

  it('bloqueia a verificação durante o Retry-After de tentativas acumuladas', async () => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] })
    const wrapper = await open('/verify-email')
    await wrapper.get('[autocomplete="email"]').setValue(email)
    await wrapper.get('[autocomplete="one-time-code"]').setValue(otp)

    respond(429, { message: 'Demasiados pedidos.' }, { 'retry-after': '5' })
    await submit(wrapper)
    expect(button(wrapper, 'Aguarda 5s').attributes('disabled')).toBeDefined()
    await submit(wrapper)
    expect(adapter).toHaveBeenCalledOnce()

    await vi.advanceTimersByTimeAsync(5000)
    respond(200, { message: 'E-mail confirmado.' })
    await wrapper.get('[autocomplete="one-time-code"]').setValue(otp)
    await submit(wrapper)
    expect(router.currentRoute.value.name).toBe('login')
  })
})

describe('Recuperação de palavra-passe', () => {
  it('apresenta o 202 genérico e valida o código e ambas as palavras-passe antes do reset', async () => {
    const wrapper = await open('/login')
    await wrapper.get('a[href="/forgot-password"]').trigger('click')
    await flushPromises()
    await requestPasswordCode(wrapper)

    expect(wrapper.get('[role="status"]').text()).toBe(requestNotice)
    expect(wrapper.text()).toContain('10 minutos')
    expect(wrapper.text()).toContain('60 segundos')
    expect(wrapper.text()).toContain('código mais recente')
    expect(adapter.mock.calls[0]?.[0].url).toBe('/auth/password/request')
    const [newPassword, confirmation] = wrapper.findAll('[autocomplete="new-password"]')
    await wrapper.get('[autocomplete="one-time-code"]').setValue(otp)
    await newPassword!.setValue('curta')
    await confirmation!.setValue('diferente')
    await submit(wrapper)
    expect(wrapper.text()).toContain('entre 8 e 100 caracteres')
    expect(wrapper.text()).toContain('As palavras-passe não coincidem.')
    expect(adapter).toHaveBeenCalledOnce()

    respond(200, { message: 'Palavra-passe redefinida.' })
    await newPassword!.setValue(password)
    await confirmation!.setValue(password)
    await submit(wrapper)
    expect(adapter.mock.calls[1]?.[0].url).toBe('/auth/password/reset')
    expect(bodyAt(1)).toEqual({ email, code: otp, newPassword: password })
    expect(router.currentRoute.value.path).toBe('/login')
    expect(wrapper.get('[role="status"]').text()).toBe('Palavra-passe redefinida.')
    expectNoStoredCredentials()
    expect(useAuthStore().isAuthenticated).toBe(false)
  })

  it('respeita o intervalo de reenvio e o Retry-After', async () => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] })
    const wrapper = await open('/forgot-password')
    await requestPasswordCode(wrapper)
    expect(button(wrapper, 'Pedir código em 60s').attributes('disabled')).toBeDefined()
    await vi.advanceTimersByTimeAsync(60_000)

    const code = wrapper.get<HTMLInputElement>('[autocomplete="one-time-code"]')
    const passwords = wrapper.findAll<HTMLInputElement>('[autocomplete="new-password"]')
    for (const input of [code, ...passwords]) await input.setValue(input === code ? otp : password)

    respond(429, { message: 'Demasiados pedidos.' }, { 'retry-after': '5' })
    await button(wrapper, 'Reenviar código').trigger('click')
    await flushPromises()
    expect(wrapper.get('[role="alert"]').text()).toContain('Aguarda 5s')
    expect(button(wrapper, 'Pedir código em 5s').attributes('disabled')).toBeDefined()
    expect(wrapper.get('[role="status"]').text()).toBe('')
    for (const input of [code, ...passwords]) expect(input.element.value).toBe('')

    await vi.advanceTimersByTimeAsync(5000)
    for (const input of [code, ...passwords]) await input.setValue(input === code ? otp : password)
    respond(202, { message: issuedMessage })
    await button(wrapper, 'Reenviar código').trigger('click')
    await flushPromises()
    expect(adapter).toHaveBeenCalledTimes(3)
    expect(wrapper.get('[role="status"]').text()).toBe(requestNotice)
    expect(wrapper.find('[role="alert"]').exists()).toBe(false)
    for (const input of [code, ...passwords]) expect(input.element.value).toBe('')
  })

  it('distingue erros de validação da API e indisponibilidade, permitindo repetir', async () => {
    const wrapper = await open('/forgot-password')
    await wrapper.get('[autocomplete="email"]').setValue(email)
    respond(400, { errors: { Email: ['Verifica o endereço.'] } })
    await submit(wrapper)
    expect(wrapper.text()).toContain('Verifica o endereço.')
    expect(wrapper.find('[autocomplete="one-time-code"]').exists()).toBe(false)

    respond(503, {})
    await submit(wrapper)
    expect(wrapper.get('[role="alert"]').text()).toContain('Não foi possível pedir o código.')
    await requestPasswordCode(wrapper)
    expect(wrapper.get('[role="status"]').text()).toBe(requestNotice)
  })

  it('limpa o código e ambas as palavras-passe após falhar o reset', async () => {
    const wrapper = await open('/forgot-password')
    await requestPasswordCode(wrapper)
    const code = wrapper.get<HTMLInputElement>('[autocomplete="one-time-code"]')
    const passwords = wrapper.findAll<HTMLInputElement>('[autocomplete="new-password"]')
    await code.setValue(otp)
    for (const input of passwords) await input.setValue(password)

    respond(400, { message: 'Código inválido ou expirado.' })
    await submit(wrapper)
    expect(code.attributes('aria-invalid')).toBe('true')
    expect(document.activeElement).toBe(code.element)
    for (const input of [code, ...passwords]) expect(input.element.value).toBe('')
    expectNoStoredCredentials()
  })

  it('limpa o código e a palavra-passe ao mudar o e-mail', async () => {
    const wrapper = await open('/forgot-password')
    await requestPasswordCode(wrapper)
    await wrapper.get('[autocomplete="one-time-code"]').setValue(otp)
    for (const input of wrapper.findAll('[autocomplete="new-password"]')) {
      await input.setValue(password)
    }

    await button(wrapper, 'Alterar e-mail').trigger('click')
    await requestPasswordCode(wrapper)

    expect(wrapper.get<HTMLInputElement>('[autocomplete="one-time-code"]').element.value).toBe('')
    for (const input of wrapper.findAll<HTMLInputElement>('[autocomplete="new-password"]')) {
      expect(input.element.value).toBe('')
    }
  })

  it('impede submissões em paralelo e ignora uma resposta após abandonar o formulário', async () => {
    const wrapper = await open('/forgot-password')
    await requestPasswordCode(wrapper)
    const [newPassword, confirmation] = wrapper.findAll('[autocomplete="new-password"]')
    await newPassword!.setValue(password)
    await confirmation!.setValue(password)
    await wrapper.get('[autocomplete="one-time-code"]').setValue(otp)
    let finish: (() => void) | undefined
    adapter.mockImplementationOnce((config) => new Promise((resolve) => {
      finish = () => resolve({ status: 200, data: { message: 'Sucesso' }, headers: {}, config, statusText: '' })
    }))

    await submit(wrapper)
    await submit(wrapper)
    expect(adapter).toHaveBeenCalledTimes(2)
    const signal = adapter.mock.calls[1]?.[0].signal

    await router.push('/login')
    await flushPromises()
    expect(signal?.aborted).toBe(true)
    finish?.()
    await flushPromises()
    expect(wrapper.find('[role="status"]').exists()).toBe(false)

    await router.push('/forgot-password')
    await flushPromises()
    expect(wrapper.find('[autocomplete="one-time-code"]').exists()).toBe(false)
    expect(wrapper.get<HTMLInputElement>('[autocomplete="email"]').element.value).toBe('')
    expectNoStoredCredentials()
  })
})

describe('Respostas de autenticação', () => {
  it('inicializa o GSI uma vez e encaminha credenciais só para a vista ativa', async () => {
    vi.stubEnv('VITE_GOOGLE_CLIENT_ID', 'hermes-test-client')
    vi.stubGlobal('ResizeObserver', class {
      observe() {}
      disconnect() {}
    })
    const script = document.createElement('script')
    script.src = 'https://accounts.google.com/gsi/client'
    document.head.append(script)
    const clientWidth = vi.spyOn(HTMLElement.prototype, 'clientWidth', 'get').mockReturnValue(320)

    try {
      const wrapper = await open('/login')
      const firstButton = wrapper.getComponent(GoogleLoginButton)
      await router.push('/register')
      await flushPromises()
      const registerButton = wrapper.getComponent(GoogleLoginButton)

      type GoogleId = NonNullable<Window['google']>['accounts']['id']
      const initialize = vi.fn<GoogleId['initialize']>()
      const renderButton = vi.fn<GoogleId['renderButton']>()
      vi.stubGlobal('google', { accounts: { id: { initialize, renderButton } } })
      script.dispatchEvent(new Event('load'))
      expect(initialize).toHaveBeenCalledOnce()
      expect(renderButton).toHaveBeenCalledExactlyOnceWith(
        registerButton.element.firstElementChild,
        expect.objectContaining({ width: 320, locale: 'pt_PT' }),
      )
      const { callback, client_id } = initialize.mock.calls[0]![0]
      expect(client_id).toBe('hermes-test-client')
      callback({})
      expect(adapter).not.toHaveBeenCalled()

      respond(409, { message: 'Erro Google no Registo.' })
      callback({ credential: 'register-token' })
      await flushPromises()
      expect(bodyAt(0)).toEqual({ idToken: 'register-token' })
      expect(wrapper.get('[role="alert"]').text()).toBe('Erro Google no Registo.')
      expect(firstButton.emitted('credential')).toBeUndefined()
      expect(registerButton.emitted('credential')).toEqual([['register-token']])

      await router.push('/login')
      await flushPromises()
      respond(401, { message: 'Erro Google no Login.' })
      callback({ credential: 'login-token' })
      await flushPromises()
      expect(bodyAt(1)).toEqual({ idToken: 'login-token' })
      expect(wrapper.get('[role="alert"]').text()).toBe('Erro Google no Login.')
      expect(registerButton.emitted('credential')).toEqual([['register-token']])
      expect(initialize).toHaveBeenCalledOnce()

      const lastButton = wrapper.getComponent(GoogleLoginButton)
      expect(renderButton).toHaveBeenCalledTimes(2)
      expect(renderButton).toHaveBeenLastCalledWith(
        lastButton.element.firstElementChild,
        expect.objectContaining({ width: 320, locale: 'pt_PT' }),
      )
      await router.push('/forgot-password')
      await flushPromises()
      callback({ credential: 'inactive-token' })
      await flushPromises()
      expect(lastButton.emitted('credential')).toEqual([['login-token']])
      expect(adapter).toHaveBeenCalledTimes(2)
    } finally {
      clientWidth.mockRestore()
      script.remove()
    }
  })

  it('usa o seletor de tema nas vistas de OTP', async () => {
    const wrapper = await open('/verify-email')
    await wrapper.get('button[aria-label="Ativar modo escuro"]').trigger('click')
    expect(document.documentElement.classList.contains('dark')).toBe(true)

    await router.push('/forgot-password')
    await flushPromises()
    await wrapper.get('button[aria-label="Ativar modo claro"]').trigger('click')
    expect(document.documentElement.classList.contains('dark')).toBe(false)
  })

  it.each([['/login', 200], ['/register', 201]])('mantém o fluxo Google em %s (%i)', async (path, status) => {
    const wrapper = await open(path)
    respond(status, { user, token: 'jwt-google' })
    wrapper.getComponent(GoogleLoginButton).vm.$emit('credential', 'google-id-token')
    await flushPromises()
    expect(bodyAt(0)).toEqual({ idToken: 'google-id-token' })
    expect(router.currentRoute.value.name).toBe('MyRooms')
    expect(sessionStorage.getItem('hermes_token')).toBe('jwt-google')
  })

  it.each([401, 409])('mantém o erro Google %i no Login', async (status) => {
    const wrapper = await open('/login')
    respond(status, { message: 'Não foi possível entrar com esta conta Google.' })
    wrapper.getComponent(GoogleLoginButton).vm.$emit('credential', 'google-id-token')
    await flushPromises()
    expect(wrapper.get('[role="alert"]').text()).toContain('conta Google.')
    expect(router.currentRoute.value.name).toBe('login')
    expect(useAuthStore().isAuthenticated).toBe(false)
  })
})
