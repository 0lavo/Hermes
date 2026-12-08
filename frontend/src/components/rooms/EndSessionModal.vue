<script setup lang="ts">
import BaseButton from '@/components/ui/BaseButton.vue'
import BaseModal from '@/components/ui/BaseModal.vue'

withDefaults(defineProps<{
  open: boolean
  roomName?: string
  ending: boolean
  error?: string
  title?: string
  danger?: boolean
}>(), {
  title: 'End session',
  danger: true,
})

const emit = defineEmits<{
  close: []
  confirm: []
}>()

function close() {
  emit('close')
}
</script>

<template>
  <BaseModal
    :open="open"
    :title="title"
    :close-on-backdrop="!ending"
    :close-on-escape="!ending"
    @close="!ending && close()"
  >
    <p class="mb-5 text-sm text-graphite">
      Are you sure you want to end
      <strong class="text-ink">{{ roomName }}</strong>?
    </p>

    <p v-if="error" role="alert" class="mb-4 rounded-lg bg-pen-soft p-3 text-sm font-medium text-pen">
      {{ error }}
    </p>

    <div class="flex flex-col-reverse justify-end gap-2.5 sm:flex-row">
      <BaseButton variant="secondary" class="w-full sm:w-auto" :disabled="ending" @click="close">
        Cancel
      </BaseButton>
      <BaseButton
        :variant="danger ? 'danger' : 'primary'"
        class="w-full sm:w-auto"
        :disabled="ending"
        @click="emit('confirm')"
      >
        {{ ending ? 'Ending...' : title }}
      </BaseButton>
    </div>
  </BaseModal>
</template>
