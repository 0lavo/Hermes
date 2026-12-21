import { defineStore } from 'pinia'
import { ref, computed } from 'vue'
import axios from 'axios'
import { getCurrentUser, type AuthResponse, type AuthUser } from '@/services/authService'

export const useAuthStore = defineStore('auth', () => {
  // Estado da autenticação
  const token = ref<string | null>(sessionStorage.getItem('hermes_token'))
  const user = ref<AuthUser | null>(null)
  // Informação de passagem entre vistas, consumida ao abrir o destino.
  const pendingEmailConfirmation = ref<{ email: string; registrationMessage?: string } | null>(null)
  const loginNotice = ref('')
  let validation: { token: string; promise: Promise<void> } | undefined

  // Verifica se existe um token
  const isAuthenticated = computed(() => token.value !== null && user.value !== null)

  // Guarda os dados recebidos após autenticação local ou Google.
  function setSession(data: AuthResponse) {
    validation = undefined
    token.value = data.token
    user.value = data.user

    sessionStorage.setItem('hermes_token', data.token)
  }

  function revalidateSession(): Promise<void> {
    const checkedToken = token.value
    if (!checkedToken) return Promise.resolve()
    if (validation?.token === checkedToken) return validation.promise

    const promise = getCurrentUser(checkedToken)
      .then((checkedUser) => {
        if (validation?.promise === promise && token.value === checkedToken) {
          user.value = checkedUser
        }
      })
      .catch((error: unknown) => {
        if (validation?.promise === promise &&
          axios.isAxiosError(error) && error.response?.status === 401) {
          invalidateSession(checkedToken)
        }
      })
      .finally(() => {
        if (validation?.promise === promise) validation = undefined
      })

    validation = { token: checkedToken, promise }
    return promise
  }

  async function restoreSession() {
    if (!user.value) await revalidateSession()
  }

  // Termina a sessão localmente
  function logout() {
    validation = undefined
    token.value = null
    user.value = null

    sessionStorage.removeItem('hermes_token')
  }

  function invalidateSession(rejectedToken: string) {
    if (token.value === rejectedToken) logout()
  }

  return {
    token,
    user,
    isAuthenticated,
    pendingEmailConfirmation,
    loginNotice,
    setSession,
    logout,
    invalidateSession,
    restoreSession,
    revalidateSession,
  }
})
