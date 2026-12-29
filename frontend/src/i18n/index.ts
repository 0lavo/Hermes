import { computed, readonly, ref } from 'vue'
import { messages } from './messages'

export type Language = 'pt' | 'en'
type Message = keyof typeof messages
type Parameters = Record<string, string | number>

const storageKey = 'hermes-language'

function readLanguage(): Language {
  try {
    return window.localStorage.getItem(storageKey) === 'en' ? 'en' : 'pt'
  } catch {
    return 'pt'
  }
}

const selectedLanguage = ref<Language>(readLanguage())

export const language = readonly(selectedLanguage)
export const locale = computed(() => (language.value === 'pt' ? 'pt-PT' : 'en-GB'))

function applyDocumentLanguage() {
  if (typeof document !== 'undefined') document.documentElement.lang = locale.value
}

applyDocumentLanguage()

export function setLanguage(next: Language) {
  selectedLanguage.value = next
  applyDocumentLanguage()

  try {
    window.localStorage.setItem(storageKey, next)
  } catch {
    // The selection still applies when browser storage is unavailable.
  }
}

export function t(message: Message, parameters?: Parameters): string {
  const text = messages[message][language.value]
  return parameters
    ? text.replace(/\{(\w+)\}/g, (placeholder, key) => String(parameters[key] ?? placeholder))
    : text
}

function isMessage(message: string): message is Message {
  return Object.prototype.hasOwnProperty.call(messages, message)
}

export function translateMessage(message?: string | null): string {
  if (!message) return ''
  if (isMessage(message)) return t(message)

  // Existing API responses include a retry hint appended to the error message.
  const retry = message.match(/^(.*?)\s*Aguarda (\d+)s e tenta novamente\.$/)
  if (retry?.[2]) {
    const hint = t('Aguarda {seconds}s e tenta novamente.', { seconds: retry[2] })
    return retry[1] ? `${translateMessage(retry[1])} ${hint}` : hint
  }
  if (message === 'Demasiados pedidos. Aguarda um momento e tenta novamente.') {
    return `${t('Demasiados pedidos.')} ${t('Aguarda um momento e tenta novamente.')}`
  }

  const questionLength = message.match(/^Questions cannot exceed (\d+) characters\.$/)
  if (questionLength?.[1]) {
    return t('Questions cannot exceed {max} characters.', { max: questionLength[1] })
  }

  return message
}
