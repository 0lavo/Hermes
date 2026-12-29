<script setup lang="ts">
import { t, translateMessage } from '@/i18n'
import { computed, nextTick, onBeforeUnmount, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import axios from 'axios'
import BaseButton from '@/components/ui/BaseButton.vue'
import BaseInput from '@/components/ui/BaseInput.vue'
import HermesHeader from '@/components/ui/HermesHeader.vue'
import ThemeToggle from '@/components/ui/ThemeToggle.vue'
import { getRateLimitInfo } from '@/services/api'
import { confirmEmail, requestEmailCode, requestPasswordCode, resetPassword } from '@/services/authService'
import { useAuthStore } from '@/stores/auth'

const props = defineProps<{ purpose: 'email' | 'password' }>()
const isConfirmation = props.purpose === 'email'
const requestCode = isConfirmation ? requestEmailCode : requestPasswordCode
const auth = useAuthStore()
const router = useRouter()
const pendingConfirmation = isConfirmation ? auth.pendingEmailConfirmation : null
if (isConfirmation) auth.pendingEmailConfirmation = null

const resendDelaySeconds = 60
const email = ref(pendingConfirmation?.email ?? '')
const destination = ref(email.value)
const code = ref('')
const password = ref('')
const confirmPassword = ref('')
const notice = ref(pendingConfirmation?.registrationMessage ?? '')
const errorMessage = ref('')
const errors = ref<{ email?: string; code?: string; password?: string; confirmPassword?: string }>({})
const pending = ref<'request' | 'verify' | null>(null)
const request = new AbortController()
const heading = ref<HTMLHeadingElement | null>(null)
const form = ref<HTMLFormElement | null>(null)

const now = ref(Date.now())
const resendAfter = ref(pendingConfirmation?.registrationMessage !== undefined
  ? now.value + resendDelaySeconds * 1000
  : 0)
const requestBlockedUntil = ref(0)
const verificationBlockedUntil = ref(0)
const resendSeconds = computed(() =>
  Math.max(0, Math.ceil((Math.max(resendAfter.value, requestBlockedUntil.value) - now.value) / 1000)),
)
const verificationSeconds = computed(() =>
  Math.max(0, Math.ceil((verificationBlockedUntil.value - now.value) / 1000)),
)
const showsCode = computed(() => isConfirmation || !!destination.value)
const requestLabel = computed(() => {
  if (pending.value === 'request') return t('A pedir código…')
  if (resendSeconds.value) return t('Pedir código em {seconds}s', { seconds: resendSeconds.value })
  return t(resendAfter.value ? 'Reenviar código' : 'Pedir código')
})

let timer: ReturnType<typeof setInterval> | undefined
onMounted(() => {
  heading.value?.focus()
  timer = setInterval(() => { now.value = Date.now() }, 1000)
})

function clearCredentials() {
  code.value = ''
  password.value = ''
  confirmPassword.value = ''
}

onBeforeUnmount(() => {
  request.abort()
  clearInterval(timer)
  clearCredentials()
  email.value = ''
  destination.value = ''
})

async function changeEmail() {
  destination.value = ''
  resendAfter.value = 0
  notice.value = ''
  errorMessage.value = ''
  errors.value = {}
  clearCredentials()
  await nextTick()
  heading.value?.focus()
}

function validEmail(address: string) {
  if (address.length <= 256 && /^[^\s@]+@[^\s@]+$/.test(address)) return true
  errors.value.email = 'Introduz um e-mail válido.'
  return false
}

async function focusFirstError() {
  await nextTick()
  form.value?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus()
}

function showFailure(error: unknown, action: 'request' | 'verify') {
  const rateLimit = getRateLimitInfo(error)
  if (rateLimit) {
    if (rateLimit.retryAfterSeconds !== null) {
      now.value = Date.now()
      const deadline = now.value + rateLimit.retryAfterSeconds * 1000
      if (action === 'request') requestBlockedUntil.value = deadline
      else verificationBlockedUntil.value = deadline
    }
    errorMessage.value = rateLimit.userMessage
    return
  }

  if (axios.isAxiosError<{ message?: string; errors?: Record<string, string[]> }>(error)
    && error.response?.status === 400) {
    const data = error.response.data
    if (data?.errors) {
      for (const [field, messages] of Object.entries(data.errors)) {
        switch (field.toLowerCase()) {
          case 'email':
            if (destination.value) errorMessage.value = messages[0] ?? 'Verifica o e-mail.'
            else errors.value.email = messages[0]
            break
          case 'code':
            errors.value.code = messages[0]
            break
          case 'newpassword':
            errors.value.password = messages[0]
            break
          default:
            errorMessage.value = 'Verifica os dados introduzidos.'
        }
      }
      return
    }

    if (action === 'verify') {
      errors.value.code = data?.message || 'Código inválido ou expirado.'
      errorMessage.value = 'Verifica o código mais recente ou pede outro.'
      return
    }
  }

  errorMessage.value = action === 'request'
    ? 'Não foi possível pedir o código. Tenta novamente.'
    : 'Não foi possível concluir o pedido. Tenta novamente.'
}

async function sendCode() {
  now.value = Date.now()
  if (pending.value || resendSeconds.value > 0) return
  errorMessage.value = ''
  errors.value = {}
  const address = destination.value || email.value.trim()
  if (!validEmail(address)) {
    await focusFirstError()
    return
  }

  pending.value = 'request'
  notice.value = ''
  clearCredentials()
  try {
    await requestCode(address, request.signal)
    if (request.signal.aborted) return
    const advance = !showsCode.value
    destination.value = address
    notice.value = 'Pedido recebido. Consulta a tua caixa de correio para veres se recebeste um código.'
    now.value = Date.now()
    resendAfter.value = now.value + resendDelaySeconds * 1000
    if (advance) {
      await nextTick()
      heading.value?.focus()
    }
  } catch (error) {
    if (!request.signal.aborted) showFailure(error, 'request')
  } finally {
    pending.value = null
  }
  await focusFirstError()
}

async function verifyCode() {
  now.value = Date.now()
  if (pending.value || verificationSeconds.value > 0) return
  errorMessage.value = ''
  errors.value = {}
  const address = destination.value || email.value.trim()
  if (!validEmail(address)) {
    await focusFirstError()
    return
  }
  if (!/^[0-9]{6}$/.test(code.value)) {
    errors.value.code = 'Introduz um código de 6 dígitos.'
  }
  if (!isConfirmation) {
    if (!password.value.trim() || password.value.length < 8 || password.value.length > 100) {
      errors.value.password = 'A palavra-passe deve ter entre 8 e 100 caracteres.'
    }
    if (password.value !== confirmPassword.value) {
      errors.value.confirmPassword = 'As palavras-passe não coincidem.'
    }
  }
  if (Object.keys(errors.value).length) {
    await focusFirstError()
    return
  }

  pending.value = 'verify'
  try {
    const response = isConfirmation
      ? await confirmEmail(address, code.value, request.signal)
      : await resetPassword(address, code.value, password.value, request.signal)
    if (request.signal.aborted) return
    clearCredentials()
    if (!isConfirmation) auth.logout()
    auth.loginNotice = response.message
    await router.replace({ name: 'login' })
  } catch (error) {
    if (!request.signal.aborted) {
      clearCredentials()
      showFailure(error, 'verify')
    }
  } finally {
    pending.value = null
  }
  await focusFirstError()
}
</script>

<template>
  <main class="min-h-screen flex flex-col">
    <HermesHeader>
      <ThemeToggle />
    </HermesHeader>

    <div class="flex flex-1 items-center justify-center px-4 py-10">
      <div class="w-full max-w-sm rounded-xl border border-rule bg-panel p-6 sm:p-8 shadow-[0_8px_24px_-12px_rgb(11_14_20/0.18)]">
        <h1 ref="heading" tabindex="-1" class="mb-6 text-[26px] font-bold tracking-tight text-ink">
          {{ isConfirmation ? t('Confirmar e-mail') : showsCode ? t('Redefinir palavra-passe') : t('Recuperar palavra-passe') }}
        </h1>

        <p class="mb-5 text-sm text-muted">
          {{ t('Cada código é válido durante 10 minutos. Aguarda {seconds} segundos entre pedidos e utiliza o código mais recente que receberes.', { seconds: resendDelaySeconds }) }}
        </p>

        <p role="status" :class="notice ? 'mb-5 rounded-lg bg-biro-soft p-3 text-sm text-ink' : 'sr-only'">
          {{ translateMessage(notice) }}
        </p>

        <form ref="form" class="flex flex-col gap-5" novalidate @submit.prevent="showsCode ? verifyCode() : sendCode()">
          <div
            v-if="destination"
            class="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-rule-strong bg-panel-2 px-3.5 py-2.5 text-sm"
          >
            <p class="min-w-0 break-all font-medium text-ink">{{ destination }}</p>
            <BaseButton
              variant="secondary"
              size="sm"
              class="shrink-0 min-h-9"
              :disabled="!!pending"
              @click="changeEmail"
            >
              {{ t('Alterar e-mail') }}
            </BaseButton>
          </div>
          <BaseInput
            v-else
            v-model="email"
            type="email"
            :label="t('E-mail')"
            autocomplete="email"
            :maxlength="256"
            :error="translateMessage(errors.email)"
            :disabled="!!pending"
            required
          />

          <BaseInput
            v-if="showsCode"
            v-model="code"
            :label="t('Código de 6 dígitos')"
            inputmode="numeric"
            autocomplete="one-time-code"
            :error="translateMessage(errors.code)"
            :disabled="!!pending"
            required
          />

          <template v-if="showsCode && !isConfirmation">
            <BaseInput
              v-model="password"
              type="password"
              :label="t('Nova palavra-passe')"
              autocomplete="new-password"
              :hint="t('Entre 8 e 100 caracteres.')"
              :error="translateMessage(errors.password)"
              :disabled="!!pending"
              password-toggle
              required
            />
            <BaseInput
              v-model="confirmPassword"
              type="password"
              :label="t('Confirmar nova palavra-passe')"
              autocomplete="new-password"
              :error="translateMessage(errors.confirmPassword)"
              :disabled="!!pending"
              password-toggle
              required
            />
          </template>

          <p v-if="errorMessage" role="alert" class="rounded-lg bg-pen-soft p-3 text-sm font-medium text-pen">
            {{ translateMessage(errorMessage) }}
          </p>

          <BaseButton
            v-if="showsCode"
            type="submit"
            block
            :disabled="!!pending || verificationSeconds > 0"
          >
            {{ pending === 'verify' ? t('A validar código…')
              : verificationSeconds > 0 ? t('Aguarda {seconds}s', { seconds: verificationSeconds })
              : isConfirmation ? t('Confirmar e-mail') : t('Redefinir palavra-passe') }}
          </BaseButton>
          <BaseButton
            :type="showsCode ? 'button' : 'submit'"
            :variant="showsCode ? 'secondary' : 'primary'"
            block
            :disabled="!!pending || resendSeconds > 0"
            @click="showsCode && sendCode()"
          >
            {{ requestLabel }}
          </BaseButton>
        </form>

        <RouterLink
          :to="{ name: 'login' }"
          class="mt-6 inline-block rounded-sm text-sm font-semibold text-biro underline-offset-4 hover:underline"
        >
          {{ t('Voltar ao Login') }}
        </RouterLink>
      </div>
    </div>
  </main>
</template>