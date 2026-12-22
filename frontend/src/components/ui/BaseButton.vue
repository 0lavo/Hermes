<script setup lang="ts">
interface Props {
  variant?: 'primary' | 'secondary' | 'slate' | 'danger' | 'warning' | 'ghost'
  size?: 'sm' | 'md' | 'lg'
  disabled?: boolean
  block?: boolean
  type?: 'button' | 'submit' | 'reset'
}

withDefaults(defineProps<Props>(), {
  variant: 'primary',
  size: 'md',
  disabled: false,
  block: false,
  type: 'button',
})
</script>

<template>
  <button
    :type="type"
    :disabled="disabled"
    :class="[
      'inline-flex items-center justify-center gap-2 rounded-lg font-semibold select-none cursor-pointer',
      'transition-colors duration-150 ease-out motion-reduce:transition-none active:translate-y-px',
      'focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-biro',

      // Tamanhos
      size === 'sm' ? 'text-[13px] px-3 py-1.5 min-h-9' : '',
      size === 'md' ? 'text-sm px-4 py-2.5 min-h-11' : '',
      size === 'lg' ? 'text-[15px] px-5 py-3 min-h-12' : '',

      // Variantes
      !disabled && variant === 'primary'
        ? 'bg-biro text-on-biro hover:bg-biro-hover' : '',
      !disabled && variant === 'secondary'
        ? 'bg-panel text-ink border border-rule-strong hover:border-biro hover:text-biro' : '',
      // Tinta escura: o inverso do papel em cada tema.
      !disabled && variant === 'slate'
        ? 'bg-ink text-paper hover:opacity-90' : '',
      !disabled && variant === 'danger'
        ? 'bg-pen text-on-pen hover:bg-pen-hover' : '',
      !disabled && variant === 'warning'
        ? 'bg-pen-soft text-pen border border-pen/40 hover:border-pen' : '',
      !disabled && variant === 'ghost'
        ? 'bg-transparent text-graphite hover:bg-panel-2 hover:text-ink' : '',

      // Estado desativado
      disabled
        ? 'bg-panel-2 text-muted border border-rule cursor-not-allowed active:translate-y-0' : '',

      block ? 'w-full' : '',
    ]"
  >
    <slot />
  </button>
</template>