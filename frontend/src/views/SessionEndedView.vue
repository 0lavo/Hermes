<script setup lang="ts">
import { t } from '@/i18n'
import { ref } from 'vue'

import JoinRoomModal from '@/components/rooms/JoinRoomModal.vue'
import BaseButton from '@/components/ui/BaseButton.vue'
import HermesHeader from '@/components/ui/HermesHeader.vue'
import { useStudentRoomNavigation } from '@/composables/useStudentRoomNavigation'

const isJoinOpen = ref(false)
const { enterStudentRoom } = useStudentRoomNavigation()
</script>

<template>
  <div class="min-h-dvh flex flex-col">
    <HermesHeader />

    <main class="flex flex-1 items-center justify-center px-6 pb-24 pt-12 text-center">
      <div class="w-full max-w-2xl">
        <h1 class="text-4xl font-bold tracking-tight text-ink text-balance sm:text-6xl">
          {{ t('That’s a wrap. Stay curious.') }}
        </h1>

        <p class="mt-5 text-base text-muted sm:text-lg">
          {{ t('Your teacher has ended this session.') }}
        </p>

        <div class="mx-auto mt-8 flex w-fit max-w-full flex-col items-center gap-4">
          <BaseButton size="lg" @click="isJoinOpen = true">
            {{ t('Join another classroom') }}
          </BaseButton>

          <RouterLink
            :to="{ name: 'MyRooms' }"
            class="rounded-sm text-sm font-semibold text-biro underline-offset-4 hover:underline"
          >
            {{ t('My Rooms') }}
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
