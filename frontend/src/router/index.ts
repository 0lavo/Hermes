import { defineComponent, h } from 'vue'
import { createRouter, createWebHistory } from 'vue-router'
import HomeHermes from '../views/HomeHermes.vue'
import HomeView from '../views/HomeView.vue'
import DesignSystemTest from '../views/DesignSystemTest.vue'
import LoginView from '../views/LoginView.vue'
import RegisterView from '../views/RegisterView.vue'
import ForgotPasswordView from '../views/ForgotPasswordView.vue'
import VerifyEmailView from '../views/VerifyEmailView.vue'
import MyRooms from '../views/MyRooms.vue'
import SessionEndedView from '../views/SessionEndedView.vue'
import StudentRoomView from '../views/StudentRoomView.vue'
import TeacherDashboardView from '../views/TeacherDashboardView.vue'
import RoomHistoryView from '../views/RoomHistoryView.vue'
import { useAuthStore } from '@/stores/auth'

const StudentRoomRoute = defineComponent({
  props: {
    code: { type: String, required: true },
  },
  setup(props) {
    return () => h(StudentRoomView, {
      code: props.code,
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

const RoomHistoryRoute = defineComponent({
  props: { code: { type: String, required: true } },
  setup(props) {
    return () => h(RoomHistoryView, { code: props.code, key: props.code })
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
      meta: { guestOnly: true },
    },
    {
      path: '/register',
      name: 'register',
      component: RegisterView,
      meta: { guestOnly: true },
    },
    {
      path: '/forgot-password',
      name: 'forgot-password',
      component: ForgotPasswordView,
      meta: { guestOnly: true },
    },
    {
      path: '/verify-email',
      name: 'verify-email',
      component: VerifyEmailView,
      meta: { guestOnly: true },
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
      props: true,
      meta: { requiresAuth: true },
    },
    {
      path: '/rooms/:code([1-9][0-9]{5})/history',
      name: 'room-history',
      component: RoomHistoryRoute,
      props: true,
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

  if (authStore.token && !authStore.user) {
    await authStore.restoreSession()
  }

  if (to.meta.requiresAuth && !authStore.isAuthenticated) {
    return '/login'
  }

  if (to.meta.guestOnly && authStore.isAuthenticated) {
    return '/MyRooms'
  }
})

export default router