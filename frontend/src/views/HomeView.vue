
<script setup lang="ts">
import { t } from '@/i18n'
import { ref } from 'vue'
import { useRouter } from 'vue-router'
import { useAuthStore } from '@/stores/auth'
import { useStudentRoomNavigation } from '@/composables/useStudentRoomNavigation'
import BaseButton from '@/components/ui/BaseButton.vue'
import HermesHeader from '@/components/ui/HermesHeader.vue'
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
  <div class="min-h-screen">
    <!-- Cabeçalho -->
    <HermesHeader>
      <BaseButton variant="ghost" size="sm" @click="handleLogout">
        {{ t('Terminar sessão') }}
      </BaseButton>
    </HermesHeader>

    <main class="mx-auto max-w-7xl px-4 py-8 sm:px-6 lg:px-8">
      <!-- Boas-vindas e ações -->
      <section
        class="flex flex-col gap-6 border-b border-rule pb-8 sm:flex-row sm:items-center sm:justify-between"
      >
        <h1 class="text-3xl font-bold tracking-tight text-ink sm:text-4xl">
          {{ t('Olá,') }} {{ authStore.user?.name }}.
        </h1>

        <BaseButton
          variant="secondary"
          size="lg"
          class="w-full sm:w-auto"
          @click="isJoinModalOpen = true"
        >
          {{ t('Entrar numa sala') }}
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
