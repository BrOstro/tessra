<script setup lang="ts">
import type { DropdownMenuItem } from '@nuxt/ui'

const { t } = useI18n()
const toast = useToast()
const { connections, refresh, upsert, remove, typeName, type } = useConnections()

const loading = ref(false)
const error = ref<unknown>(null)
const busy = ref<string | null>(null)
const dialogOpen = ref(false)
const editing = ref<ConnectionItem | null>(null)
const deleting = ref<ConnectionItem | null>(null)

async function load() {
  loading.value = true
  try {
    await refresh()
    error.value = null
  }
  catch (e) {
    error.value = e
  }
  finally {
    loading.value = false
  }
}

await load()

function openCreate() {
  editing.value = null
  dialogOpen.value = true
}

function openEdit(item: ConnectionItem) {
  editing.value = item
  dialogOpen.value = true
}

async function test(item: ConnectionItem) {
  busy.value = item.id
  try {
    const tested = await api<ConnectionItem>(`/api/v1/connections/${item.id}/test`, { method: 'POST' })
    upsert(tested)
    toast.add({
      title: tested.lastTest?.passed ? t('connections.testPassedFor', { name: tested.name }) : t('connections.testFailedFor', { name: tested.name }),
      color: tested.lastTest?.passed ? 'success' : 'error',
      icon: tested.lastTest?.passed ? 'i-lucide-circle-check' : 'i-lucide-circle-x',
    })
    if (!tested.lastTest?.passed) openEdit(tested)
  }
  catch (e) {
    toast.add({ title: t('connections.testError'), description: problemMessage(e), color: 'error', icon: 'i-lucide-circle-alert' })
  }
  finally {
    busy.value = null
  }
}

async function confirmDelete() {
  const item = deleting.value
  if (!item) return
  busy.value = item.id
  try {
    await api(`/api/v1/connections/${item.id}`, { method: 'DELETE' })
    remove(item.id)
    deleting.value = null
  }
  catch (e) {
    toast.add({ title: t('connections.deleteError'), description: problemMessage(e), color: 'error', icon: 'i-lucide-circle-alert' })
  }
  finally {
    busy.value = null
  }
}

function actions(item: ConnectionItem): DropdownMenuItem[][] {
  return [[
    { label: t('connections.test'), icon: 'i-lucide-plug-zap', disabled: !item.installed, onSelect: () => test(item) },
    { label: t('connections.edit'), icon: 'i-lucide-pencil', disabled: !item.installed, onSelect: () => openEdit(item) },
  ], [
    { label: t('common.delete'), icon: 'i-lucide-trash-2', color: 'error', onSelect: () => { deleting.value = item } },
  ]]
}

function host(endpoint: string | null) {
  if (!endpoint) return ''
  try {
    return new URL(endpoint).host
  }
  catch {
    return endpoint
  }
}
</script>

<template>
  <div class="space-y-4" data-testid="connection-list">
    <div class="flex flex-wrap items-start justify-between gap-3">
      <p class="text-muted max-w-2xl">
        {{ t('connections.intro') }}
        <AppDocsLink path="/automations/connections" class="align-baseline" />
      </p>
      <UButton icon="i-lucide-plus" data-testid="connection-new" @click="openCreate">
        {{ t('connections.new') }}
      </UButton>
    </div>

    <UAlert v-if="error" color="error" variant="subtle" :title="t('connections.loadError')" :description="problemMessage(error)">
      <template #actions>
        <UButton size="xs" color="neutral" variant="outline" @click="load">
          {{ t('common.retry') }}
        </UButton>
      </template>
    </UAlert>

    <UEmpty
      v-else-if="connections.length === 0 && !loading"
      icon="i-lucide-plug"
      :title="t('connections.empty')"
      :description="t('connections.emptyHelp')"
      :actions="[{ label: t('connections.new'), icon: 'i-lucide-plus', onClick: openCreate }]"
      class="py-16"
    />

    <div v-else class="border border-default rounded-lg overflow-x-auto">
      <table class="w-full">
        <thead class="text-muted text-meta bg-muted">
          <tr class="border-b border-default">
            <th class="text-start font-medium px-3 py-2">
              {{ t('connections.column.name') }}
            </th>
            <th class="text-start font-medium px-3 py-2 hidden md:table-cell">
              {{ t('connections.column.endpoint') }}
            </th>
            <th class="text-start font-medium px-3 py-2 hidden md:table-cell">
              {{ t('connections.column.status') }}
            </th>
            <th class="text-start font-medium px-3 py-2 hidden lg:table-cell">
              {{ t('connections.column.usage') }}
            </th>
            <th class="w-10" />
          </tr>
        </thead>
        <tbody class="divide-y divide-default">
          <tr v-for="item in connections" :key="item.id" class="h-14" data-testid="connection-row">
            <td class="px-3 py-2 max-w-0 w-2/5">
              <div class="flex items-center gap-2 min-w-0">
                <UIcon :name="type(item.typeId)?.icon || 'i-lucide-plug'" class="size-4 shrink-0 text-muted" />
                <button type="button" class="font-medium text-highlighted hover:underline truncate text-start" :disabled="!item.installed" @click="openEdit(item)">
                  {{ item.name }}
                </button>
              </div>
              <div class="flex flex-wrap items-center gap-1.5 mt-0.5 text-meta text-muted">
                <span>{{ item.installed ? typeName(item.typeId) : t('connections.notInstalled') }}</span>
                <span v-if="item.usedBy.length">· {{ t('connections.usedBy', item.usedBy.length) }}</span>
              </div>
            </td>
            <td class="px-3 py-2 text-muted hidden md:table-cell font-mono text-sm truncate max-w-0">
              {{ host(item.endpoint) }}
            </td>
            <td class="px-3 py-2 hidden md:table-cell whitespace-nowrap" data-testid="connection-status">
              <span v-if="item.lastTest" class="inline-flex items-center gap-1.5" :title="formatDate(item.lastTest.at)">
                <UIcon :name="item.lastTest.passed ? 'i-lucide-circle-check' : 'i-lucide-circle-x'" class="size-4" :class="item.lastTest.passed ? 'text-success' : 'text-error'" />
                {{ item.lastTest.passed ? t('connections.statusPassed') : t('connections.statusFailed') }}
              </span>
              <span v-else class="text-muted">{{ t('connections.notTested') }}</span>
            </td>
            <td class="px-3 py-2 text-muted hidden lg:table-cell tabular-nums whitespace-nowrap">
              {{ t('connections.requestsToday', item.today?.requests ?? 0) }}
              <span v-if="item.limits.perDay"> / {{ item.limits.perDay }}</span>
            </td>
            <td class="px-2 py-2 text-end">
              <UDropdownMenu :items="actions(item)" :content="{ align: 'end' }">
                <UButton icon="i-lucide-ellipsis" size="sm" color="neutral" variant="ghost" :loading="busy === item.id" :aria-label="t('connections.more', { name: item.name })" data-testid="connection-more" />
              </UDropdownMenu>
            </td>
          </tr>
        </tbody>
      </table>
    </div>

    <ConnectionsConnectionDialog v-model:open="dialogOpen" :connection="editing" @edit="openEdit" />

    <UModal
      :open="!!deleting"
      :title="t('connections.deleteTitle', { name: deleting?.name ?? '' })"
      :description="deleting?.usedBy.length ? t('connections.deleteInUse', { workflows: deleting.usedBy.map(u => u.name).join(', ') }) : t('connections.deleteHelp')"
      @update:open="v => { if (!v) deleting = null }"
    >
      <template #footer>
        <div class="flex justify-end gap-2 w-full">
          <UButton color="neutral" variant="ghost" @click="deleting = null">
            {{ t('common.cancel') }}
          </UButton>
          <UButton color="error" :loading="!!busy" :disabled="!!deleting?.usedBy.length" data-testid="connection-delete" @click="confirmDelete">
            {{ t('common.delete') }}
          </UButton>
        </div>
      </template>
    </UModal>
  </div>
</template>
