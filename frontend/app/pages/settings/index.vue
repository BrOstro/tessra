<script setup lang="ts">
definePageMeta({
  redirect: (to) => {
    const tab = to.query.tab
    return { path: `/settings/${typeof tab === 'string' && ['sharex', 'storage', 'password'].includes(tab) ? tab : 'tokens'}`, query: {} }
  },
})
</script>

<template>
  <div />
</template>
