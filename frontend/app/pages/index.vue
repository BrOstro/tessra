<script setup lang="ts">
const toast = useToast()
const { data: files, refresh, error } = await useAsyncData('files', () => api<FileItem[]>('/api/v1/files'))

const upload = ref<{ name: string, progress: number, abort: () => void } | null>(null)
const picker = ref<HTMLInputElement>()

async function onPick(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  input.value = ''
  if (!file) return
  const { result, abort } = uploadFile(file, p => upload.value && (upload.value.progress = p))
  upload.value = { name: file.name, progress: 0, abort }
  try {
    await result
    toast.add({ title: 'Uploaded', description: file.name, color: 'success', icon: 'i-lucide-check' })
    await refresh()
  }
  catch (e) {
    if ((e as Error).name !== 'AbortError') {
      toast.add({ title: 'Upload failed', description: (e as Error).message, color: 'error', icon: 'i-lucide-circle-alert' })
    }
  }
  finally {
    upload.value = null
  }
}

async function copy(url: string) {
  await navigator.clipboard.writeText(url)
  toast.add({ title: 'Link copied', color: 'success', icon: 'i-lucide-link' })
}

async function logout() {
  await api('/api/v1/auth/logout', { method: 'POST' })
  useState<Me | null>('me').value = null
  await navigateTo('/login')
}

const isImage = (f: FileItem) => /^image\/(png|jpeg|gif|webp|avif)$/.test(f.mimeType)
</script>

<template>
  <div class="min-h-dvh">
    <header class="flex items-center gap-3 border-b border-default px-4 h-14">
      <span class="font-semibold">Tessra</span>
      <div class="ms-auto flex items-center gap-2">
        <input ref="picker" type="file" class="hidden" @change="onPick">
        <UButton icon="i-lucide-upload" :disabled="!!upload" @click="picker?.click()">
          Upload
        </UButton>
        <UButton to="/settings" icon="i-lucide-settings" color="neutral" variant="ghost" aria-label="Settings" />
        <UButton icon="i-lucide-log-out" color="neutral" variant="ghost" aria-label="Sign out" @click="logout" />
      </div>
    </header>

    <main class="p-4 space-y-4 max-w-6xl mx-auto">
      <div v-if="upload" class="flex items-center gap-3">
        <span class="text-sm truncate">{{ upload.name }}</span>
        <UProgress :model-value="Math.round(upload.progress * 100)" class="flex-1" />
        <UButton size="xs" color="neutral" variant="outline" @click="upload.abort()">
          Cancel
        </UButton>
      </div>

      <UAlert v-if="error" color="error" variant="subtle" title="Could not load files" :description="problemMessage(error)" />

      <p v-else-if="files && files.length === 0" class="text-muted text-sm py-16 text-center">
        No files yet. Upload one here, or <NuxtLink to="/settings" class="text-primary underline">create an API token</NuxtLink> to connect ShareX.
      </p>

      <ul v-else class="grid gap-3 grid-cols-[repeat(auto-fill,minmax(180px,1fr))]">
        <li v-for="f in files" :key="f.id" class="rounded-md border border-default overflow-hidden bg-elevated/40">
          <a :href="f.contentUrl" target="_blank" rel="noopener" class="block aspect-video bg-muted/40 grid place-items-center">
            <img v-if="isImage(f)" :src="f.contentUrl" :alt="f.name" loading="lazy" class="h-full w-full object-cover">
            <UIcon v-else name="i-lucide-file" class="size-8 text-muted" />
          </a>
          <div class="p-2 flex items-center gap-1">
            <div class="min-w-0 flex-1">
              <p class="text-sm truncate" :title="f.name">{{ f.name }}</p>
              <p class="text-xs text-muted">{{ formatBytes(f.size) }}</p>
            </div>
            <UButton
              v-if="f.shareUrl" icon="i-lucide-link" size="xs" color="neutral" variant="ghost"
              aria-label="Copy share link" @click="copy(f.shareUrl)"
            />
            <UBadge v-else size="sm" color="neutral" variant="subtle">Private</UBadge>
          </div>
        </li>
      </ul>
    </main>
  </div>
</template>
