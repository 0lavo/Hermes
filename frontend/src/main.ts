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

// Encerra o SignalR quando a sessão muda.
watch(
  () => auth.token,
  (token, previousToken) => {
    if (previousToken && token !== previousToken) {
      void disconnect().catch(() => {
        console.error('Erro ao encerrar a ligação SignalR.')
      })
    }
  },
  { flush: 'sync' },
)

app.use(router)

app.mount('#app')
