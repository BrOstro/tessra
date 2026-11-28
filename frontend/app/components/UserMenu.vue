<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'

defineProps<{ collapsed?: boolean }>()

const me = useState<Me | null>('me')
const colorMode = useColorMode()

async function logout() {
  await api('/api/v1/auth/logout', { method: 'POST' })
  me.value = null
  await navigateTo('/login')
}

const modes = [
  { label: 'System', value: 'system', icon: 'i-lucide-monitor' },
  { label: 'Light', value: 'light', icon: 'i-lucide-sun' },
  { label: 'Dark', value: 'dark', icon: 'i-lucide-moon' },
]

const items = computed<DropdownMenuItem[][]>(() => [
  [{ type: 'label', label: me.value?.name ?? '', icon: 'i-lucide-user' }],
  [{
    label: 'Appearance',
    icon: 'i-lucide-sun-moon',
    children: modes.map(m => ({
      label: m.label,
      icon: m.icon,
      type: 'checkbox' as const,
      checked: colorMode.preference === m.value,
      onSelect: (e: Event) => {
        e.preventDefault()
        colorMode.preference = m.value
      },
    })),
  }],
  [{ label: 'Sign out', icon: 'i-lucide-log-out', onSelect: logout }],
])
</script>

<template>
  <UDropdownMenu :items="items" :content="{ align: 'center', collisionPadding: 12 }" :ui="{ content: collapsed ? 'w-48' : 'w-(--reka-dropdown-menu-trigger-width)' }">
    <UButton
      :label="collapsed ? undefined : me?.name"
      icon="i-lucide-circle-user-round"
      :trailing-icon="collapsed ? undefined : 'i-lucide-chevrons-up-down'"
      color="neutral"
      variant="ghost"
      block
      :square="collapsed"
      :aria-label="collapsed ? 'Account' : undefined"
      class="data-[state=open]:bg-elevated"
      :ui="{ trailingIcon: 'text-dimmed' }"
    />
  </UDropdownMenu>
</template>
