<script setup lang="ts">
import { t, translateMessage } from '@/i18n'
import { computed, ref, watch } from 'vue'
import axios from 'axios'

import BaseModal from '@/components/ui/BaseModal.vue'
import BaseInput from '@/components/ui/BaseInput.vue'
import BaseButton from '@/components/ui/BaseButton.vue'
import { getRateLimitInfo } from '@/services/api'
import { joinRoom, type JoinedRoom } from '@/services/roomService'

const props = withDefaults(defineProps<{
  open: boolean
  roomCode?: string
  currentAnonymous?: boolean | null
  rejoinRoom?: Pick<JoinedRoom, 'code' | 'name' | 'anonymous'>
  blocked?: boolean
}>(), {
  currentAnonymous: null,
})

const emit = defineEmits<{
  (e: 'close'): void
  (e: 'submitting', value: boolean): void
  (e: 'joined', data: { code: string; anonymous: boolean }): void
  (e: 'session-unavailable'): void
}>()

const code = ref('')
const anonymous = ref<boolean | null>(null)
const isSubmitting = ref(false)
const codeError = ref('')
const choiceError = ref('')
const serverError = ref('')
const isRejoinUnavailable = ref(false)
const isChangingIdentity = computed(() => Boolean(props.roomCode) && !props.rejoinRoom)
const isUnchangedIdentity = computed(
  () => isChangingIdentity.value && anonymous.value === props.currentAnonymous,
)

watch(
  () => props.open,
  (open) => {
    if (open) {
      code.value = ''
      anonymous.value = props.rejoinRoom?.anonymous ?? props.currentAnonymous ?? null
      codeError.value = ''
      choiceError.value = ''
      serverError.value = ''
      isRejoinUnavailable.value = false
    }
  },
  { immediate: true },
)

function handleClose() {
  if (!isSubmitting.value) emit('close')
}

async function handleSubmit() {
  if (isSubmitting.value || props.blocked || isRejoinUnavailable.value) return

  codeError.value = ''
  choiceError.value = ''
  serverError.value = ''

  const normalizedCode = props.rejoinRoom?.code ?? props.roomCode ?? code.value.trim()
  const selectedAnonymous = anonymous.value
  if (isUnchangedIdentity.value) return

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
      case 403:
        serverError.value = 'O dono da sala não pode entrar como participante.'
        break
      case 404:
        serverError.value = 'Sala não encontrada. Verifica o código.'
        break
      case 409:
        serverError.value = 'Esta sala não tem uma sessão ativa.'
        isRejoinUnavailable.value = Boolean(props.rejoinRoom)
        emit('session-unavailable')
        break
      case 429: {
        const rateLimit = getRateLimitInfo(error)
        serverError.value = rateLimit?.retryAfterSeconds
          ? `Demasiados pedidos. Aguarda ${rateLimit.retryAfterSeconds}s e tenta novamente.`
          : 'Demasiados pedidos. Aguarda um momento e tenta novamente.'
        break
      }
      default:
        serverError.value = isChangingIdentity.value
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
    :title="rejoinRoom ? t('Voltar a entrar na sala') : isChangingIdentity ? t('Alterar identidade') : t('Entrar numa sala')"
    :close-on-backdrop="!isSubmitting"
    :close-on-escape="!isSubmitting"
    @close="handleClose"
  >
    <form class="flex flex-col gap-6" @submit.prevent="handleSubmit">
      <p v-if="rejoinRoom" class="text-sm text-graphite">
        {{ t('Confirma como queres voltar a entrar em') }} <strong class="text-ink">{{ rejoinRoom.name }}</strong>.
      </p>
      <p v-else-if="!roomCode" class="text-sm text-graphite">
        {{ t('Introduz o código de 6 dígitos fornecido pelo professor.') }}
      </p>

      <BaseInput
        v-if="!roomCode && !rejoinRoom"
        id="join-room-code"
        v-model="code"
        :label="t('Código da sala')"
        type="text"
        inputmode="numeric"
        :maxlength="6"
        autocomplete="off"
        :placeholder="t('Ex.: 482913')"
        :disabled="isSubmitting"
        :error="translateMessage(codeError)"
        required
      />

      <fieldset class="flex flex-col gap-3" :disabled="isSubmitting">
        <legend class="mb-3 text-sm font-semibold text-ink">
          {{ t('Como queres participar?') }}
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
            <span class="text-sm font-semibold text-ink">{{ t('Mostrar o meu nome') }}</span>
            <span class="text-xs text-muted">
              {{ t('Participar com a minha identidade visível.') }}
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
            <span class="text-sm font-semibold text-ink">{{ t('Participar anonimamente') }}</span>
            <span class="text-xs text-muted">
              {{ t('O professor e os colegas não verão o meu nome nas dúvidas que enviar.') }}
            </span>
          </span>
        </label>

        <p v-if="choiceError" role="alert" class="text-xs font-medium text-pen">
          {{ translateMessage(choiceError) }}
        </p>
      </fieldset>

      <p class="text-xs text-muted">
        {{
          isChangingIdentity
            ? t('A alteração aplica-se às próximas dúvidas.')
            : t('Podes alterar esta escolha voltando a entrar na sala.')
        }}
      </p>

      <p
        v-if="serverError"
        role="alert"
        class="rounded-lg bg-pen-soft p-3 text-sm font-medium text-pen"
      >
        {{ translateMessage(serverError) }}
      </p>

      <div class="flex flex-col-reverse gap-3 sm:flex-row sm:justify-end">
        <BaseButton variant="secondary" :disabled="isSubmitting" @click="handleClose">
          {{ t('Cancelar') }}
        </BaseButton>

        <BaseButton
          type="submit"
          :disabled="isSubmitting || blocked || isUnchangedIdentity || isRejoinUnavailable"
        >
          <template v-if="isChangingIdentity">{{ isSubmitting ? t('A guardar...') : t('Guardar') }}</template>
          <template v-else>{{ isSubmitting ? t('Joining...') : t('Entrar na sala') }}</template>
        </BaseButton>
      </div>
    </form>
  </BaseModal>
</template>
