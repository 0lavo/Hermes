<script setup lang="ts">
import { t } from '@/i18n'
import { computed, ref, useId, watch } from 'vue'

type InputType =
  | 'text'
  | 'email'
  | 'password'
  | 'number'
  | 'tel'
  | 'url'
  | 'search'
  | 'textarea'

interface Props {
  modelValue?: string
  label?: string
  id?: string
  type?: InputType
  placeholder?: string
  disabled?: boolean
  rows?: number
  error?: string
  hint?: string
  required?: boolean
  autocomplete?: string
  maxlength?: number
  inputmode?: 'text' | 'numeric' | 'decimal' | 'tel' | 'email' | 'search' | 'url' | 'none'
  passwordToggle?: boolean
}

const props = withDefaults(defineProps<Props>(), {
  modelValue: '',
  type: 'text',
  disabled: false,
  rows: 4,
  required: false,
  passwordToggle: false,
})

const emit = defineEmits<{
  (e: 'update:modelValue', value: string): void
}>()

const fallbackId = useId()
const showPassword = ref(false)

const resolvedId = computed(() => props.id ?? fallbackId)

const isPasswordField = computed(() => props.type === 'password' && props.passwordToggle)

const effectiveInputType = computed(() => {
  if (props.type === 'password' && props.passwordToggle) {
    return showPassword.value ? 'text' : 'password'
  }
  return props.type
})

watch(
  () => props.type,
  (newType) => {
    if (newType !== 'password') {
      showPassword.value = false
    }
  },
)

const descriptionId = computed(() => `${resolvedId.value}-description`)

const hasDescription = computed(() => !!props.error || !!props.hint)

const inputClasses = computed(() => [
  'w-full rounded-lg border bg-panel',
  isPasswordField.value ? 'pl-3.5 pr-11 py-2.5' : 'px-3.5 py-2.5',
  'text-[15px] text-ink',
  'placeholder:text-muted',
  'focus:outline-none focus:ring-2 transition-colors duration-150',
  'disabled:opacity-50 disabled:cursor-not-allowed',
  props.error
    ? 'border-pen focus:ring-pen/30'
    : 'border-rule-strong focus:border-biro focus:ring-biro/20',
])

function handleInput(event: Event) {
  const target = event.target as HTMLInputElement | HTMLTextAreaElement
  emit('update:modelValue', target.value)
}
</script>

<template>
  <div class="flex flex-col gap-2">
    <label
      v-if="label"
      :for="resolvedId"
      class="text-[13px] font-semibold text-ink cursor-pointer"
    >
      {{ label }}
      <span v-if="required" class="text-pen">*</span>
    </label>

    <textarea
      v-if="type === 'textarea'"
      :id="resolvedId"
      :rows="rows"
      :value="modelValue"
      :placeholder="placeholder"
      :disabled="disabled"
      :required="required"
      :aria-invalid="!!error"
      :aria-describedby="hasDescription ? descriptionId : undefined"
      :class="inputClasses"
      @input="handleInput"
    />

    <div v-else class="relative flex items-center">
      <input
        :id="resolvedId"
        :type="effectiveInputType"
        :value="modelValue"
        :placeholder="placeholder"
        :disabled="disabled"
        :required="required"
        :autocomplete="autocomplete"
        :aria-invalid="!!error"
        :aria-describedby="hasDescription ? descriptionId : undefined"
        :class="[inputClasses, 'min-h-[44px]']"
        :maxlength="maxlength"
        :inputmode="inputmode"
        @input="handleInput"
      />

      <button
        v-if="isPasswordField"
        type="button"
        :disabled="disabled"
        :aria-label="showPassword ? t('Ocultar palavra-passe') : t('Mostrar palavra-passe')"
        :aria-pressed="showPassword"
        @click="showPassword = !showPassword"
        class="absolute right-1.5 inline-flex h-9 w-9 items-center justify-center rounded-md text-muted transition-colors duration-150 hover:bg-panel-2 hover:text-ink focus:outline-none focus:ring-2 focus:ring-biro/30 disabled:pointer-events-none disabled:opacity-50 cursor-pointer"
      >
        <svg
          v-if="showPassword"
          class="h-4 w-4"
          fill="none"
          viewBox="0 0 24 24"
          stroke="currentColor"
          stroke-width="1.75"
          aria-hidden="true"
        >
          <path
            stroke-linecap="round"
            stroke-linejoin="round"
            d="M3.98 8.223A10.477 10.477 0 001.934 12C3.226 16.338 7.244 19.5 12 19.5c.993 0 1.953-.138 2.863-.395M6.228 6.228A10.45 10.45 0 0112 4.5c4.756 0 8.773 3.162 10.065 7.498a10.523 10.523 0 01-4.293 5.774M6.228 6.228L3 3m3.228 3.228l3.65 3.65m7.894 7.894L21 21m-3.228-3.228l-3.65-3.65m0 0a3 3 0 10-4.243-4.243m4.242 4.242L9.88 9.88"
          />
        </svg>

        <svg
          v-else
          class="h-4 w-4"
          fill="none"
          viewBox="0 0 24 24"
          stroke="currentColor"
          stroke-width="1.75"
          aria-hidden="true"
        >
          <path
            stroke-linecap="round"
            stroke-linejoin="round"
            d="M2.036 12.322a1.012 1.012 0 010-.639C3.423 7.51 7.36 4.5 12 4.5c4.638 0 8.573 3.007 9.963 7.178.07.207.07.431 0 .639C20.577 16.49 16.64 19.5 12 19.5c-4.638 0-8.573-3.007-9.963-7.178z"
          />
          <path
            stroke-linecap="round"
            stroke-linejoin="round"
            d="M15 12a3 3 0 11-6 0 3 3 0 016 0z"
          />
        </svg>
      </button>
    </div>

    <p
      v-if="hasDescription"
      :id="descriptionId"
      :class="['text-xs', error ? 'text-pen' : 'text-muted']"
    >
      {{ error || hint }}
    </p>
  </div>
</template>