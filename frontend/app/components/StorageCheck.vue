<script setup lang="ts">
const props = defineProps<{ info: InstanceInfo | null, autoTest?: boolean }>()

const testing = ref(false)
const result = ref<StorageTestResult | null>(null)
const error = ref<string | null>(null)

const providerLabel = computed(() => props.info?.storage.provider === 's3' ? 'S3-compatible' : 'Local disk')
const stepLabels: Record<string, string> = { write: 'Write', stat: 'Check size', read: 'Read back', delete: 'Delete' }

async function test() {
  testing.value = true
  error.value = null
  result.value = null
  try {
    result.value = await api<StorageTestResult>('/api/v1/instance/storage-test', { method: 'POST' })
  }
  catch (e) {
    error.value = problemMessage(e)
  }
  finally {
    testing.value = false
  }
}

onMounted(() => {
  if (props.autoTest) test()
})
</script>

<template>
  <div class="space-y-4">
    <dl v-if="info" class="grid grid-cols-[max-content_1fr] gap-x-6 gap-y-1 text-sm">
      <dt class="text-muted">
        Provider
      </dt>
      <dd>{{ providerLabel }}</dd>
      <template v-if="info.storage.endpoint">
        <dt class="text-muted">
          Endpoint
        </dt>
        <dd class="break-all">
          {{ info.storage.endpoint }}
        </dd>
      </template>
      <template v-if="info.storage.bucket">
        <dt class="text-muted">
          Bucket
        </dt>
        <dd>{{ info.storage.bucket }}<span v-if="info.storage.prefix" class="text-muted">/{{ info.storage.prefix }}</span></dd>
      </template>
      <template v-if="info.storage.availableBytes !== null">
        <dt class="text-muted">
          Free space
        </dt>
        <dd>{{ formatBytes(info.storage.availableBytes) }}</dd>
      </template>
      <dt class="text-muted">
        Upload limit
      </dt>
      <dd>{{ formatBytes(info.maxUploadBytes) }} per file</dd>
    </dl>

    <div class="flex items-center gap-3">
      <UButton icon="i-lucide-hard-drive-upload" color="neutral" variant="outline" :loading="testing" @click="test">
        Test storage
      </UButton>
      <span v-if="result" class="text-sm flex items-center gap-1" :class="result.ok ? 'text-success' : 'text-error'">
        <UIcon :name="result.ok ? 'i-lucide-circle-check' : 'i-lucide-circle-x'" class="size-4" />
        {{ result.ok ? 'Storage works' : 'Storage test failed' }}
      </span>
    </div>

    <UAlert v-if="error" color="error" variant="subtle" :title="error" icon="i-lucide-circle-alert" />
    <ul v-if="result" class="text-sm space-y-1">
      <li v-for="s in result.steps" :key="s.name" class="flex items-start gap-2">
        <UIcon :name="s.ok ? 'i-lucide-check' : 'i-lucide-x'" class="size-4 mt-0.5 shrink-0" :class="s.ok ? 'text-success' : 'text-error'" />
        <span class="w-24 shrink-0">{{ stepLabels[s.name] ?? s.name }}</span>
        <span v-if="s.ok" class="text-muted">{{ s.elapsedMs }} ms</span>
        <span v-else class="text-error break-words min-w-0">{{ s.error }}</span>
      </li>
    </ul>
    <p class="text-xs text-muted">
      Storage is set in the server configuration. See the README to switch between local disk and S3.
    </p>
  </div>
</template>
