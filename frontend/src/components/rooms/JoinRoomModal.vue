<script setup lang="ts">
import { ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import axios from 'axios'

import BaseModal from '@/components/ui/BaseModal.vue'
import BaseInput from '@/components/ui/BaseInput.vue'
import BaseButton from '@/components/ui/BaseButton.vue'
import { getRateLimitInfo } from '@/services/api'
import { joinRoom } from '@/services/roomService'
import { useAuthStore } from '@/stores/auth'

const props = defineProps<{
  open: boolean
  roomCode?: string
  currentAnonymous?: boolean | null
  blocked?: boolean
}>()

const emit = defineEmits<{
  (e: 'close'): void
  (e: 'submitting', value: boolean): void
  (e: 'joined', data: { code: string; anonymous: boolean }): void
}>()

const router = useRouter()
const authStore = useAuthStore()

const code = ref('')
const anonymous = ref<boolean | null>(null)
const isSubmitting = ref(false)
const codeError = ref('')
const choiceError = ref('')
const serverError = ref('')

watch(
  () => props.open,
  (open) => {
    if (open) {
      code.value = ''
      anonymous.value = props.currentAnonymous ?? null
      codeError.value = ''
      choiceError.value = ''
      serverError.value = ''
    }
  },
)

function handleClose() {
  if (!isSubmitting.value) emit('close')
}

async function handleSubmit() {
  if (isSubmitting.value || props.blocked) return

  codeError.value = ''
  choiceError.value = ''
  serverError.value = ''

  const normalizedCode = props.roomCode ?? code.value.trim()
  const selectedAnonymous = anonymous.value
  if (props.roomCode && selectedAnonymous === props.currentAnonymous) return

  if (!/^[1-9][0-9]{5}$/.test(normalizedCode)) {
    codeError.value = 'Introduz um código válido de 6 dígitos.'
  }

  if (anonymous.value === null) {
    choiceError.value = 'Escolhe como queres participar.'
  }

  if (codeError.value || choiceError.value || selectedAnonymous === null) return

  isSubmitting.value = true
  emit('submitting', true)

  try {
    const result = await joinRoom(normalizedCode, selectedAnonymous)
    // A resposta do servidor prevalece sobre a escolha enviada.
    emit('joined', {
      code: normalizedCode,
      anonymous: result.anonymous,
    })
    emit('close')
  } catch (error) {
    if (!axios.isAxiosError(error)) {
      serverError.value = 'Ocorreu um erro inesperado.'
      return
    }

    switch (error.response?.status) {
      case 400:
        serverError.value = 'Os dados enviados são inválidos.'
        break
      case 401:
        authStore.logout()
        await router.replace('/login')
        break
      case 403:
        serverError.value = 'O dono da sala não pode entrar como participante.'
        break
      case 404:
        serverError.value = 'Sala não encontrada. Verifica o código.'
        break
      case 409:
        serverError.value = 'Esta sala não tem uma sessão ativa.'
        break
      case 429: {
        const rateLimit = getRateLimitInfo(error)
        serverError.value = rateLimit?.retryAfterSeconds
          ? `Demasiados pedidos. Aguarda ${rateLimit.retryAfterSeconds}s e tenta novamente.`
          : 'Demasiados pedidos. Aguarda um momento e tenta novamente.'
        break
      }
      default:
        serverError.value = props.roomCode
          ? 'Não foi possível alterar a identidade. Tenta novamente.'
          : 'Não foi possível entrar na sala. Tenta novamente.'
    }
  } finally {
    isSubmitting.value = false
    emit('submitting', false)
  }
}
</script>

<template>
  <BaseModal
    :open="open"
    :title="roomCode ? 'Alterar identidade' : 'Entrar numa sala'"
    :close-on-backdrop="!isSubmitting"
    :close-on-escape="!isSubmitting"
    @close="handleClose"
  >
    <form class="flex flex-col gap-6" @submit.prevent="handleSubmit">
      <p v-if="!roomCode" class="text-sm text-graphite">
        Introduz o código de 6 dígitos fornecido pelo professor.
      </p>

      <BaseInput
        v-if="!roomCode"
        id="join-room-code"
        v-model="code"
        label="Código da sala"
        type="text"
        inputmode="numeric"
        :maxlength="6"
        autocomplete="off"
        placeholder="Ex.: 482913"
        :disabled="isSubmitting"
        :error="codeError"
        required
      />

      <fieldset class="flex flex-col gap-3" :disabled="isSubmitting">
        <legend class="mb-3 text-sm font-semibold text-ink">
          Como queres participar?
        </legend>

        <label
          class="flex min-h-16 cursor-pointer items-center gap-3 rounded-lg border p-4 transition-colors duration-150 focus-within:ring-2 focus-within:ring-biro/30"
          :class="anonymous === false ? 'border-biro bg-biro-soft' : 'border-rule-strong bg-panel hover:border-biro'"
        >
          <input
            v-model="anonymous"
            type="radio"
            name="join-identity"
            :value="false"
            class="h-4 w-4 accent-biro"
          />
          <span class="flex flex-col gap-1">
            <span class="text-sm font-semibold text-ink">Mostrar o meu nome</span>
            <span class="text-xs text-muted">
              Participar com a minha identidade visível.
            </span>
          </span>
        </label>

        <label
          class="flex min-h-16 cursor-pointer items-center gap-3 rounded-lg border p-4 transition-colors duration-150 focus-within:ring-2 focus-within:ring-biro/30"
          :class="anonymous === true ? 'border-biro bg-biro-soft' : 'border-rule-strong bg-panel hover:border-biro'"
        >
          <input
            v-model="anonymous"
            type="radio"
            name="join-identity"
            :value="true"
            class="h-4 w-4 accent-biro"
          />
          <span class="flex flex-col gap-1">
            <span class="text-sm font-semibold text-ink">Participar anonimamente</span>
            <span class="text-xs text-muted">
              A minha participação será registada como anónima.
            </span>
          </span>
        </label>

        <p v-if="choiceError" role="alert" class="text-xs font-medium text-pen">
          {{ choiceError }}
        </p>
      </fieldset>

      <p class="text-xs text-muted">
        {{
          roomCode
            ? 'A alteração aplica-se às próximas dúvidas.'
            : 'Podes alterar esta escolha voltando a entrar na sala.'
        }}
      </p>

      <p
        v-if="serverError"
        role="alert"
        class="rounded-lg bg-pen-soft p-3 text-sm font-medium text-pen"
      >
        {{ serverError }}
      </p>

      <div class="flex flex-col-reverse gap-3 sm:flex-row sm:justify-end">
        <BaseButton variant="secondary" :disabled="isSubmitting" @click="handleClose">
          Cancelar
        </BaseButton>

        <BaseButton
          type="submit"
          :disabled="isSubmitting || blocked || (Boolean(roomCode) && anonymous === currentAnonymous)"
        >
          <template v-if="roomCode">{{ isSubmitting ? 'A guardar...' : 'Guardar' }}</template>
          <template v-else>{{ isSubmitting ? 'A entrar...' : 'Entrar na sala' }}</template>
        </BaseButton>
      </div>
    </form>
  </BaseModal>
</template>