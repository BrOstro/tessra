<script setup lang="ts">
import type { TreeItem } from '@nuxt/ui'

const emit = defineEmits<{ navigate: [] }>()

const { t } = useI18n()
const route = useRoute()
const toast = useToast()
const { folders, loaded, children, path, create } = useFolders()
const drag = useDragMove()

type FolderNode = TreeItem & { value: string, children?: FolderNode[] }

function nodes(parentId: string | null): FolderNode[] {
  return children(parentId).map((f) => {
    const nested = nodes(f.id)
    return { value: f.id, label: f.name, children: nested.length ? nested : undefined }
  })
}

const tree = computed(() => nodes(null))
const currentId = computed(() => typeof route.query.folder === 'string' ? route.query.folder : null)
const atRoot = computed(() => !currentId.value && !route.query.tag)

function find(list: FolderNode[], id: string): FolderNode | undefined {
  for (const node of list) {
    if (node.value === id) return node
    const found = node.children && find(node.children, id)
    if (found) return found
  }
}

const selected = computed(() => currentId.value ? find(tree.value, currentId.value) : undefined)
const expanded = ref<string[]>([])
watch([currentId, folders], () => {
  expanded.value = [...new Set([...expanded.value, ...path(currentId.value).map(f => f.id)])]
}, { immediate: true })

function go(folder: string | null) {
  emit('navigate')
  navigateTo({ path: '/', query: folder ? { folder } : {} })
}

function onSelect(e: { preventDefault: () => void }, item: FolderNode) {
  e.preventDefault()
  go(item.value)
}

const dropTarget = ref<string | null>(null)
let expandTimer: ReturnType<typeof setTimeout> | undefined

function onDragOver(e: DragEvent, id: string | null, node?: FolderNode, isExpanded?: boolean) {
  if (!drag.over(e, id)) return
  const key = id ?? 'root'
  if (dropTarget.value === key) return
  dropTarget.value = key
  clearTimeout(expandTimer)
  if (node?.children?.length && !isExpanded) {
    expandTimer = setTimeout(() => { expanded.value = [...expanded.value, node.value] }, 700)
  }
}

function onDragLeave(id: string | null) {
  if (dropTarget.value !== (id ?? 'root')) return
  dropTarget.value = null
  clearTimeout(expandTimer)
}

function onDrop(e: DragEvent, id: string | null) {
  dropTarget.value = null
  clearTimeout(expandTimer)
  drag.drop(e, id)
}

const createOpen = ref(false)
const createError = ref<string | null>(null)
const createBusy = ref(false)
watch(createOpen, () => { createError.value = null })

async function submitCreate(name: string) {
  createBusy.value = true
  createError.value = null
  try {
    const folder = await create(name, null)
    toast.add({ title: t('folders.created'), description: folder.name, color: 'success', icon: 'i-lucide-check' })
    createOpen.value = false
    go(folder.id)
  }
  catch (e) {
    createError.value = problemMessage(e)
  }
  finally {
    createBusy.value = false
  }
}

const rowClass = 'relative w-full flex items-center gap-1.5 px-2.5 py-1.5 text-sm rounded-md select-none focus-visible:outline-2 focus-visible:outline-primary'
</script>

<template>
  <div class="space-y-1" data-testid="folder-tree-panel">
    <button
      type="button"
      :class="[rowClass, atRoot ? 'text-primary bg-elevated' : 'text-default hover:bg-elevated/50', dropTarget === 'root' && 'ring-1 ring-inset ring-primary bg-elevated']"
      :aria-current="atRoot ? 'page' : undefined"
      data-testid="folder-tree-root"
      @click="go(null)"
      @dragover="onDragOver($event, null)"
      @dragleave="onDragLeave(null)"
      @drop.prevent.stop="onDrop($event, null)"
    >
      <UIcon name="i-lucide-files" class="size-5 shrink-0" />
      <span class="truncate">{{ t('folders.allFiles') }}</span>
    </button>

    <UTree
      v-if="tree.length"
      v-model:expanded="expanded"
      :model-value="selected"
      :items="tree"
      :get-key="(item: FolderNode) => item.value"
      :aria-label="t('nav.folders')"
      class="w-full"
      data-testid="folder-tree"
      @select="onSelect"
    >
      <template #item-wrapper="{ item, expanded: isExpanded, selected: isSelected, ui }">
        <button
          type="button"
          draggable="true"
          data-slot="link"
          :class="[ui.link({ selected: isSelected }), dropTarget === item.value && 'ring-1 ring-inset ring-primary bg-elevated']"
          @dragstart="drag.startFolder($event, item.value)"
          @dragend="drag.end()"
          @dragover="onDragOver($event, item.value, item, isExpanded)"
          @dragleave="onDragLeave(item.value)"
          @drop.prevent.stop="onDrop($event, item.value)"
        >
          <UIcon :name="isExpanded && item.children?.length ? 'i-lucide-folder-open' : 'i-lucide-folder'" data-slot="linkLeadingIcon" :class="ui.linkLeadingIcon()" />
          <span data-slot="linkLabel" :class="ui.linkLabel()">{{ item.label }}</span>
          <span v-if="item.children?.length" data-slot="linkTrailing" :class="ui.linkTrailing()">
            <UIcon name="i-lucide-chevron-down" data-slot="linkTrailingIcon" :class="ui.linkTrailingIcon()" />
          </span>
        </button>
      </template>
    </UTree>

    <div v-else-if="loaded" class="flex items-start gap-2 rounded-md border border-dashed border-default px-2.5 py-2 text-xs text-muted" data-testid="folders-empty">
      <UIcon name="i-lucide-folder-open" class="mt-0.5 size-4 shrink-0 text-dimmed" />
      <span>{{ t('folders.treeEmpty') }}</span>
    </div>

    <button type="button" :class="[rowClass, 'text-muted hover:text-highlighted hover:bg-elevated/50']" @click="createOpen = true">
      <UIcon name="i-lucide-folder-plus" class="size-5 shrink-0" />
      <span class="truncate">{{ t('folders.createTopLevel') }}</span>
    </button>

    <FilesFolderNameDialog
      v-model:open="createOpen"
      :title="t('folders.newTitle')"
      :submit-label="t('folders.create')"
      :error="createError"
      :busy="createBusy"
      @submit="submitCreate"
    />
  </div>
</template>
