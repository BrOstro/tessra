<script setup lang="ts">
import type { NavigationMenuItem } from '@nuxt/ui'

const { t } = useI18n()
const open = ref(false)
const { designSystem } = useRuntimeConfig().public
const settings = useSettingsNav()
const route = useRoute()
const { folders, children, refresh: refreshFolders } = useFolders()
onMounted(() => { refreshFolders().catch(() => {}) })

function folderItems(parentId: string | null, depth: number): NavigationMenuItem[] {
  return children(parentId).map(f => ({
    value: f.id,
    label: f.name,
    icon: 'i-lucide-folder',
    to: { path: '/', query: { folder: f.id } },
    active: route.path === '/' && route.query.folder === f.id,
    defaultOpen: false,
    children: depth < 3 && children(f.id).length ? folderItems(f.id, depth + 1) : undefined,
    onSelect: () => { open.value = false },
  }))
}

const items = computed<NavigationMenuItem[]>(() => [
  { label: t('nav.files'), icon: 'i-lucide-files', to: '/', active: route.path === '/' && !route.query.folder, onSelect: () => { open.value = false } },
  ...(folders.value.length
    ? [{ value: 'folders', label: t('nav.folders'), icon: 'i-lucide-folder-tree', type: 'trigger' as const, children: folderItems(null, 1) }]
    : []),
  { label: t('nav.shares'), icon: 'i-lucide-link', to: '/shares', onSelect: () => { open.value = false } },
  { label: t('nav.trash'), icon: 'i-lucide-trash-2', to: '/trash', onSelect: () => { open.value = false } },
  {
    value: 'settings',
    label: t('nav.settings'),
    icon: 'i-lucide-settings',
    to: '/settings',
    type: 'trigger',
    defaultOpen: true,
    children: settings.value.flatMap(g => g.items).map(i => ({ ...i, onSelect: () => { open.value = false } })),
  },
  ...(designSystem ? [{ label: t('nav.designSystem'), icon: 'i-lucide-palette', to: '/design-system', onSelect: () => { open.value = false } }] : []),
])
</script>

<template>
  <UDashboardGroup storage="local" storage-key="tessra.dashboard" unit="rem">
    <UDashboardSidebar
      id="main"
      v-model:open="open"
      collapsible
      resizable
      :min-size="12"
      :default-size="15"
      :max-size="22"
      class="bg-muted"
      :ui="{ footer: 'lg:border-t lg:border-default' }"
    >
      <template #header="{ collapsed }">
        <NuxtLink to="/" class="flex rounded-md" :class="{ 'mx-auto': collapsed }" :aria-label="t('nav.home')">
          <AppLogo :wordmark="!collapsed" />
        </NuxtLink>
      </template>

      <template #default="{ collapsed }">
        <UDashboardSearchButton :collapsed="collapsed" :label="t('search.button')" class="bg-transparent ring-default" />
        <UNavigationMenu :collapsed="collapsed" :items="items" orientation="vertical" tooltip popover :aria-label="t('nav.main')" />
      </template>

      <template #footer="{ collapsed }">
        <UserMenu :collapsed="collapsed" />
      </template>
    </UDashboardSidebar>

    <AppSearch />

    <slot />
  </UDashboardGroup>
</template>
