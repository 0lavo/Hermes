<script setup lang="ts">
import { t, translateMessage } from '@/i18n'
import { onBeforeUnmount, ref } from 'vue'
import { useRouter } from 'vue-router'
import axios from 'axios'

import BaseInput from '@/components/ui/BaseInput.vue'
import BaseButton from '@/components/ui/BaseButton.vue'
import ThemeToggle from '@/components/ui/ThemeToggle.vue'
import { login, loginWithGoogle } from '@/services/authService'
import { useAuthStore } from '@/stores/auth'

import GoogleLoginButton from '@/components/auth/GoogleLoginButton.vue'

import HermesHeader from '@/components/ui/HermesHeader.vue'

const router = useRouter()
const authStore = useAuthStore()
const loginNotice = authStore.loginNotice
authStore.loginNotice = ''

const email = ref('')
const password = ref('')
const isLoading = ref(false)
const errorMessage = ref('')
const request = new AbortController()

onBeforeUnmount(() => {
  request.abort()
  password.value = ''
})

async function handleLogin() {
  if (isLoading.value) return

  errorMessage.value = ''
  isLoading.value = true
  const submittedEmail = email.value.trim()

  try {
    const response = await login({
      email: submittedEmail,
      password: password.value,
    }, request.signal)

    if (request.signal.aborted) return
    authStore.setSession(response)

    await router.push({ name: 'MyRooms' })
  } catch (error) {
    if (request.signal.aborted) return
    if (axios.isAxiosError<{ message?: string }>(error)) {
      if (error.response?.status === 403) {
        password.value = ''
        authStore.pendingEmailConfirmation = { email: submittedEmail }
        await router.push({ name: 'verify-email' })
        return
      }

      errorMessage.value =
        error.response?.data?.message ?? 'Não foi possível iniciar sessão. Tenta novamente.'
    } else {
      errorMessage.value = 'Ocorreu um erro inesperado.'
    }
  } finally {
    isLoading.value = false
  }
}

async function handleGoogleCredential(idToken: string) {
  if (isLoading.value) return

  errorMessage.value = ''
  isLoading.value = true

  try {
    const response = await loginWithGoogle(idToken, request.signal)

    if (request.signal.aborted) return
    authStore.setSession(response)
    await router.push({ name: 'MyRooms' })
  } catch (error) {
    if (request.signal.aborted) return
    if (axios.isAxiosError<{ message?: string }>(error)) {
      errorMessage.value =
        error.response?.data?.message ?? 'Não foi possível iniciar sessão com Google.'
    } else {
      errorMessage.value = 'Ocorreu um erro inesperado.'
    }
  } finally {
    isLoading.value = false
  }
}
</script>

<template>
  <main class="min-h-screen flex flex-col">
    <HermesHeader>
      <ThemeToggle />
    </HermesHeader>

    <div class="flex flex-1 items-center justify-center px-4 py-10">
      <div class="w-full max-w-sm rounded-xl border border-rule bg-panel p-6 sm:p-8 shadow-[0_8px_24px_-12px_rgb(11_14_20/0.18)]">

        <h1 class="text-[26px] font-bold tracking-tight text-ink mb-6">{{ t('Iniciar sessão') }}</h1>

        <p v-if="loginNotice" role="status" class="mb-5 rounded-lg bg-biro-soft p-3 text-sm text-ink">
          {{ translateMessage(loginNotice) }}
        </p>

        <form class="flex flex-col gap-5" @submit.prevent="handleLogin">
          <BaseInput
            v-model="email"
            type="email"
            label="Email"
            :placeholder="t('exemplo@email.com')"
            autocomplete="email"
            required
          />

          <BaseInput
            v-model="password"
            type="password"
            :label="t('Palavra-passe')"
            :placeholder="t('Introduz a tua palavra-passe')"
            autocomplete="current-password"
            password-toggle
            required
          />

          <RouterLink
            :to="{ name: 'forgot-password' }"
            class="self-start rounded-sm text-sm font-semibold text-biro underline-offset-4 hover:underline"
          >
            {{ t('Esqueceste-te da palavra-passe?') }}
          </RouterLink>

          <p v-if="errorMessage" role="alert" class="rounded-lg bg-pen-soft p-3 text-sm font-medium text-pen">
            {{ translateMessage(errorMessage) }}
          </p>

          <BaseButton type="submit" variant="primary" block :disabled="isLoading">
            {{ isLoading ? t('A entrar...') : t('Entrar') }}
          </BaseButton>
        </form>

        <!-- Separador entre os métodos de autenticação -->
        <div class="my-6 flex items-center gap-4">
          <div class="h-px flex-1 bg-rule"></div>

          <span class="text-xs font-medium text-muted"> {{ t('ou') }} </span>

          <div class="h-px flex-1 bg-rule"></div>
        </div>

        <!-- Autenticação com Google -->
        <GoogleLoginButton @credential="handleGoogleCredential" />

        <p class="text-sm text-center text-muted mt-6">
          {{ t('Ainda não tens conta?') }}
          <RouterLink
            to="/register"
            class="rounded-sm font-semibold text-biro underline-offset-4 hover:underline"
          >
            {{ t('Criar conta') }}
          </RouterLink>
        </p>
      </div>
    </div>
  </main>
</template>
