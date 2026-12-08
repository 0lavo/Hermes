<script setup lang="ts">
import { ref } from 'vue'
import { useRouter } from 'vue-router'
import hermesBird from '@/assets/hermesBird.svg'
import BaseButton from '@/components/ui/BaseButton.vue'
import BaseInput from '@/components/ui/BaseInput.vue'
import BaseModal from '@/components/ui/BaseModal.vue'
import ThemeToggle from '@/components/ui/ThemeToggle.vue'
import HermesHeader from '@/components/ui/HermesHeader.vue'

interface PreviewQuestion {
  id: number
  author: string
  anonymous: boolean
  timeAgo: string
  question: string
  votes: number
  voted: boolean
  answered?: boolean
}

const router = useRouter()
const joinModalOpen = ref(false)
const roomCode = ref('')
const quickQuestion = ref('')

const previewQuestions = ref<PreviewQuestion[]>([
  {
    id: 1,
    author: 'Mariana Silva',
    anonymous: false,
    timeAgo: '2m ago',
    question: 'What is the practical difference between session auth and JWT here?',
    votes: 13,
    voted: true,
  },
  {
    id: 2,
    author: 'Anonymous',
    anonymous: true,
    timeAgo: '4m ago',
    question: 'Can we walk through the last example one more time?',
    votes: 8,
    voted: false,
  },
  {
    id: 3,
    author: 'Anonymous',
    anonymous: true,
    timeAgo: '6m ago',
    question: 'How should we apply this pattern in our current project?',
    votes: 5,
    voted: false,
  },
  {
    id: 4,
    author: 'Tiago Ferreira',
    anonymous: false,
    timeAgo: '9m ago',
    question: 'Where do we put the connection string?',
    votes: 7,
    voted: false,
    answered: true,
  },
])

function scrollToSection(sectionId: string) {
  const target = document.getElementById(sectionId)
  target?.scrollIntoView({ behavior: 'smooth', block: 'start' })
}

function goToRegister() {
  router.push('/register')
}

function goToLogin() {
  router.push('/login')
}

function togglePreviewVote(item: PreviewQuestion) {
  if (item.answered) return
  if (item.voted) {
    item.votes = Math.max(0, item.votes - 1)
    item.voted = false
  } else {
    item.votes += 1
    item.voted = true
  }
}

function handleQuickSend() {
  const trimmed = quickQuestion.value.trim()
  if (!trimmed) return

  previewQuestions.value.unshift({
    id: Date.now(),
    author: 'Anonymous',
    anonymous: true,
    timeAgo: 'Just now',
    question: trimmed,
    votes: 1,
    voted: true,
  })
  quickQuestion.value = ''
}

function handleJoinRoom() {
  if (!roomCode.value.trim()) return
  joinModalOpen.value = false
}

const steps = [
  {
    title: 'Join a Room in Seconds',
    description:
      'Enter a live session via a short room code or direct link without lengthy sign-ups or setup friction.',
    icon: 'door',
  },
  {
    title: 'Ask Questions Without Hesitation',
    description:
      'Post questions openly or anonymously the moment a concept feels unclear, before confusion spreads.',
    icon: 'chat',
  },
  {
    title: 'Prioritize and Learn Together',
    description:
      'Upvote shared questions so hosts answer what matters most to the audience and build collective clarity.',
    icon: 'spark',
  },
]

const features = [
  {
    title: 'Real-Time Question Flow',
    description:
      'Keep every participant synced as questions arrive and get answered live, avoiding repeated explanations.',
    icon: 'bolt',
  },
  {
    title: 'Anonymous Participation',
    description:
      'Give quieter attendees and beginners a safe space to speak up so real blockers surface early.',
    icon: 'shield',
  },
  {
    title: 'Community Upvoting',
    description:
      'Let audience demand highlight high-impact questions automatically so sessions focus on top priorities.',
    icon: 'upvote',
  },
  {
    title: 'Session Recap & History',
    description:
      'Keep questions and answers accessible after the session wraps so everyone can revisit key takeaways.',
    icon: 'layers',
    // Ainda não existe histórico de sessões no produto.
    planned: true,
  },
]
</script>

<template>
  <div class="min-h-screen flex flex-col">
    <HermesHeader>
      <BaseButton
        variant="ghost"
        size="sm"
        class="max-sm:hidden!"
        @click="scrollToSection('how-it-works')"
      >
        How It Works
      </BaseButton>

      <BaseButton
        variant="ghost"
        size="sm"
        class="max-sm:hidden!"
        @click="scrollToSection('features')"
      >
        Features
      </BaseButton>

      <ThemeToggle />
    </HermesHeader>

    <!-- Abertura: a promessa e o produto a funcionar, lado a lado -->
    <section class="px-4 sm:px-6">
      <div
        class="max-w-6xl mx-auto grid grid-cols-1 lg:grid-cols-[1.05fr_1fr] items-center gap-12 lg:gap-16 py-12 sm:py-16 lg:py-20"
      >
        <div class="flex flex-col items-start">
          <!-- O SVG traz muita margem branca: o zoom enquadra o pássaro no círculo. -->
          <div class="mb-6 size-36 overflow-hidden rounded-full border border-rule bg-[#fefefe] sm:size-44">
            <img
              :src="hermesBird"
              alt="Hermes messenger bird mascot"
              class="size-full scale-125 select-none object-cover"
            />
          </div>

          <h1
            class="text-5xl sm:text-6xl lg:text-7xl font-extrabold tracking-tight leading-[1.02] text-ink"
          >
            No question<br />
            should go<br />
            <span class="relative inline-block">
              unanswered.
              <svg
                class="pen-tick absolute -bottom-3 left-0 h-4 w-full text-pen"
                viewBox="0 0 300 16"
                preserveAspectRatio="none"
                fill="none"
                aria-hidden="true"
              >
                <path
                  d="M3 11C70 5 150 3 297 8"
                  stroke="currentColor"
                  stroke-width="4"
                  stroke-linecap="round"
                  pathLength="48"
                />
              </svg>
            </span>
          </h1>

          <p class="mt-8 max-w-lg text-lg text-muted leading-relaxed">
            Participate, clear up doubts, and learn together in real time.
          </p>

          <div class="mt-8 flex w-full flex-col gap-3 sm:w-auto sm:flex-row">
            <BaseButton variant="primary" size="lg" @click="goToRegister">
              Get started
            </BaseButton>

            <BaseButton variant="secondary" size="lg" @click="goToLogin">
              I already have an account
            </BaseButton>
          </div>

          <div class="mt-4 flex flex-wrap gap-1 sm:hidden">
            <BaseButton variant="ghost" size="sm" @click="scrollToSection('how-it-works')">
              How It Works
            </BaseButton>
            <BaseButton variant="ghost" size="sm" @click="scrollToSection('features')">
              Explore Features
            </BaseButton>
          </div>
        </div>

        <!-- Sala de demonstração interativa -->
        <div class="rounded-xl border border-rule bg-panel shadow-[0_12px_32px_-16px_rgb(11_14_20/0.25)]">
          <div class="flex items-start justify-between gap-3 border-b border-rule px-5 py-4">
            <div class="min-w-0">
              <h2 class="text-lg font-bold text-ink">Software Engineering</h2>
              <p class="mt-0.5 text-sm text-muted tabular-nums">
                Room 482916 · 24 participants
              </p>
            </div>
            <div class="flex shrink-0 items-center gap-2">
              <span class="rounded-md bg-panel-2 px-2 py-1 text-xs font-semibold text-muted">Demo</span>
              <span class="inline-flex items-center gap-1.5 rounded-md bg-live-soft px-2 py-1 text-xs font-semibold text-live">
                <span class="h-1.5 w-1.5 rounded-full bg-live animate-pulse motion-reduce:animate-none" />
                Live session
              </span>
            </div>
          </div>

          <TransitionGroup tag="ul" move-class="transition-transform duration-200 ease-out" class="divide-y divide-rule">
            <li
              v-for="q in previewQuestions"
              :key="q.id"
              :class="['relative flex items-center gap-4 px-5 py-3.5', q.answered ? 'bg-panel-2' : '']"
            >
              <button
                type="button"
                @click="togglePreviewVote(q)"
                :aria-pressed="q.voted"
                :aria-label="q.voted ? 'Remove your vote' : 'Vote for this question'"
                :disabled="q.answered"
                :class="[
                  'flex h-14 w-12 shrink-0 flex-col items-center justify-center rounded-lg border',
                  'cursor-pointer select-none transition-colors duration-150 disabled:cursor-default',
                  q.answered
                    ? 'border-rule text-muted'
                    : q.voted
                      ? 'border-biro bg-biro text-on-biro'
                      : 'border-rule-strong bg-panel text-biro hover:border-biro hover:bg-biro-soft',
                ]"
              >
                <svg v-if="q.voted" class="h-3.5 w-3.5" fill="none" viewBox="0 0 24 24" stroke="currentColor" stroke-width="2.5" aria-hidden="true">
                  <path stroke-linecap="round" stroke-linejoin="round" d="M5 13l4 4L19 7" />
                </svg>
                <svg v-else-if="!q.answered" class="h-3.5 w-3.5" fill="none" viewBox="0 0 24 24" stroke="currentColor" stroke-width="2.25" aria-hidden="true">
                  <path stroke-linecap="round" stroke-linejoin="round" d="M5 15l7-7 7 7" />
                </svg>
                <span class="mt-0.5 text-sm font-bold leading-tight tabular-nums">{{ q.votes }}</span>
              </button>

              <svg
                v-if="q.answered"
                class="pen-tick pointer-events-none absolute left-3 top-2 h-11 w-14 text-pen"
                viewBox="0 0 48 36"
                fill="none"
                aria-hidden="true"
              >
                <path d="M5 19c4 3 7 7 10 12C21 19 30 9 43 4" pathLength="48" stroke="currentColor" stroke-width="3.5" stroke-linecap="round" stroke-linejoin="round" />
              </svg>

              <div class="min-w-0 flex-1">
                <p :class="['text-[15px] font-semibold leading-snug', q.answered ? 'text-muted' : 'text-ink']">
                  {{ q.question }}
                </p>
                <p class="mt-1 text-xs text-muted">
                  {{ q.author }} · {{ q.answered ? 'Answered' : q.timeAgo }}
                </p>
              </div>
            </li>
          </TransitionGroup>

          <form
            @submit.prevent="handleQuickSend"
            class="flex items-center gap-2 border-t border-rule px-5 py-3"
          >
            <label for="quick-question-input" class="sr-only">
              Type a sample question
            </label>
            <input
              id="quick-question-input"
              name="quickQuestion"
              v-model="quickQuestion"
              type="text"
              placeholder="Try typing a question here..."
              class="min-h-11 flex-1 rounded-lg border border-rule-strong bg-panel px-3 text-sm text-ink placeholder:text-muted focus:outline-none focus:border-biro focus:ring-2 focus:ring-biro/20"
            />
            <button
              type="submit"
              aria-label="Send sample question"
              class="inline-flex h-11 w-11 items-center justify-center rounded-lg bg-biro text-on-biro transition-colors duration-150 hover:bg-biro-hover cursor-pointer"
            >
              <svg class="h-4 w-4" fill="none" viewBox="0 0 24 24" stroke="currentColor" stroke-width="2" aria-hidden="true">
                <path stroke-linecap="round" stroke-linejoin="round" d="M6 12L3.269 3.126A59.768 59.768 0 0121.485 12 59.77 59.77 0 013.27 20.876L5.999 12zm0 0h7.5" />
              </svg>
            </button>
          </form>
        </div>
      </div>
    </section>

    <!-- Como funciona: três passos em sequência -->
    <section id="how-it-works" class="scroll-mt-6 border-t border-rule bg-panel px-4 sm:px-6 py-16 sm:py-24">
      <div class="max-w-6xl mx-auto">
        <div class="max-w-xl mb-12">
          <h2 class="text-3xl sm:text-4xl font-extrabold tracking-tight text-ink">
            How It Works
          </h2>
          <p class="mt-3 text-muted">
            Move from initial curiosity to shared clarity in a few straightforward steps.
          </p>
        </div>

        <ol class="grid grid-cols-1 md:grid-cols-3 gap-10 md:gap-8">
          <li
            v-for="(step, index) in steps"
            :key="step.title"
            class="border-t-2 border-ink pt-5"
          >
            <span class="block text-5xl font-extrabold leading-none text-biro tabular-nums" aria-hidden="true">
              {{ index + 1 }}
            </span>
            <h3 class="mt-5 text-xl font-bold text-ink">
              {{ step.title }}
            </h3>
            <p class="mt-2 text-[15px] text-muted leading-relaxed">
              {{ step.description }}
            </p>
          </li>
        </ol>
      </div>
    </section>

    <!-- Funcionalidades -->
    <section id="features" class="scroll-mt-6 px-4 sm:px-6 py-16 sm:py-24">
      <div class="max-w-6xl mx-auto grid grid-cols-1 lg:grid-cols-[1fr_2fr] gap-10 lg:gap-16">
        <div>
          <h2 class="text-3xl sm:text-4xl font-extrabold tracking-tight text-ink">
            Features Built for Impact
          </h2>
          <p class="mt-3 text-muted">
            See how live question cards, voting, and anonymity keep every session engaging.
          </p>
        </div>

        <dl class="grid grid-cols-1 sm:grid-cols-2 gap-x-10">
          <div
            v-for="item in features"
            :key="item.title"
            class="border-t border-rule py-6"
          >
            <dt class="flex items-center gap-2.5 text-lg font-bold text-ink">
              <svg
                v-if="item.icon === 'bolt'"
                class="h-5 w-5 shrink-0 text-biro"
                fill="none"
                viewBox="0 0 24 24"
                stroke="currentColor"
                stroke-width="1.75"
                aria-hidden="true"
              >
                <path stroke-linecap="round" stroke-linejoin="round" d="M13 2L3 14h9l-1 8 10-12h-9l1-8z" />
              </svg>
              <svg
                v-else-if="item.icon === 'shield'"
                class="h-5 w-5 shrink-0 text-biro"
                fill="none"
                viewBox="0 0 24 24"
                stroke="currentColor"
                stroke-width="1.75"
                aria-hidden="true"
              >
                <path stroke-linecap="round" stroke-linejoin="round" d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z" />
                <path stroke-linecap="round" stroke-linejoin="round" d="M9 12l2 2 4-4" />
              </svg>
              <svg
                v-else-if="item.icon === 'upvote'"
                class="h-5 w-5 shrink-0 text-biro"
                fill="none"
                viewBox="0 0 24 24"
                stroke="currentColor"
                stroke-width="1.75"
                aria-hidden="true"
              >
                <path stroke-linecap="round" stroke-linejoin="round" d="M5 15l7-7 7 7" />
              </svg>
              <svg
                v-else
                class="h-5 w-5 shrink-0 text-biro"
                fill="none"
                viewBox="0 0 24 24"
                stroke="currentColor"
                stroke-width="1.75"
                stroke-linejoin="round"
                aria-hidden="true"
              >
                <polygon points="12 2 2 7 12 12 22 7 12 2" />
                <polyline points="2 17 12 22 22 17" />
                <polyline points="2 12 12 17 22 12" />
              </svg>
              {{ item.title }}
              <span
                v-if="item.planned"
                class="rounded-md bg-panel-2 px-2 py-1 text-xs font-semibold text-muted"
              >
                Planned
              </span>
            </dt>
            <dd class="mt-2 text-[15px] text-muted leading-relaxed">
              {{ item.description }}
            </dd>
          </div>
        </dl>
      </div>
    </section>

    <footer class="mt-auto border-t border-rule bg-panel px-4 sm:px-6 py-8">
      <div
        class="max-w-6xl mx-auto flex flex-col sm:flex-row items-center justify-between gap-4 text-sm text-muted"
      >
        <span class="text-xl font-extrabold tracking-tight text-biro">
          hermes
        </span>
        <p>© {{ new Date().getFullYear() }} hermes. All rights reserved.</p>
      </div>
    </footer>

    <BaseModal
      :open="joinModalOpen"
      title="Join a Room"
      @close="joinModalOpen = false"
    >
      <form @submit.prevent="handleJoinRoom" class="flex flex-col gap-4">
        <BaseInput
          id="room-code-input"
          v-model="roomCode"
          label="Room Code"
          placeholder="e.g. HRM-2026"
          hint="Enter the room code shared for your session."
          required
        />

        <div class="flex justify-end gap-3 mt-2">
          <BaseButton
            variant="ghost"
            type="button"
            @click="joinModalOpen = false"
          >
            Cancel
          </BaseButton>
          <BaseButton variant="primary" type="submit">
            Join Room
          </BaseButton>
        </div>
      </form>
    </BaseModal>
  </div>
</template>
