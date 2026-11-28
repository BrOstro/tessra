<script setup lang="ts">
const { data: info } = await useAsyncData('instance', () => api<InstanceInfo>('/api/v1/instance'))
</script>

<template>
  <section class="space-y-4">
    <div>
      <h2 class="font-medium">
        Storage
      </h2>
      <p class="text-sm text-muted">
        Where uploaded files are kept. The test writes a small file, reads it back and deletes it.
      </p>
    </div>
    <StorageCheck :info="info ?? null" />
  </section>
</template>
