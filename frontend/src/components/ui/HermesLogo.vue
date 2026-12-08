<script setup lang="ts">
import { useAuthStore } from '@/stores/auth'

const authStore = useAuthStore()
</script>

<template>
  <RouterLink
    :to="{ name: authStore.isAuthenticated ? 'MyRooms' : 'home' }"
    :aria-label="authStore.isAuthenticated ? 'My Rooms' : 'Hermes homepage'"
    class="rounded-sm text-[28px] leading-none font-extrabold tracking-tight text-biro select-none"
  >
    hermes
  </RouterLink>
</template>
