<script setup lang="ts">
definePageMeta({ layout: false })

const bootstrapSecret = ref('')
const userName = ref('')
const password = ref('')
const confirm = ref('')
const error = ref<string | null>(null)
const loading = ref(false)
const step = ref<'account' | 'finish'>('account')
const info = ref<InstanceInfo | null>(null)
const shareX = ref<CreatedToken | null>(null)
const creatingToken = ref(false)
const tokenError = ref<string | null>(null)

async function createShareXToken() {
  tokenError.value = null
  creatingToken.value = true
  try {
    shareX.value = await api<CreatedToken>('/api/v1/tokens', { method: 'POST', body: { name: 'ShareX', scopes: shareXScopes } })
  }
  catch (e) {
    tokenError.value = problemMessage(e)
  }
  finally {
    creatingToken.value = false
  }
}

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
    info.value = await api<InstanceInfo>('/api/v1/instance').catch(() => null)
    step.value = 'finish'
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
  <main class="min-h-dvh grid place-items-center px-4 py-8">
    <UCard v-if="step === 'account'" class="w-full max-w-md">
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

    <UCard v-else class="w-full max-w-lg">
      <template #header>
        <h1 class="text-lg font-semibold">
          Finish setup
        </h1>
        <p class="text-sm text-muted mt-1">
          Your account is ready. Check that links and storage work, then connect ShareX.
        </p>
      </template>

      <div class="space-y-6">
        <section class="space-y-2">
          <h2 class="font-medium">
            Public address
          </h2>
          <p class="text-sm">
            Links will start with <code class="break-all">{{ info?.baseUrl ?? '…' }}</code>
          </p>
          <p class="text-xs text-muted">
            If that is wrong, set <code>Tessra__BaseUrl</code> and restart Tessra. Share links always use this address.
          </p>
        </section>

        <section class="space-y-2">
          <h2 class="font-medium">
            Storage
          </h2>
          <StorageCheck :info="info" auto-test />
        </section>

        <section class="space-y-2">
          <h2 class="font-medium">
            ShareX
          </h2>
          <TokenSecret v-if="shareX" :created="shareX" :info="info" />
          <template v-else>
            <p class="text-sm text-muted">
              Create a token that can upload and return share links, and download a ready-made ShareX config for it.
            </p>
            <UAlert v-if="tokenError" color="error" variant="subtle" :title="tokenError" icon="i-lucide-circle-alert" />
            <UButton icon="i-lucide-key-round" color="neutral" variant="outline" :loading="creatingToken" @click="createShareXToken">
              Create ShareX token
            </UButton>
          </template>
        </section>
      </div>

      <template #footer>
        <div class="flex justify-between items-center gap-2">
          <span class="text-xs text-muted">You can manage tokens later in Settings.</span>
          <UButton to="/" trailing-icon="i-lucide-arrow-right">
            Go to files
          </UButton>
        </div>
      </template>
    </UCard>
  </main>
</template>
