import { createApp, watch } from 'vue'
import { createPinia } from 'pinia'
import './assets/main.css'

import App from './App.vue'
import router from './router'
import { useAuthStore } from '@/stores/auth'
import { disconnect } from '@/services/signalRService'
import { initializeTheme } from '@/composables/useTheme'

initializeTheme()
const app = createApp(App)
const pinia = createPinia()

app.use(pinia)

const auth = useAuthStore(pinia)

// Encerra o SignalR quando a sessão muda e protege a rota que já está aberta.
watch(
  () => auth.token,
  (token, previousToken) => {
    if (previousToken && token !== previousToken) {
      void disconnect().catch(() => {
        console.error('Erro ao encerrar a ligação SignalR.')
      })
      if (!token && router.currentRoute.value.meta.requiresAuth) {
        void router.replace({ name: 'login' })
      }
    }
  },
  { flush: 'sync' },
)

app.use(router)

app.mount('#app')
