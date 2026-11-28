<script setup lang="ts">
import type { NavigationMenuItem } from '@nuxt/ui'

const links: NavigationMenuItem[] = [
  { label: 'API tokens', icon: 'i-lucide-key-round', to: '/settings/tokens' },
  { label: 'Storage', icon: 'i-lucide-hard-drive', to: '/settings/storage' },
  { label: 'Password', icon: 'i-lucide-lock', to: '/settings/password' },
]
</script>

<template>
  <UDashboardPanel id="settings" :ui="{ body: 'lg:py-8' }">
    <template #header>
      <UDashboardNavbar title="Settings">
        <template #leading>
          <UDashboardSidebarCollapse />
        </template>
      </UDashboardNavbar>

      <UDashboardToolbar>
        <UNavigationMenu :items="links" highlight class="-mx-1 flex-1" aria-label="Settings" />
      </UDashboardToolbar>
    </template>

    <template #body>
      <div class="w-full max-w-3xl mx-auto">
        <NuxtPage />
      </div>
    </template>
  </UDashboardPanel>
</template>
