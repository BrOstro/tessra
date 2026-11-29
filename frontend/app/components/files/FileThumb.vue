<script setup lang="ts">
const props = defineProps<{ file: Pick<FileItem, 'id' | 'mimeType' | 'contentUrl'> }>()

const kind = computed(() => previewKind(props.file.mimeType))
const root = ref<HTMLElement>()
const snippet = ref<string | null>(null)
let observer: IntersectionObserver | undefined

async function loadSnippet() {
  const text = await textSnippet(props.file.id, props.file.contentUrl)
  snippet.value = text === null ? null : text.split(/\r?\n/).slice(0, 24).join('\n')
}

onMounted(() => {
  if (kind.value !== 'text' || !root.value) return
  observer = new IntersectionObserver((entries) => {
    if (!entries.some(e => e.isIntersecting)) return
    observer?.disconnect()
    loadSnippet()
  }, { rootMargin: '200px' })
  observer.observe(root.value)
})
onBeforeUnmount(() => observer?.disconnect())
</script>

<template>
  <div ref="root" class="absolute inset-0 grid place-items-center" :class="kind === 'text' && snippet !== null ? 'bg-default' : 'bg-elevated'">
    <img v-if="kind === 'image'" :src="file.contentUrl" alt="" loading="lazy" class="absolute inset-0 size-full object-contain">
    <pre
      v-else-if="kind === 'text' && snippet !== null"
      class="absolute inset-0 m-0 px-3 pt-8 pb-2 overflow-hidden font-mono [font-variant-ligatures:none] text-[9px] leading-[13px] text-muted whitespace-pre mask-b-from-60% select-none"
      aria-hidden="true"
      data-testid="text-thumb"
    >{{ snippet }}</pre>
    <UIcon v-else :name="fileIcon(file.mimeType)" class="size-10 text-dimmed" />
  </div>
</template>
