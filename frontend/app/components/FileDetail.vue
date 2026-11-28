<script setup lang="ts">
const props = defineProps<{ id: string }>()
const emit = defineEmits<{ changed: [file: FileDetail], deleted: [id: string] }>()

const { t } = useI18n()
const toast = useToast()
const file = ref<FileDetail | null>(null)
const loadError = ref<string | null>(null)
const textPreview = ref<string | null>(null)

const previewBytes = 64 * 1024

async function load() {
  loadError.value = null
  try {
    file.value = await api<FileDetail>(`/api/v1/files/${props.id}`)
    await loadText()
  }
  catch (e) {
    file.value = null
    loadError.value = problemMessage(e)
  }
}

async function loadText() {
  textPreview.value = null
  const f = file.value
  if (!f || !f.mimeType.startsWith('text/plain')) return
  const response = await fetch(f.contentUrl, { headers: { Range: `bytes=0-${previewBytes - 1}` }, credentials: 'same-origin' })
  if (response.ok) textPreview.value = await response.text()
}

watch(() => props.id, load, { immediate: true })

const kind = computed(() => {
  const type = file.value?.mimeType ?? ''
  if (/^image\/(png|jpeg|gif|webp|avif)$/.test(type)) return 'image'
  if (/^video\/(mp4|webm)$/.test(type)) return 'video'
  if (/^audio\//.test(type)) return 'audio'
  if (type.startsWith('text/plain')) return 'text'
  return 'none'
})

const activeShares = computed(() => file.value?.shares.filter(s => s.active) ?? [])
const shares = computed(() => [...(file.value?.shares ?? [])].reverse())

const renaming = ref(false)
const newName = ref('')
const renameError = ref<string | null>(null)
const conflict = ref(false)
const saving = ref(false)

function startRename() {
  newName.value = file.value?.name ?? ''
  renameError.value = null
  conflict.value = false
  renaming.value = true
}

async function rename() {
  const f = file.value
  if (!f) return
  if (newName.value.trim() === f.name) {
    renaming.value = false
    return
  }
  saving.value = true
  renameError.value = null
  conflict.value = false
  try {
    file.value = await api<FileDetail>(`/api/v1/files/${f.id}`, { method: 'PATCH', body: { name: newName.value, revision: f.revision } })
    renaming.value = false
    emit('changed', file.value)
  }
  catch (e) {
    conflict.value = (e as { status?: number }).status === 409
    renameError.value = problemMessage(e)
  }
  finally {
    saving.value = false
  }
}

async function reloadAfterConflict() {
  await load()
  if (file.value) {
    emit('changed', file.value)
    newName.value = file.value.name
  }
  conflict.value = false
  renameError.value = null
}

const expiryOptions = computed(() => [
  { label: t('fileDetail.expiry.never'), value: 0 },
  { label: t('fileDetail.expiry.hour'), value: 1 },
  { label: t('fileDetail.expiry.day'), value: 24 },
  { label: t('fileDetail.expiry.week'), value: 24 * 7 },
  { label: t('fileDetail.expiry.month'), value: 24 * 30 },
])
const expiryHours = ref(0)
const creatingShare = ref(false)

async function createShare() {
  const f = file.value
  if (!f) return
  creatingShare.value = true
  try {
    const expiresAt = expiryHours.value ? new Date(Date.now() + expiryHours.value * 3600_000).toISOString() : null
    const share = await api<Share>(`/api/v1/files/${f.id}/shares`, { method: 'POST', body: { expiresAt } })
    f.shares.push(share)
    emit('changed', f)
    await copy(share.url)
  }
  catch (e) {
    toast.add({ title: t('fileDetail.createLinkError'), description: problemMessage(e), color: 'error', icon: 'i-lucide-circle-alert' })
  }
  finally {
    creatingShare.value = false
  }
}

const revoking = ref<Share | null>(null)
const revokeOpen = computed({
  get: () => !!revoking.value,
  set: (v) => { if (!v) revoking.value = null },
})

async function revoke() {
  const share = revoking.value
  const f = file.value
  if (!share || !f) return
  try {
    await api(`/api/v1/shares/${share.id}`, { method: 'DELETE' })
    share.active = false
    share.revokedAt = new Date().toISOString()
    emit('changed', f)
    toast.add({ title: t('fileDetail.linkRevoked'), color: 'success', icon: 'i-lucide-check' })
  }
  catch (e) {
    toast.add({ title: t('fileDetail.revokeLinkError'), description: problemMessage(e), color: 'error', icon: 'i-lucide-circle-alert' })
  }
  finally {
    revoking.value = null
  }
}

const deleteOpen = ref(false)
const deleting = ref(false)

async function remove() {
  const f = file.value
  if (!f) return
  deleting.value = true
  try {
    await api(`/api/v1/files/${f.id}`, { method: 'DELETE' })
    deleteOpen.value = false
    toast.add({ title: t('fileDetail.deleted'), description: f.name, color: 'success', icon: 'i-lucide-check' })
    emit('deleted', f.id)
  }
  catch (e) {
    toast.add({ title: t('fileDetail.deleteError'), description: problemMessage(e), color: 'error', icon: 'i-lucide-circle-alert' })
  }
  finally {
    deleting.value = false
  }
}

async function copy(url: string) {
  try {
    await navigator.clipboard.writeText(url)
    toast.add({ title: t('fileDetail.linkCopied'), color: 'success', icon: 'i-lucide-link' })
  }
  catch {
    toast.add({ title: t('fileDetail.copyError'), description: url, color: 'warning', icon: 'i-lucide-clipboard-x' })
  }
}

function shareStatus(s: Share): { label: string, color: 'success' | 'neutral' | 'warning' } {
  if (s.revokedAt) return { label: t('common.status.revoked'), color: 'neutral' }
  if (!s.active) return { label: t('common.status.expired'), color: 'warning' }
  return { label: t('common.status.active'), color: 'success' }
}
</script>

<template>
  <UAlert v-if="loadError" color="error" variant="subtle" :title="t('fileDetail.loadError')" :description="loadError" />
  <div v-else-if="file" class="space-y-6" data-testid="file-detail">
    <div class="rounded-md border border-default bg-muted/30 overflow-hidden grid place-items-center min-h-40">
      <img v-if="kind === 'image'" :src="file.contentUrl" :alt="file.name" class="max-h-[50vh] w-full object-contain">
      <video v-else-if="kind === 'video'" :src="file.contentUrl" controls preload="metadata" class="max-h-[50vh] w-full" />
      <audio v-else-if="kind === 'audio'" :src="file.contentUrl" controls preload="metadata" class="w-full p-4" />
      <pre v-else-if="kind === 'text' && textPreview !== null" class="w-full max-h-[50vh] overflow-auto p-3 text-xs whitespace-pre-wrap break-all">{{ textPreview }}<template v-if="file.size > previewBytes">
…</template></pre>
      <div v-else class="py-10 text-center text-muted text-sm space-y-2">
        <UIcon name="i-lucide-file" class="size-10" />
        <p>{{ t('fileDetail.noPreview') }}</p>
      </div>
    </div>

    <section class="space-y-2">
      <form v-if="renaming" class="flex gap-2" @submit.prevent="rename">
        <UInput v-model="newName" :aria-label="t('fileDetail.fileName')" required maxlength="255" class="flex-1" autofocus @keydown.esc="renaming = false" />
        <UButton type="submit" :loading="saving">
          {{ t('common.save') }}
        </UButton>
        <UButton color="neutral" variant="ghost" @click="renaming = false">
          {{ t('common.cancel') }}
        </UButton>
      </form>
      <div v-else class="flex items-start gap-2">
        <h3 class="font-medium break-all flex-1" data-testid="file-name">
          {{ file.name }}
        </h3>
        <UButton icon="i-lucide-pencil" size="xs" color="neutral" variant="ghost" :aria-label="t('fileDetail.rename')" @click="startRename" />
      </div>
      <UAlert v-if="renameError" color="error" variant="subtle" :title="renameError" icon="i-lucide-circle-alert">
        <template v-if="conflict" #actions>
          <UButton size="xs" color="neutral" variant="outline" @click="reloadAfterConflict">
            {{ t('common.reload') }}
          </UButton>
        </template>
      </UAlert>

      <dl class="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
        <dt class="text-muted">
          {{ t('fileDetail.type') }}
        </dt>
        <dd>{{ file.mimeType }}</dd>
        <dt class="text-muted">
          {{ t('fileDetail.size') }}
        </dt>
        <dd>{{ formatBytes(file.size) }}</dd>
        <dt class="text-muted">
          {{ t('fileDetail.uploaded') }}
        </dt>
        <dd>{{ formatDate(file.createdAt) }}</dd>
        <template v-if="file.originalName !== file.name">
          <dt class="text-muted">
            {{ t('fileDetail.originalName') }}
          </dt>
          <dd class="break-all">
            {{ file.originalName }}
          </dd>
        </template>
      </dl>

      <div class="flex flex-wrap gap-2 pt-1">
        <UButton :to="`${file.contentUrl}?download=1`" external icon="i-lucide-download" color="neutral" variant="outline" size="sm">
          {{ t('fileDetail.download') }}
        </UButton>
        <UButton
          v-if="activeShares[0]" icon="i-lucide-link" color="neutral" variant="outline" size="sm"
          @click="copy(activeShares[0].url)"
        >
          {{ t('fileDetail.copyLink') }}
        </UButton>
        <UButton icon="i-lucide-trash-2" color="error" variant="ghost" size="sm" class="ms-auto" @click="deleteOpen = true">
          {{ t('common.delete') }}
        </UButton>
      </div>
    </section>

    <section class="space-y-3">
      <div>
        <h4 class="font-medium text-sm">
          {{ t('fileDetail.shareLinks') }}
        </h4>
        <p class="text-xs text-muted">
          {{ t('fileDetail.shareLinksHelp') }}
        </p>
      </div>
      <form class="flex gap-2" @submit.prevent="createShare">
        <USelect v-model="expiryHours" :items="expiryOptions" :aria-label="t('fileDetail.expiryLabel')" class="flex-1" />
        <UButton type="submit" icon="i-lucide-plus" :loading="creatingShare">
          {{ t('fileDetail.newLink') }}
        </UButton>
      </form>
      <p v-if="shares.length === 0" class="text-sm text-muted">
        {{ t('fileDetail.noLinks') }}
      </p>
      <ul v-else class="divide-y divide-default border border-default rounded-md" data-testid="share-list">
        <li v-for="s in shares" :key="s.id" class="p-2 flex items-center gap-2" :class="{ 'opacity-60': !s.active }">
          <div class="min-w-0 flex-1">
            <div class="flex items-center gap-2">
              <UBadge size="sm" variant="subtle" :color="shareStatus(s).color">
                {{ shareStatus(s).label }}
              </UBadge>
              <code class="text-xs truncate">{{ s.url }}</code>
            </div>
            <p class="text-xs text-muted mt-1">
              {{ t('fileDetail.created', { date: formatDate(s.createdAt) }) }}
              <template v-if="s.revokedAt">
                · {{ t('fileDetail.revokedOn', { date: formatDate(s.revokedAt) }) }}
              </template>
              <template v-else-if="s.expiresAt">
                · {{ t(s.active ? 'fileDetail.expiresOn' : 'fileDetail.expiredOn', { date: formatDate(s.expiresAt) }) }}
              </template>
            </p>
          </div>
          <template v-if="s.active">
            <UButton icon="i-lucide-copy" size="xs" color="neutral" variant="ghost" :aria-label="t('fileDetail.copyLink')" @click="copy(s.url)" />
            <UButton icon="i-lucide-ban" size="xs" color="error" variant="ghost" :aria-label="t('fileDetail.revokeLink')" @click="revoking = s" />
          </template>
        </li>
      </ul>
    </section>

    <UModal v-model:open="deleteOpen" :title="t('fileDetail.deleteTitle')">
      <template #body>
        <div class="text-sm space-y-2">
          <i18n-t keypath="fileDetail.deleteBody" tag="p">
            <template #name>
              <strong class="break-all">{{ file.name }}</strong>
            </template>
          </i18n-t>
          <p v-if="activeShares.length">
            {{ t('fileDetail.deleteActiveLinks', activeShares.length) }}
          </p>
        </div>
      </template>
      <template #footer>
        <div class="flex w-full justify-end gap-2">
          <UButton color="neutral" variant="ghost" @click="deleteOpen = false">
            {{ t('common.cancel') }}
          </UButton>
          <UButton color="error" :loading="deleting" @click="remove">
            {{ t('common.delete') }}
          </UButton>
        </div>
      </template>
    </UModal>

    <UModal v-model:open="revokeOpen" :title="t('fileDetail.revokeTitle')">
      <template #body>
        <p class="text-sm">
          {{ t('fileDetail.revokeBody') }}
        </p>
      </template>
      <template #footer>
        <div class="flex w-full justify-end gap-2">
          <UButton color="neutral" variant="ghost" @click="revoking = null">
            {{ t('common.cancel') }}
          </UButton>
          <UButton color="error" @click="revoke">
            {{ t('common.revoke') }}
          </UButton>
        </div>
      </template>
    </UModal>
  </div>
  <div v-else class="py-10 grid place-items-center">
    <UIcon name="i-lucide-loader-circle" class="size-6 animate-spin text-muted" />
  </div>
</template>
