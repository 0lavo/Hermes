<script setup lang="ts">
import { ref } from 'vue'

import JoinRoomModal from '@/components/rooms/JoinRoomModal.vue'
import BaseBadge from '@/components/ui/BaseBadge.vue'
import BaseButton from '@/components/ui/BaseButton.vue'
import HermesHeader from '@/components/ui/HermesHeader.vue'
import { useStudentRoomNavigation } from '@/composables/useStudentRoomNavigation'

const isJoinOpen = ref(false)
const { enterStudentRoom } = useStudentRoomNavigation()
</script>

<template>
  <div class="min-h-dvh flex flex-col bg-slate-50 text-slate-900 dark:bg-slate-950 dark:text-slate-100">
    <HermesHeader />

    <main class="flex flex-1 items-center justify-center px-6 pb-24 pt-12 text-center">
      <div class="w-full max-w-2xl">
        <BaseBadge variant="ended" dot>Session ended</BaseBadge>

        <h1 class="mt-5 text-4xl font-bold tracking-tight sm:text-6xl">
          That’s a wrap. Stay curious.
        </h1>

        <p class="mt-5 text-base text-slate-600 dark:text-slate-400 sm:text-lg">
          Your teacher has ended this session.
        </p>

        <div class="mx-auto mt-8 flex w-fit max-w-full flex-col items-center gap-4">
          <BaseButton size="lg" @click="isJoinOpen = true">
            Join another classroom
          </BaseButton>

          <RouterLink
            :to="{ name: 'MyRooms' }"
            class="rounded-sm text-sm font-semibold text-slate-600 underline-offset-4 hover:underline
                   focus-visible:outline-2 focus-visible:outline-indigo-500 dark:text-slate-300"
          >
            My Rooms
          </RouterLink>
        </div>
      </div>
    </main>

    <JoinRoomModal
      :open="isJoinOpen"
      @close="isJoinOpen = false"
      @joined="enterStudentRoom"
    />
  </div>
</template>
