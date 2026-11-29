<script setup lang="ts">
const props = defineProps<{ files: FileItem[], count: number }>()
const emit = defineEmits<{ clear: [] }>()

const { t } = useI18n()
const totalSize = computed(() => props.files.reduce((sum, f) => sum + f.size, 0))
const shared = computed(() => props.files.filter(f => f.shareUrl).length)
const listed = computed(() => props.files.slice(0, 8))
</script>

<template>
  <div class="flex flex-col min-h-full" data-testid="selection-summary">
    <header class="sticky top-0 z-10 flex items-center gap-1 h-(--ui-header-height) shrink-0 px-4 border-b border-default bg-default">
      <h2 class="flex-1 min-w-0 truncate font-semibold text-highlighted tabular-nums">
        {{ t('bulk.selected', { n: count }, count) }}
      </h2>
      <UButton icon="i-lucide-x" color="neutral" variant="ghost" size="sm" :aria-label="t('bulk.clear')" @click="emit('clear')" />
    </header>
    <div class="p-4 flex flex-col gap-4">
      <div class="grid grid-cols-2 gap-1.5 rounded-lg border border-default bg-elevated p-1.5">
        <div v-for="f in files.slice(0, 4)" :key="f.id" class="relative aspect-[4/3] rounded-md overflow-hidden">
          <FilesFileThumb :file="f" />
        </div>
      </div>
      <dl class="grid grid-cols-[6rem_minmax(0,1fr)] gap-x-4 gap-y-2 text-sm tabular-nums items-baseline">
        <dt class="text-muted">
          {{ t('fileDetail.size') }}
        </dt>
        <dd>{{ formatBytes(totalSize) }}</dd>
        <template v-if="shared">
          <dt class="text-muted">
            {{ t('bulk.sharedLabel') }}
          </dt>
          <dd>{{ t('bulk.sharedCount', { n: shared }, shared) }}</dd>
        </template>
      </dl>
      <USeparator />
      <ul class="flex flex-col gap-1 text-sm">
        <li v-for="f in listed" :key="f.id" class="flex items-center gap-2 min-w-0">
          <UIcon :name="fileIcon(f.mimeType)" class="size-4 shrink-0 text-muted" />
          <span class="truncate" :title="f.name">{{ f.name }}</span>
        </li>
        <li v-if="count > listed.length" class="text-meta text-muted ps-6">
          {{ t('bulk.andMore', { n: count - listed.length }) }}
        </li>
      </ul>
    </div>
  </div>
</template>
