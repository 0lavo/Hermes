<script setup lang="ts">
import { t } from '@/i18n'
import { ref } from 'vue'
import BaseBadge from '@/components/ui/BaseBadge.vue'
import BaseButton from '@/components/ui/BaseButton.vue'
import BaseInput from '@/components/ui/BaseInput.vue'
import BaseModal from '@/components/ui/BaseModal.vue'
import HermesHeader from '@/components/ui/HermesHeader.vue'
import StudentQuestionCard from '@/components/ui/StudentQuestionCard.vue'
import ThemeToggle from '@/components/ui/ThemeToggle.vue'

const isModalOpen = ref(false)
const sampleEmail = ref('')
const sampleRoomName = ref('')
const modalInput = ref('')
const formFeedback = ref('')
const demoQuestionVoted = ref(false)

const handleDemoSubmit = () => {
  formFeedback.value = `Formulário submetido com sucesso! Sala: "${sampleRoomName.value || 'Sem nome'}"`
}
</script>

<template>
  <div class="min-h-screen bg-paper text-ink transition-colors duration-200">
    <HermesHeader>
      <ThemeToggle />
    </HermesHeader>

    <div class="max-w-5xl mx-auto flex flex-col gap-10 p-6 md:p-10">
      <!-- Cabeçalho -->
      <div class="pb-6 border-b border-rule">
        <span class="text-sm text-biro font-semibold">
          Hermes UI Foundation
        </span>
        <h1 class="text-2xl md:text-3xl font-bold mt-1">
          {{ t('Design System & Component Playground') }}
        </h1>
      </div>

      <!-- Secção 1: Botões e Tipo por Defeito -->
      <section class="rounded-xl border border-rule bg-panel p-6 flex flex-col gap-5">
        <div>
          <h2 class="text-lg font-bold">{{ t('1. BaseButton (Variantes, Tamanhos e Safe Type)') }}</h2>
          <p class="text-sm text-muted">
            {{ t('Todos os botões usam') }} <code class="text-xs bg-panel-2 px-1.5 py-0.5 rounded">type="button"</code> {{ t('por defeito para evitar submissões acidentais.') }}
          </p>
        </div>

        <div class="flex flex-wrap items-center gap-3">
          <BaseButton variant="primary">{{ t('Primary') }}</BaseButton>
          <BaseButton variant="secondary">{{ t('Secondary') }}</BaseButton>
          <BaseButton variant="slate">{{ t('Slate') }}</BaseButton>
          <BaseButton variant="warning">{{ t('Warning') }}</BaseButton>
          <BaseButton variant="danger">{{ t('Danger') }}</BaseButton>
          <BaseButton variant="ghost">{{ t('Ghost') }}</BaseButton>
          <BaseButton disabled>{{ t('Disabled') }}</BaseButton>
        </div>

        <div class="flex flex-wrap items-center gap-3 pt-2 border-t border-rule">
          <BaseButton size="sm">{{ t('Small (sm)') }}</BaseButton>
          <BaseButton size="md">{{ t('Medium (md)') }}</BaseButton>
          <BaseButton size="lg">{{ t('Large (lg)') }}</BaseButton>
        </div>
      </section>

      <!-- Secção 2: Badges -->
      <section class="rounded-xl border border-rule bg-panel p-6 flex flex-col gap-4">
        <div>
          <h2 class="text-lg font-bold">{{ t('2. BaseBadge (Estados Semânticos)') }}</h2>
          <p class="text-sm text-muted">
            {{ t('Indicadores de estado de sala e etiquetas de tópico.') }}
          </p>
        </div>

        <div class="flex flex-wrap items-center gap-3">
          <BaseBadge variant="live">{{ t('Live') }}</BaseBadge>
          <BaseBadge variant="ready">{{ t('Ready') }}</BaseBadge>
          <BaseBadge variant="ended">{{ t('Ended') }}</BaseBadge>
          <BaseBadge variant="tag">{{ t('#EngenhariaDeSoftware') }}</BaseBadge>
        </div>
      </section>

      <!-- Secção 3: Formulários (BaseInput) -->
      <section class="rounded-xl border border-rule bg-panel p-6 md:p-8 flex flex-col gap-5">
        <h2 class="text-xl font-bold text-ink">
          {{ t('3. Formulários (BaseInput)') }}
        </h2>

        <form @submit.prevent="handleDemoSubmit" class="flex flex-col gap-5 max-w-md">
          <BaseInput
            id="test-email"
            v-model="sampleEmail"
            type="email"
            :label="t('EMAIL DO UTILIZADOR')"
            placeholder="dr.lee@university.edu"
          />

          <BaseInput
            id="test-question"
            v-model="sampleRoomName"
            type="textarea"
            :rows="4"
            :label="t('pergunta')"
            :placeholder="t('Type your question here...')"
          />

          <div class="flex flex-wrap items-center gap-3 pt-1">
            <BaseButton type="submit" variant="primary">
              {{ t('Enviar') }}
            </BaseButton>
            <BaseButton
              variant="secondary"
              @click="formFeedback = 'Ação cancelada (o formulário não foi submetido).'"
            >
              {{ t('Cancelar') }}
            </BaseButton>
          </div>
        </form>

        <p
          v-if="formFeedback"
          class="text-sm font-medium text-biro bg-biro-soft border border-biro/30 rounded-xl px-4 py-2.5 max-w-md"
        >
          {{ formFeedback }}
        </p>
      </section>

      <!-- Secção 4: Modal Interativo -->
      <section class="rounded-xl border border-rule bg-panel p-6 flex flex-col gap-4">
        <div>
          <h2 class="text-lg font-bold">{{ t('4. BaseModal (Fecho com Esc, Overlay ou Botão)') }}</h2>
          <p class="text-sm text-muted">
            {{ t('Abre o modal abaixo e testa fechar pressionando a tecla') }} <kbd class="text-xs px-1.5 py-0.5 rounded border border-rule-strong bg-panel-2">Esc</kbd>.
          </p>
        </div>

        <div>
          <BaseButton variant="primary" @click="isModalOpen = true">
            {{ t('Abrir Modal de Teste') }}
          </BaseButton>
        </div>
      </section>

      <!-- Secção 5: StudentQuestionCard (Público vs. Anónimo) -->
      <section class="flex flex-col gap-4">
        <div>
          <h2 class="text-lg font-bold">{{ t('5. StudentQuestionCard (Autor Visível vs. Anónimo)') }}</h2>
          <p class="text-sm text-muted">
            {{ t('Testa o voto (dimensões fixas antes/depois) e verifica que o cartão anónimo oculta o nome real do autor.') }}
          </p>
        </div>

        <div class="flex flex-col gap-4">
          <StudentQuestionCard
            author="Mariana Silva"
            :anonymous="false"
            question="Qual é a diferença prática entre autenticação baseada em sessão e JWT neste projeto?"
            :votes="demoQuestionVoted ? 13 : 12"
            :voted-by-me="demoQuestionVoted"
            @vote="demoQuestionVoted = !demoQuestionVoted"
            tag="Segurança"
            status="live"
            :status-text="t('Open')"
          />

          <StudentQuestionCard
            author="João Pedro Costa"
            :anonymous="true"
            :disabled="true"
            question="O exame final vai incluir matéria das aulas práticas de Docker e CI/CD?"
            :votes="27"
            tag="Avaliação"
            status="answered"
          />
        </div>
      </section>
    </div>

    <!-- Modal de Teste -->
    <BaseModal
      :open="isModalOpen"
      :title="t('Criar Nova Sala (Teste)')"
      @close="isModalOpen = false"
    >
      <div class="flex flex-col gap-4">
        <p class="text-sm text-graphite">
          {{ t('Este modal fecha ao clicar no') }} <strong>✕</strong>{{ t(', ao clicar fora da janela ou ao carregar na tecla') }} <strong>Esc</strong>.
        </p>

        <BaseInput
          id="modal-code-input"
          v-model="modalInput"
          :label="t('Código de Acesso da Sala')"
          :placeholder="t('Ex: HERMES-2026')"
        />

        <div class="flex justify-end gap-3 pt-2">
          <BaseButton variant="secondary" @click="isModalOpen = false">
            {{ t('Cancelar') }}
          </BaseButton>
          <BaseButton variant="primary" @click="isModalOpen = false">
            {{ t('Confirmar') }}
          </BaseButton>
        </div>
      </div>
    </BaseModal>
  </div>
</template>
