<script setup lang="ts">
const props = defineProps<{ services: ConnectionService[] }>()
const emit = defineEmits<{ pick: [service: ConnectionService] }>()

const { t } = useI18n()
const { categoryName } = useConnections()
const services = computed(() => props.services)

const query = ref('')
const category = ref<string | null>(null)

const categories = computed(() => {
  const ids = [...new Set(services.value.map(s => s.category))]
  return ids.sort((a, b) => rank(a) - rank(b) || a.localeCompare(b))
})

function rank(id: string) {
  const i = connectionCategoryOrder.indexOf(id)
  return i < 0 ? connectionCategoryOrder.length - 1 : i
}

function matches(service: ConnectionService, words: string[]) {
  const haystack = [service.name, service.description, ...service.keywords, categoryName(service.category)].join(' ').toLowerCase()
  return words.every(w => haystack.includes(w))
}

const groups = computed(() => {
  const words = query.value.trim().toLowerCase().split(/\s+/).filter(Boolean)
  return categories.value
    .filter(c => words.length || !category.value || c === category.value)
    .map(c => ({ id: c, name: categoryName(c), items: services.value.filter(s => s.category === c && matches(s, words)) }))
    .filter(g => g.items.length)
})

const navItems = computed(() => [
  { label: t('connections.picker.all'), value: null as string | null },
  ...categories.value.map(c => ({ label: categoryName(c), value: c as string | null })),
])

const searchInput = useTemplateRef('search')
onMounted(() => nextTick(() => searchInput.value?.inputRef?.focus()))
</script>

<template>
  <div class="flex flex-col gap-3 min-h-0" data-testid="connection-service-picker">
    <UInput
      ref="search"
      v-model="query"
      icon="i-lucide-search"
      :placeholder="t('connections.picker.search')"
      :aria-label="t('connections.picker.search')"
      class="w-full"
      data-testid="connection-service-search"
    />
    <div class="flex gap-4 min-h-0">
      <nav class="hidden sm:flex flex-col gap-0.5 w-44 shrink-0" :aria-label="t('connections.picker.categories')">
        <UButton
          v-for="item in navItems"
          :key="item.value ?? 'all'"
          :label="item.label"
          color="neutral"
          :variant="category === item.value && !query ? 'soft' : 'ghost'"
          size="sm"
          class="justify-start"
          :disabled="!!query"
          @click="category = item.value"
        />
      </nav>
      <div class="flex-1 min-w-0 space-y-4 overflow-y-auto max-h-[60vh] pe-1">
        <section v-for="group in groups" :key="group.id" :aria-label="group.name">
          <h3 class="text-meta font-medium text-muted mb-1.5">
            {{ group.name }}
          </h3>
          <div class="grid sm:grid-cols-2 gap-1.5">
            <button
              v-for="service in group.items"
              :key="service.key"
              type="button"
              class="flex items-start gap-3 rounded-md p-2.5 text-start hover:bg-elevated focus-visible:outline-2 focus-visible:outline-primary"
              :data-testid="`connection-service-${service.key}`"
              @click="emit('pick', service)"
            >
              <ConnectionsServiceLogo :logo="service.logo" />
              <span class="min-w-0">
                <span class="block text-sm font-medium text-highlighted truncate">{{ service.name }}</span>
                <span class="block text-meta text-muted line-clamp-2">{{ service.description }}</span>
              </span>
            </button>
          </div>
        </section>
        <UEmpty v-if="!groups.length" icon="i-lucide-search-x" :title="t('connections.picker.none')" :description="t('connections.picker.noneHelp')" class="py-10" />
      </div>
    </div>
  </div>
</template>
