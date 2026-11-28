<script setup lang="ts">
definePageMeta({ layout: false })

const { t } = useI18n()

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
    error.value = t('setup.passwordMismatch')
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
          {{ t('setup.title') }}
        </h1>
        <i18n-t keypath="setup.intro" tag="p" class="text-sm text-muted mt-1">
          <template #file>
            <code>bootstrap-secret</code>
          </template>
        </i18n-t>
      </template>
      <form class="space-y-4" @submit.prevent="submit">
        <UFormField :label="t('setup.bootstrapSecret')" name="bootstrapSecret">
          <UInput v-model="bootstrapSecret" type="password" autocomplete="off" required class="w-full" autofocus />
        </UFormField>
        <UFormField :label="t('setup.userName')" name="userName">
          <UInput v-model="userName" autocomplete="username" required class="w-full" />
        </UFormField>
        <UFormField :label="t('setup.password')" name="password" :help="t('setup.passwordHelp')">
          <UInput v-model="password" type="password" autocomplete="new-password" required minlength="12" class="w-full" />
        </UFormField>
        <UFormField :label="t('setup.confirmPassword')" name="confirm">
          <UInput v-model="confirm" type="password" autocomplete="new-password" required class="w-full" />
        </UFormField>
        <UAlert v-if="error" color="error" variant="subtle" :title="error" icon="i-lucide-circle-alert" />
        <UButton type="submit" block :loading="loading">
          {{ t('setup.submit') }}
        </UButton>
      </form>
    </UCard>

    <UCard v-else class="w-full max-w-lg">
      <template #header>
        <h1 class="text-lg font-semibold">
          {{ t('setup.finishTitle') }}
        </h1>
        <p class="text-sm text-muted mt-1">
          {{ t('setup.finishIntro') }}
        </p>
      </template>

      <div class="space-y-6">
        <section class="space-y-2">
          <h2 class="font-medium">
            {{ t('setup.publicAddress') }}
          </h2>
          <i18n-t keypath="setup.linksStartWith" tag="p" class="text-sm">
            <template #url>
              <code class="break-all">{{ info?.baseUrl ?? '…' }}</code>
            </template>
          </i18n-t>
          <i18n-t keypath="setup.baseUrlHint" tag="p" class="text-xs text-muted">
            <template #setting>
              <code>Tessra__BaseUrl</code>
            </template>
          </i18n-t>
        </section>

        <section class="space-y-2">
          <h2 class="font-medium">
            {{ t('setup.storage') }}
          </h2>
          <StorageCheck :info="info" auto-test />
        </section>

        <section class="space-y-2">
          <h2 class="font-medium">
            {{ t('setup.sharex') }}
          </h2>
          <TokenSecret v-if="shareX" :created="shareX" :info="info" />
          <template v-else>
            <p class="text-sm text-muted">
              {{ t('setup.sharexIntro') }}
            </p>
            <UAlert v-if="tokenError" color="error" variant="subtle" :title="tokenError" icon="i-lucide-circle-alert" />
            <UButton icon="i-lucide-key-round" color="neutral" variant="outline" :loading="creatingToken" @click="createShareXToken">
              {{ t('setup.createSharexToken') }}
            </UButton>
          </template>
        </section>
      </div>

      <template #footer>
        <div class="flex justify-between items-center gap-2">
          <i18n-t keypath="setup.manageLater" tag="span" class="text-xs text-muted">
            <template #link>
              <NuxtLink to="/settings/sharex" class="text-primary underline">{{ t('setup.manageLaterLink') }}</NuxtLink>
            </template>
          </i18n-t>
          <UButton to="/" trailing-icon="i-lucide-arrow-right">
            {{ t('setup.goToFiles') }}
          </UButton>
        </div>
      </template>
    </UCard>
  </main>
</template>
