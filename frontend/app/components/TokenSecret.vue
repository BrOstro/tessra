<script setup lang="ts">
const props = defineProps<{ created: CreatedToken, info: InstanceInfo | null }>()
const toast = useToast()

const canUpload = computed(() => props.created.scopes.includes('upload:create'))
const curl = computed(() => props.info ? curlExample(props.info, props.created.token) : '')

async function copy(text: string, title: string) {
  await navigator.clipboard.writeText(text)
  toast.add({ title, color: 'success', icon: 'i-lucide-check' })
}
</script>

<template>
  <div class="space-y-4">
    <UAlert
      color="warning" variant="subtle" icon="i-lucide-triangle-alert"
      title="Copy this token now"
      description="Tessra stores only a hash, so this is the only time the token is shown. Treat it, and any config file made from it, like a password."
    />
    <UFormField :label="created.name">
      <div class="flex gap-2">
        <UInput :model-value="created.token" readonly class="flex-1 font-mono" :ui="{ base: 'font-mono text-xs' }" @focus="($event.target as HTMLInputElement).select()" />
        <UButton icon="i-lucide-copy" color="neutral" variant="outline" aria-label="Copy token" @click="copy(created.token, 'Token copied')" />
      </div>
    </UFormField>

    <template v-if="canUpload && info">
      <div class="space-y-2">
        <UButton icon="i-lucide-download" @click="downloadSxcu(info, created)">
          Download ShareX config
        </UButton>
        <p class="text-xs text-muted">
          Double-click the downloaded <code>.sxcu</code> file to add Tessra to ShareX. It uploads to {{ info.uploadUrl }}.
        </p>
      </div>
      <UFormField label="Or test with curl" help="In Windows PowerShell, type curl.exe instead of curl.">
        <div class="flex gap-2">
          <pre class="flex-1 min-w-0 overflow-x-auto rounded-md bg-elevated px-3 py-2 text-xs">{{ curl }}</pre>
          <UButton icon="i-lucide-copy" color="neutral" variant="outline" aria-label="Copy curl command" @click="copy(curl, 'Command copied')" />
        </div>
      </UFormField>
    </template>
  </div>
</template>
