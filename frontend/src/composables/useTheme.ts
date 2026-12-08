import { ref } from 'vue'

const isDark = ref(false)

function applyTheme(dark: boolean) {
  isDark.value = dark
  document.documentElement.classList.toggle('dark', dark)
}

export function initializeTheme() {
  const saved = localStorage.getItem('hermes-theme')
  applyTheme(saved === null ? window.matchMedia('(prefers-color-scheme: dark)').matches : saved === 'dark')
}

export function useTheme() {
  return {
    isDark,
    toggleTheme() {
      applyTheme(!isDark.value)
      localStorage.setItem('hermes-theme', isDark.value ? 'dark' : 'light')
    },
  }
}
