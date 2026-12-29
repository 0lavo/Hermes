<script setup lang="ts">
import { t, translateMessage } from '@/i18n'
import { onBeforeUnmount, ref } from 'vue'
import BaseInput from '@/components/ui/BaseInput.vue'
import BaseButton from '@/components/ui/BaseButton.vue'
import ThemeToggle from '@/components/ui/ThemeToggle.vue'
import axios from 'axios'
import { useRouter } from 'vue-router'
import { register, loginWithGoogle } from '@/services/authService'
import { useAuthStore } from '@/stores/auth'
import GoogleLoginButton from '@/components/auth/GoogleLoginButton.vue'
import HermesHeader from '@/components/ui/HermesHeader.vue'

const email = ref('')
const password = ref('')
const confirmPassword = ref('')
const name = ref('')

const router = useRouter()
const authStore = useAuthStore()

const isLoading = ref(false)
const errorMessage = ref('')
const request = new AbortController()

onBeforeUnmount(() => {
  request.abort()
  password.value = ''
  confirmPassword.value = ''
})

async function handleRegister() {
  if (isLoading.value) return

  errorMessage.value = ''

  // Verificar se as passwords coincidem
  if (password.value !== confirmPassword.value) {
    errorMessage.value = 'As palavras-passe não coincidem.'
    return
  }

  if (!password.value.trim() || password.value.length < 8 || password.value.length > 100) {
    errorMessage.value = 'A palavra-passe deve ter entre 8 e 100 caracteres.'
    return
  }

  isLoading.value = true
  const submittedEmail = email.value.trim()

  try {
    const response = await register({
      name: name.value.trim(),
      email: submittedEmail,
      password: password.value,
    }, request.signal)

    if (request.signal.aborted) return
    password.value = ''
    confirmPassword.value = ''
    authStore.pendingEmailConfirmation = { email: submittedEmail, registrationMessage: response.message }
    await router.push({ name: 'verify-email' })
  } catch (error) {
    if (request.signal.aborted) return
    if (axios.isAxiosError<{ message?: string }>(error)) {
      errorMessage.value =
        error.response?.data?.message ??
        'Não foi possível criar a conta. Tenta novamente.'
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
        error.response?.data?.message ??
        'Não foi possível continuar com Google.'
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

        <h1 class="text-[26px] font-bold tracking-tight text-ink mb-6">
          {{ t('Criar conta') }}
        </h1>

        <form class="flex flex-col gap-5" @submit.prevent="handleRegister">
          <BaseInput
            v-model="name"
            type="text"
            :label="t('Nome completo')"
            :placeholder="t('Introduz o teu nome')"
            autocomplete="name"
            required
          />

          <BaseInput
            v-model="email"
            type="email"
            label="Email"
            :placeholder="t('exemplo@email.com')"
            autocomplete="email"
            :maxlength="256"
            required
          />

          <BaseInput
            v-model="password"
            type="password"
            :label="t('Palavra-passe')"
            autocomplete="new-password"
            password-toggle
            required
          />

          <BaseInput
            v-model="confirmPassword"
            type="password"
            :label="t('Confirmar palavra-passe')"
            autocomplete="new-password"
            password-toggle
            required
          />

          <p
            v-if="errorMessage"
            role="alert"
            class="rounded-lg bg-pen-soft p-3 text-sm font-medium text-pen"
          >
            {{ translateMessage(errorMessage) }}
          </p>

          <BaseButton
            type="submit"
            variant="primary"
            block
            :disabled="isLoading"
          >
            {{ isLoading ? t('A criar conta...') : t('Criar conta') }}
          </BaseButton>
        </form>

        <div class="my-6 flex items-center gap-4">
          <div class="h-px flex-1 bg-rule"></div>

          <span class="text-xs font-medium text-muted">
            {{ t('ou') }}
          </span>

          <div class="h-px flex-1 bg-rule"></div>
        </div>

        <GoogleLoginButton @credential="handleGoogleCredential" />

        <p class="text-sm text-center text-muted mt-6">
          {{ t('Já tens conta?') }}
          <RouterLink to="/login" class="rounded-sm font-semibold text-biro underline-offset-4 hover:underline">
            {{ t('Iniciar sessão') }}
          </RouterLink>
        </p>

      </div>
    </div>
  </main>
</template>
