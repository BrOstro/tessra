<script setup lang="ts">
const props = defineProps<{ id: string }>()
const emit = defineEmits<{ changed: [file: FileDetail], deleted: [id: string] }>()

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

const expiryOptions = [
  { label: 'Never expires', value: 0 },
  { label: '1 hour', value: 1 },
  { label: '1 day', value: 24 },
  { label: '7 days', value: 24 * 7 },
  { label: '30 days', value: 24 * 30 },
]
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
    toast.add({ title: 'Could not create link', description: problemMessage(e), color: 'error', icon: 'i-lucide-circle-alert' })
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
    toast.add({ title: 'Link revoked', color: 'success', icon: 'i-lucide-check' })
  }
  catch (e) {
    toast.add({ title: 'Could not revoke link', description: problemMessage(e), color: 'error', icon: 'i-lucide-circle-alert' })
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
    toast.add({ title: 'File deleted', description: f.name, color: 'success', icon: 'i-lucide-check' })
    emit('deleted', f.id)
  }
  catch (e) {
    toast.add({ title: 'Could not delete file', description: problemMessage(e), color: 'error', icon: 'i-lucide-circle-alert' })
  }
  finally {
    deleting.value = false
  }
}

async function copy(url: string) {
  try {
    await navigator.clipboard.writeText(url)
    toast.add({ title: 'Link copied', color: 'success', icon: 'i-lucide-link' })
  }
  catch {
    toast.add({ title: 'Could not copy', description: url, color: 'warning', icon: 'i-lucide-clipboard-x' })
  }
}

function shareStatus(s: Share): { label: string, color: 'success' | 'neutral' | 'warning' } {
  if (s.revokedAt) return { label: 'Revoked', color: 'neutral' }
  if (!s.active) return { label: 'Expired', color: 'warning' }
  return { label: 'Active', color: 'success' }
}
</script>

<template>
  <UAlert v-if="loadError" color="error" variant="subtle" title="Could not load file" :description="loadError" />
  <div v-else-if="file" class="space-y-6" data-testid="file-detail">
    <div class="rounded-md border border-default bg-muted/30 overflow-hidden grid place-items-center min-h-40">
      <img v-if="kind === 'image'" :src="file.contentUrl" :alt="file.name" class="max-h-[50vh] w-full object-contain">
      <video v-else-if="kind === 'video'" :src="file.contentUrl" controls preload="metadata" class="max-h-[50vh] w-full" />
      <audio v-else-if="kind === 'audio'" :src="file.contentUrl" controls preload="metadata" class="w-full p-4" />
      <pre v-else-if="kind === 'text' && textPreview !== null" class="w-full max-h-[50vh] overflow-auto p-3 text-xs whitespace-pre-wrap break-all">{{ textPreview }}<template v-if="file.size > previewBytes">
…</template></pre>
      <div v-else class="py-10 text-center text-muted text-sm space-y-2">
        <UIcon name="i-lucide-file" class="size-10" />
        <p>No preview for this file type.</p>
      </div>
    </div>

    <section class="space-y-2">
      <form v-if="renaming" class="flex gap-2" @submit.prevent="rename">
        <UInput v-model="newName" aria-label="File name" required maxlength="255" class="flex-1" autofocus @keydown.esc="renaming = false" />
        <UButton type="submit" :loading="saving">
          Save
        </UButton>
        <UButton color="neutral" variant="ghost" @click="renaming = false">
          Cancel
        </UButton>
      </form>
      <div v-else class="flex items-start gap-2">
        <h3 class="font-medium break-all flex-1" data-testid="file-name">
          {{ file.name }}
        </h3>
        <UButton icon="i-lucide-pencil" size="xs" color="neutral" variant="ghost" aria-label="Rename" @click="startRename" />
      </div>
      <UAlert v-if="renameError" color="error" variant="subtle" :title="renameError" icon="i-lucide-circle-alert">
        <template v-if="conflict" #actions>
          <UButton size="xs" color="neutral" variant="outline" @click="reloadAfterConflict">
            Reload
          </UButton>
        </template>
      </UAlert>

      <dl class="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
        <dt class="text-muted">
          Type
        </dt>
        <dd>{{ file.mimeType }}</dd>
        <dt class="text-muted">
          Size
        </dt>
        <dd>{{ formatBytes(file.size) }}</dd>
        <dt class="text-muted">
          Uploaded
        </dt>
        <dd>{{ formatDate(file.createdAt) }}</dd>
        <template v-if="file.originalName !== file.name">
          <dt class="text-muted">
            Original name
          </dt>
          <dd class="break-all">
            {{ file.originalName }}
          </dd>
        </template>
      </dl>

      <div class="flex flex-wrap gap-2 pt-1">
        <UButton :to="`${file.contentUrl}?download=1`" external icon="i-lucide-download" color="neutral" variant="outline" size="sm">
          Download
        </UButton>
        <UButton
          v-if="activeShares[0]" icon="i-lucide-link" color="neutral" variant="outline" size="sm"
          @click="copy(activeShares[0].url)"
        >
          Copy link
        </UButton>
        <UButton icon="i-lucide-trash-2" color="error" variant="ghost" size="sm" class="ms-auto" @click="deleteOpen = true">
          Delete
        </UButton>
      </div>
    </section>

    <section class="space-y-3">
      <div>
        <h4 class="font-medium text-sm">
          Share links
        </h4>
        <p class="text-xs text-muted">
          Anyone with a link can view the file. Revoking a link stops it working, but copies people already downloaded can't be recalled.
        </p>
      </div>
      <form class="flex gap-2" @submit.prevent="createShare">
        <USelect v-model="expiryHours" :items="expiryOptions" aria-label="Link expiry" class="flex-1" />
        <UButton type="submit" icon="i-lucide-plus" :loading="creatingShare">
          New link
        </UButton>
      </form>
      <p v-if="shares.length === 0" class="text-sm text-muted">
        This file is private. No links have been created.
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
              Created {{ formatDate(s.createdAt) }}
              <template v-if="s.revokedAt">
                · Revoked {{ formatDate(s.revokedAt) }}
              </template>
              <template v-else-if="s.expiresAt">
                · {{ s.active ? 'Expires' : 'Expired' }} {{ formatDate(s.expiresAt) }}
              </template>
            </p>
          </div>
          <template v-if="s.active">
            <UButton icon="i-lucide-copy" size="xs" color="neutral" variant="ghost" aria-label="Copy link" @click="copy(s.url)" />
            <UButton icon="i-lucide-ban" size="xs" color="error" variant="ghost" aria-label="Revoke link" @click="revoking = s" />
          </template>
        </li>
      </ul>
    </section>

    <UModal v-model:open="deleteOpen" title="Delete file?">
      <template #body>
        <div class="text-sm space-y-2">
          <p><strong class="break-all">{{ file.name }}</strong> will be deleted from storage. This can't be undone.</p>
          <p v-if="activeShares.length">
            {{ activeShares.length === 1 ? 'Its active share link stops' : `Its ${activeShares.length} active share links stop` }} working immediately.
          </p>
        </div>
      </template>
      <template #footer>
        <div class="flex w-full justify-end gap-2">
          <UButton color="neutral" variant="ghost" @click="deleteOpen = false">
            Cancel
          </UButton>
          <UButton color="error" :loading="deleting" @click="remove">
            Delete
          </UButton>
        </div>
      </template>
    </UModal>

    <UModal v-model:open="revokeOpen" title="Revoke link?">
      <template #body>
        <p class="text-sm">
          The link stops working immediately. Copies already downloaded or cached elsewhere can't be recalled.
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
  </div>
  <div v-else class="py-10 grid place-items-center">
    <UIcon name="i-lucide-loader-circle" class="size-6 animate-spin text-muted" />
  </div>
</template>
