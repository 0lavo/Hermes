
<script setup lang="ts">
import { computed, useId } from 'vue'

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
}

const props = withDefaults(defineProps<Props>(), {
  modelValue: '',
  type: 'text',
  disabled: false,
  rows: 4,
  required: false,
})

const emit = defineEmits<{
  (e: 'update:modelValue', value: string): void
}>()

const fallbackId = useId()

const resolvedId = computed(() => props.id ?? fallbackId)

const descriptionId = computed(
  () => `${resolvedId.value}-description`
)

const hasDescription = computed(
  () => !!props.error || !!props.hint
)

const inputClasses = computed(() => [
  'w-full rounded-lg border bg-panel',
  'px-3.5 py-2.5 text-[15px] text-ink',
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

    <!-- Label -->
    <label
      v-if="label"
      :for="resolvedId"
      class="text-[13px] font-semibold text-ink cursor-pointer"
    >
      {{ label }}

      <span v-if="required" class="text-pen">
        *
      </span>
    </label>

    <!-- Textarea -->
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

    <!-- Input -->
    <input
      v-else
      :id="resolvedId"
      :type="type"
      :value="modelValue"
      :placeholder="placeholder"
      :disabled="disabled"
      :required="required"
      :autocomplete="autocomplete"
      :aria-invalid="!!error"
      :aria-describedby="hasDescription ? descriptionId : undefined"
      :class="[
        inputClasses,
        'min-h-[44px]'
      ]"
      :maxlength="maxlength"
      :inputmode="inputmode"
      @input="handleInput"
    />

    <!-- Hint / Error -->
    <p
      v-if="hasDescription"
      :id="descriptionId"
      :class="[
        'text-xs',
        error ? 'text-pen' : 'text-muted'
      ]"
    >
      {{ error || hint }}
    </p>

  </div>
</template>
