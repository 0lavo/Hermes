
<script setup lang="ts">
import { onMounted, onBeforeUnmount, ref, watch } from 'vue'
import { language } from '@/i18n'
import { activateGoogleIdentity } from '@/services/googleIdentity'

const emit = defineEmits<{
  credential: [idToken: string]
}>()

const buttonContainer = ref<HTMLElement | null>(null)

let resizeObserver: ResizeObserver | null = null
let lastRenderedWidth = 0
let deactivateGoogleIdentity: (() => void) | undefined

function renderGoogleButton() {
  const container = buttonContainer.value
  const googleId = window.google?.accounts.id

  if (!container || !googleId) return

  // Largura disponível, respeitando o limite da Google
  const width = Math.min(Math.floor(container.clientWidth), 400)

  if (width === 0 || width === lastRenderedWidth) return

  lastRenderedWidth = width

  // Remove a versão anterior antes de desenhar novamente
  container.replaceChildren()

  googleId.renderButton(container, {
    theme: 'outline',
    size: 'large',
    text: 'signin_with',
    shape: 'rectangular',
    width,
    locale: language.value === 'pt' ? 'pt_PT' : 'en_GB',
  })
}

watch(language, () => {
  if (!deactivateGoogleIdentity) return
  lastRenderedWidth = 0
  renderGoogleButton()
})

function initializeGoogle() {
  if (!buttonContainer.value) return
  deactivateGoogleIdentity = activateGoogleIdentity((credential) => emit('credential', credential))
  if (!deactivateGoogleIdentity) return

  // Observa alterações de largura do contentor
  resizeObserver = new ResizeObserver(() => {
    renderGoogleButton()
  })

  resizeObserver.observe(buttonContainer.value)
  renderGoogleButton()
}

let script: HTMLScriptElement | null = null

onMounted(() => {
  if (window.google?.accounts.id) {
    initializeGoogle()
    return
  }

  script = document.querySelector<HTMLScriptElement>(
    'script[src="https://accounts.google.com/gsi/client"]',
  )

  script?.addEventListener('load', initializeGoogle, { once: true })
})

onBeforeUnmount(() => {
  deactivateGoogleIdentity?.()
  resizeObserver?.disconnect()
  script?.removeEventListener('load', initializeGoogle)
})
</script>

<template>
  <div class="w-full">
    <div ref="buttonContainer" class="w-full"></div>
  </div>
</template>
