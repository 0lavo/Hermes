import { defineComponent, h } from 'vue'
import { createRouter, createWebHistory } from 'vue-router'
import HomeHermes from '../views/HomeHermes.vue'
import HomeView from '../views/HomeView.vue'
import DesignSystemTest from '../views/DesignSystemTest.vue'
import LoginView from '../views/LoginView.vue'
import RegisterView from '../views/RegisterView.vue'
import MyRooms from '../views/MyRooms.vue'
import SessionEndedView from '../views/SessionEndedView.vue'
import StudentRoomView from '../views/StudentRoomView.vue'
import TeacherDashboardView from '../views/TeacherDashboardView.vue'
import { useAuthStore } from '@/stores/auth'

const StudentRoomRoute = defineComponent({
  props: {
    code: { type: String, required: true },
    anonymous: { type: Boolean, default: null },
  },
  setup(props) {
    return () => h(StudentRoomView, {
      code: props.code,
      anonymous: props.anonymous,
      key: props.code,
    })
  },
})

const history = createWebHistory(import.meta.env.BASE_URL)

const TeacherDashboardRoute = defineComponent({
  props: { code: { type: String, required: true } },
  setup(props) {
    return () => h(TeacherDashboardView, { code: props.code, key: props.code })
  },
})

const router = createRouter({
  history,
  routes: [
    {
      path: '/',
      name: 'home',
      component: HomeHermes,
    },
    {
      path: '/HomeHermes',
      redirect: '/',
    },
    {
      path: '/app',
      name: 'app-home',
      component: HomeView,
      meta: { requiresAuth: true },
    },
    {
      path: '/test',
      name: 'design-test',
      component: DesignSystemTest,
    },
    {
      path: '/login',
      name: 'login',
      component: LoginView,
    },
    {
      path: '/register',
      name: 'register',
      component: RegisterView,
    },
    {
      path: '/MyRooms',
      name: 'MyRooms',
      component: MyRooms,
      meta: { requiresAuth: true },
    },
    {
      path: '/dashboard/:code',
      name: 'teacher-dashboard',
      component: TeacherDashboardRoute,
      props: true,
      meta: { requiresAuth: true },
    },
    {
      path: '/rooms/:code([1-9][0-9]{5})',
      name: 'student-room',
      component: StudentRoomRoute,
      props: (route) => {
        const code = String(route.params.code)
        const { studentRoomCode, studentRoomAnonymous } = history.state
        const anonymous = studentRoomCode === code && typeof studentRoomAnonymous === 'boolean'
          ? studentRoomAnonymous
          : null

        return { code, anonymous }
      },
      meta: { requiresAuth: true },
    },
    {
      path: '/session-ended',
      name: 'session-ended',
      component: SessionEndedView,
      meta: { requiresAuth: true },
    },
  ],
})

router.beforeEach(async (to) => {
  const authStore = useAuthStore()

  // Recuperar a sessão caso exista um token guardado
  if (authStore.token && !authStore.user) {
    await authStore.restoreSession()
  }

  // Proteger páginas privadas
  if (to.meta.requiresAuth && !authStore.isAuthenticated) {
    return '/login'
  }

  // Impedir o acesso ao Login e Registo com sessão iniciada
  if ((to.path === '/login' || to.path === '/register') && authStore.isAuthenticated) {
    return '/MyRooms'
  }
})

export default router
