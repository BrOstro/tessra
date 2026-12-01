<script setup lang="ts">
import type { FieldContext } from '../SettingField.vue'

const props = defineProps<{ id?: string, schema: SettingSchema, placeholder?: string, siblings: Record<string, unknown>, connectionId?: string }>()
const model = defineModel<unknown>()
const ctx = inject<ComputedRef<FieldContext> | null>('workflow-field', null)

const connectionSetting = computed(() => Object.entries(ctx?.value.node?.settings.properties ?? {}).find(([, s]) => s['x-type'] === 'connection'))
const connection = computed(() => props.connectionId ?? (props.siblings[connectionSetting.value?.[0] ?? 'connection'] as { id?: string } | undefined)?.id)
const required = computed(() => connectionSetting.value?.[1]['x-features'] ?? [])

const value = computed({
  get: () => typeof model.value === 'string' && model.value ? model.value : undefined,
  set: (v: string | undefined) => { model.value = v },
})
</script>

<template>
  <AiModelPicker
    :id="id"
    v-model="value"
    :connection-id="connection"
    :required-features="required"
    inherit
    :disabled="ctx?.readonly"
    data-testid="ai-model"
  />
</template>
