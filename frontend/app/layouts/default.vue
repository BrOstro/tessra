<script setup lang="ts">
import type { NavigationMenuItem } from '@nuxt/ui'

const { t } = useI18n()
const open = ref(false)

const items = computed<NavigationMenuItem[]>(() => [
  { label: t('nav.files'), icon: 'i-lucide-files', to: '/', exact: true, onSelect: () => { open.value = false } },
  {
    label: t('nav.settings'),
    icon: 'i-lucide-settings',
    to: '/settings',
    type: 'trigger',
    defaultOpen: true,
    children: [
      { label: t('nav.sharex'), icon: 'i-lucide-camera', to: '/settings/sharex', onSelect: () => { open.value = false } },
      { label: t('nav.tokens'), icon: 'i-lucide-key-round', to: '/settings/tokens', onSelect: () => { open.value = false } },
      { label: t('nav.storage'), icon: 'i-lucide-hard-drive', to: '/settings/storage', onSelect: () => { open.value = false } },
      { label: t('nav.password'), icon: 'i-lucide-lock', to: '/settings/password', onSelect: () => { open.value = false } },
    ],
  },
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
      class="bg-elevated/25"
      :ui="{ footer: 'lg:border-t lg:border-default' }"
    >
      <template #header="{ collapsed }">
        <NuxtLink to="/" class="flex items-center gap-2 font-semibold" :class="{ 'mx-auto': collapsed }">
          <UIcon name="i-lucide-hexagon" class="size-5 text-primary shrink-0" />
          <span v-if="!collapsed">Tessra</span>
        </NuxtLink>
      </template>

      <template #default="{ collapsed }">
        <UNavigationMenu :collapsed="collapsed" :items="items" orientation="vertical" tooltip popover :aria-label="t('nav.main')" />
      </template>

      <template #footer="{ collapsed }">
        <UserMenu :collapsed="collapsed" />
      </template>
    </UDashboardSidebar>

    <slot />
  </UDashboardGroup>
</template>
