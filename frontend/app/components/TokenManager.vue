<script setup lang="ts">
const toast = useToast()
const { data: tokens, refresh, error } = await useAsyncData('tokens', () => api<ApiToken[]>('/api/v1/tokens'))
const { data: info } = await useAsyncData('instance', () => api<InstanceInfo>('/api/v1/instance'))

const open = ref(false)
const name = ref('ShareX')
const scopes = ref<string[]>([...shareXScopes])
const expiry = ref<number | 'never'>('never')
const creating = ref(false)
const createError = ref<string | null>(null)
const created = ref<CreatedToken | null>(null)

const expiryOptions = [
  { label: 'Never', value: 'never' as const },
  { label: '30 days', value: 30 },
  { label: '90 days', value: 90 },
  { label: '1 year', value: 365 },
]

const revoking = ref<ApiToken | null>(null)
const revokeOpen = computed({
  get: () => !!revoking.value,
  set: (v) => { if (!v) revoking.value = null },
})

function startCreate() {
  name.value = 'ShareX'
  scopes.value = [...shareXScopes]
  expiry.value = 'never'
  createError.value = null
  created.value = null
  open.value = true
}

watch(open, (v) => {
  if (!v) created.value = null
})

async function create() {
  createError.value = null
  creating.value = true
  try {
    created.value = await api<CreatedToken>('/api/v1/tokens', {
      method: 'POST',
      body: { name: name.value, scopes: scopes.value, expiresInDays: expiry.value === 'never' ? null : expiry.value },
    })
    await refresh()
  }
  catch (e) {
    createError.value = problemMessage(e)
  }
  finally {
    creating.value = false
  }
}

async function revoke() {
  const token = revoking.value
  if (!token) return
  try {
    await api(`/api/v1/tokens/${token.id}`, { method: 'DELETE' })
    toast.add({ title: 'Token revoked', description: token.name, color: 'success', icon: 'i-lucide-check' })
    await refresh()
  }
  catch (e) {
    toast.add({ title: 'Could not revoke token', description: problemMessage(e), color: 'error', icon: 'i-lucide-circle-alert' })
  }
  finally {
    revoking.value = null
  }
}

function status(t: ApiToken): { label: string, color: 'success' | 'neutral' | 'warning' } {
  if (t.revokedAt) return { label: 'Revoked', color: 'neutral' }
  if (t.expiresAt && new Date(t.expiresAt) <= new Date()) return { label: 'Expired', color: 'warning' }
  return { label: 'Active', color: 'success' }
}
</script>

<template>
  <section class="space-y-4">
    <div class="flex items-start gap-4">
      <div class="flex-1">
        <h2 class="font-medium">
          API tokens
        </h2>
        <p class="text-sm text-muted">
          Tokens let ShareX, scripts and other clients upload without your password. Revoking one stops it on its next request.
        </p>
      </div>
      <UButton icon="i-lucide-plus" @click="startCreate">
        New token
      </UButton>
    </div>

    <UAlert v-if="error" color="error" variant="subtle" title="Could not load tokens" :description="problemMessage(error)" />
    <p v-else-if="tokens && tokens.length === 0" class="text-sm text-muted py-8 text-center border border-dashed border-default rounded-md">
      No tokens yet. Create one to connect ShareX.
    </p>
    <ul v-else class="divide-y divide-default border border-default rounded-md">
      <li v-for="t in tokens" :key="t.id" class="p-3 flex flex-wrap items-center gap-x-4 gap-y-2" :class="{ 'opacity-60': status(t).label !== 'Active' }">
        <div class="min-w-0 flex-1 space-y-1">
          <div class="flex items-center gap-2">
            <span class="font-medium truncate">{{ t.name }}</span>
            <code class="text-xs text-muted">{{ t.identifier }}…</code>
            <UBadge size="sm" variant="subtle" :color="status(t).color">
              {{ status(t).label }}
            </UBadge>
          </div>
          <div class="flex flex-wrap gap-1">
            <UBadge v-for="s in t.scopes" :key="s" size="sm" color="neutral" variant="outline">
              {{ s }}
            </UBadge>
          </div>
          <p class="text-xs text-muted">
            Created {{ formatDate(t.createdAt) }} · Last used {{ formatDate(t.lastUsedAt) }}
            <template v-if="t.expiresAt">
              · Expires {{ formatDate(t.expiresAt) }}
            </template>
          </p>
        </div>
        <UButton
          v-if="!t.revokedAt" size="sm" color="error" variant="ghost" icon="i-lucide-ban"
          @click="revoking = t"
        >
          Revoke
        </UButton>
      </li>
    </ul>

    <UModal v-model:open="open" :title="created ? 'Token created' : 'New API token'" :dismissible="!created">
      <template #body>
        <TokenSecret v-if="created" :created="created" :info="info ?? null" />
        <form v-else id="create-token" class="space-y-4" @submit.prevent="create">
          <UFormField label="Name" name="name" help="Something that tells you where it is used, like the PC running ShareX.">
            <UInput v-model="name" required maxlength="100" class="w-full" autofocus />
          </UFormField>
          <UFormField label="Permissions" name="scopes">
            <UCheckboxGroup v-model="scopes" :items="tokenScopes" />
          </UFormField>
          <UFormField label="Expires" name="expiry">
            <USelect v-model="expiry" :items="expiryOptions" class="w-40" />
          </UFormField>
          <UAlert v-if="createError" color="error" variant="subtle" :title="createError" icon="i-lucide-circle-alert" />
        </form>
      </template>
      <template #footer>
        <div class="flex w-full justify-end gap-2">
          <UButton v-if="created" @click="open = false">
            Done
          </UButton>
          <template v-else>
            <UButton color="neutral" variant="ghost" @click="open = false">
              Cancel
            </UButton>
            <UButton type="submit" form="create-token" :loading="creating" :disabled="scopes.length === 0">
              Create token
            </UButton>
          </template>
        </div>
      </template>
    </UModal>

    <UModal v-model:open="revokeOpen" title="Revoke token?">
      <template #body>
        <p class="text-sm">
          <strong>{{ revoking?.name }}</strong> stops working immediately. Anything using it, like ShareX, needs a new token.
        </p>
      </template>
      <template #footer>
        <div class="flex w-full justify-end gap-2">
          <UButton color="neutral" variant="ghost" @click="revoking = null">
            Cancel
          </UButton>
          <UButton color="error" @click="revoke">
            Revoke
          </UButton>
        </div>
      </template>
    </UModal>
  </section>
</template>
