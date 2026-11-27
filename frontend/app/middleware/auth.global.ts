export default defineNuxtRouteMiddleware(async (to) => {
  const me = useState<Me | null>('me', () => null)
  if (!me.value) {
    try {
      me.value = await $fetch<Me>('/api/v1/auth/me', { credentials: 'same-origin' })
    }
    catch {
      me.value = null
    }
  }
  if (!me.value && to.path !== '/login') return navigateTo('/login')
  if (me.value && to.path === '/login') return navigateTo('/')
})
