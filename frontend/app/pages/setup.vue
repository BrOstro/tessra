<script setup lang="ts">
const bootstrapSecret = ref('')
const userName = ref('')
const password = ref('')
const confirm = ref('')
const error = ref<string | null>(null)
const loading = ref(false)

async function submit() {
  error.value = null
  if (password.value !== confirm.value) {
    error.value = 'The passwords do not match.'
    return
  }
  loading.value = true
  try {
    await api('/api/v1/setup', {
      method: 'POST',
      body: { bootstrapSecret: bootstrapSecret.value.trim(), userName: userName.value, password: password.value },
    })
    useState<boolean | null>('setupRequired').value = false
    useState<Me | null>('me').value = await api<Me>('/api/v1/auth/me')
    await navigateTo('/')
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
  <main class="min-h-dvh grid place-items-center px-4">
    <UCard class="w-full max-w-md">
      <template #header>
        <h1 class="text-lg font-semibold">
          Set up Tessra
        </h1>
        <p class="text-sm text-muted mt-1">
          Create the administrator account. You need the bootstrap secret: the one you configured, or the
          one Tessra wrote to <code>bootstrap-secret</code> in its data directory.
        </p>
      </template>
      <form class="space-y-4" @submit.prevent="submit">
        <UFormField label="Bootstrap secret" name="bootstrapSecret">
          <UInput v-model="bootstrapSecret" type="password" autocomplete="off" required class="w-full" autofocus />
        </UFormField>
        <UFormField label="User name" name="userName">
          <UInput v-model="userName" autocomplete="username" required class="w-full" />
        </UFormField>
        <UFormField label="Password" name="password" help="At least 12 characters.">
          <UInput v-model="password" type="password" autocomplete="new-password" required minlength="12" class="w-full" />
        </UFormField>
        <UFormField label="Confirm password" name="confirm">
          <UInput v-model="confirm" type="password" autocomplete="new-password" required class="w-full" />
        </UFormField>
        <UAlert v-if="error" color="error" variant="subtle" :title="error" icon="i-lucide-circle-alert" />
        <UButton type="submit" block :loading="loading">
          Create administrator
        </UButton>
      </form>
    </UCard>
  </main>
</template>
