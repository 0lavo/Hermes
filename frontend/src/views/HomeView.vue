
<script setup lang="ts">
import { ref } from 'vue'
import { useRouter } from 'vue-router'
import { useAuthStore } from '@/stores/auth'
import { useStudentRoomNavigation } from '@/composables/useStudentRoomNavigation'
import BaseButton from '@/components/ui/BaseButton.vue'
import JoinRoomModal from '@/components/rooms/JoinRoomModal.vue'

const router = useRouter()
const authStore = useAuthStore()

const isJoinModalOpen = ref(false)

const { enterStudentRoom } = useStudentRoomNavigation()

async function handleLogout() {
  authStore.logout()
  await router.replace('/login')
}
</script>

<template>
  <div class="min-h-screen bg-slate-50 text-slate-900 dark:bg-slate-950 dark:text-white">
    <!-- Cabeçalho -->
    <header class="border-b border-slate-200 bg-white dark:border-slate-800 dark:bg-slate-900">
      <div class="mx-auto flex max-w-7xl items-center justify-between px-4 py-4 sm:px-6">
        <RouterLink to="/" class="text-2xl font-extrabold tracking-tight">
          hermes
        </RouterLink>

        <BaseButton variant="ghost" size="sm" @click="handleLogout">
          Terminar sessão
        </BaseButton>
      </div>
    </header>

    <main class="mx-auto max-w-7xl px-4 py-8 sm:px-6 lg:px-8">
      <!-- Boas-vindas e ações -->
      <section
        class="flex flex-col gap-6 border-b border-slate-200 pb-8
               dark:border-slate-800 sm:flex-row sm:items-center sm:justify-between"
      >
        <h1 class="text-3xl font-extrabold tracking-tight sm:text-4xl">
          Olá, {{ authStore.user?.name }}.
        </h1>

        <BaseButton
          variant="secondary"
          size="lg"
          class="w-full sm:w-auto"
          @click="isJoinModalOpen = true"
        >
          Entrar numa sala
        </BaseButton>
      </section>
    </main>

    <!-- Modal da US09 -->
    <JoinRoomModal
      :open="isJoinModalOpen"
      @close="isJoinModalOpen = false"
      @joined="enterStudentRoom"
    />
  </div>
</template>
