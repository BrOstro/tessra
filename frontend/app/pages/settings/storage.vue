<script setup lang="ts">
const { t } = useI18n()
const { data: info } = await useAsyncData('instance', () => api<InstanceInfo>('/api/v1/instance'))
</script>

<template>
  <section class="space-y-4">
    <div>
      <h2 class="font-medium">
        {{ t('storage.title') }}
      </h2>
      <p class="text-sm text-muted">
        {{ t('storage.intro') }}
      </p>
    </div>
    <StorageCheck :info="info ?? null" />
  </section>
</template>
