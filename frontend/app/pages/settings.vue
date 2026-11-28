<script setup lang="ts">
import type { NavigationMenuItem } from '@nuxt/ui'

const { t } = useI18n()

const links = computed<NavigationMenuItem[]>(() => [
  { label: t('nav.sharex'), icon: 'i-lucide-camera', to: '/settings/sharex' },
  { label: t('nav.tokens'), icon: 'i-lucide-key-round', to: '/settings/tokens' },
  { label: t('nav.storage'), icon: 'i-lucide-hard-drive', to: '/settings/storage' },
  { label: t('nav.password'), icon: 'i-lucide-lock', to: '/settings/password' },
])
</script>

<template>
  <UDashboardPanel id="settings" :ui="{ body: 'lg:py-8' }">
    <template #header>
      <UDashboardNavbar :title="t('nav.settings')">
        <template #leading>
          <UDashboardSidebarCollapse />
        </template>
      </UDashboardNavbar>

      <UDashboardToolbar>
        <UNavigationMenu :items="links" highlight class="-mx-1 flex-1" :aria-label="t('nav.settings')" />
      </UDashboardToolbar>
    </template>

    <template #body>
      <div class="w-full max-w-3xl mx-auto">
        <NuxtPage />
      </div>
    </template>
  </UDashboardPanel>
</template>
