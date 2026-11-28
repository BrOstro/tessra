<script setup lang="ts">
const toast = useToast()
const route = useRoute()
const router = useRouter()

const tabs = [
  { label: 'API tokens', value: 'tokens', icon: 'i-lucide-key-round', slot: 'tokens' as const },
  { label: 'Storage', value: 'storage', icon: 'i-lucide-hard-drive', slot: 'storage' as const },
  { label: 'Password', value: 'password', icon: 'i-lucide-lock', slot: 'password' as const },
]
const tab = computed({
  get: () => tabs.some(t => t.value === route.query.tab) ? String(route.query.tab) : 'tokens',
  set: v => router.replace({ query: { ...route.query, tab: v } }),
})
const { data: info } = await useAsyncData('instance', () => api<InstanceInfo>('/api/v1/instance'))
const currentPassword = ref('')
const newPassword = ref('')
const confirm = ref('')
const error = ref<string | null>(null)
const loading = ref(false)

async function changePassword() {
  error.value = null
  if (newPassword.value !== confirm.value) {
    error.value = 'The new passwords do not match.'
    return
  }
  loading.value = true
  try {
    await api('/api/v1/auth/password', {
      method: 'POST',
      body: { currentPassword: currentPassword.value, newPassword: newPassword.value },
    })
    currentPassword.value = newPassword.value = confirm.value = ''
    toast.add({ title: 'Password changed', description: 'Other sessions have been signed out.', color: 'success', icon: 'i-lucide-check' })
  }
  catch (e) {
    error.value = problemMessage(e)
  }
  finally {
    loading.value = false
  }
}
</script>

<template>
  <div class="min-h-dvh">
    <header class="flex items-center gap-3 border-b border-default px-4 h-14">
      <UButton to="/" icon="i-lucide-arrow-left" color="neutral" variant="ghost" aria-label="Back to files" />
      <span class="font-semibold">Settings</span>
    </header>

    <main class="p-4 max-w-3xl mx-auto">
      <UTabs v-model="tab" :items="tabs" variant="link" class="w-full" :ui="{ list: 'mb-6' }">
        <template #tokens>
          <TokenManager />
        </template>

        <template #storage>
          <section class="space-y-4">
            <div>
              <h2 class="font-medium">
                Storage
              </h2>
              <p class="text-sm text-muted">
                Where uploaded files are kept. The test writes a small file, reads it back and deletes it.
              </p>
            </div>
            <StorageCheck :info="info ?? null" />
          </section>
        </template>

        <template #password>
          <section class="space-y-4 max-w-md">
            <h2 class="font-medium">
              Change password
            </h2>
            <form class="space-y-4" @submit.prevent="changePassword">
              <UFormField label="Current password" name="currentPassword">
                <UInput v-model="currentPassword" type="password" autocomplete="current-password" required class="w-full" />
              </UFormField>
              <UFormField label="New password" name="newPassword" help="At least 12 characters.">
                <UInput v-model="newPassword" type="password" autocomplete="new-password" required minlength="12" class="w-full" />
              </UFormField>
              <UFormField label="Confirm new password" name="confirm">
                <UInput v-model="confirm" type="password" autocomplete="new-password" required class="w-full" />
              </UFormField>
              <UAlert v-if="error" color="error" variant="subtle" :title="error" icon="i-lucide-circle-alert" />
              <UButton type="submit" :loading="loading">
                Change password
              </UButton>
            </form>
          </section>
        </template>
      </UTabs>
    </main>
  </div>
</template>
