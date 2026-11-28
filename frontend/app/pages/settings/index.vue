<script setup lang="ts">
definePageMeta({
  redirect: (to) => {
    const tab = to.query.tab
    return { path: `/settings/${tab === 'storage' || tab === 'password' ? tab : 'tokens'}`, query: {} }
  },
})
</script>

<template>
  <div />
</template>
