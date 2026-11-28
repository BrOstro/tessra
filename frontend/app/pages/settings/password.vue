<script setup lang="ts">
const { t } = useI18n()
const toast = useToast()
const currentPassword = ref('')
const newPassword = ref('')
const confirm = ref('')
const error = ref<string | null>(null)
const loading = ref(false)

async function changePassword() {
  error.value = null
  if (newPassword.value !== confirm.value) {
    error.value = t('password.mismatch')
    return
  }
  loading.value = true
  try {
    await api('/api/v1/auth/password', {
      method: 'POST',
      body: { currentPassword: currentPassword.value, newPassword: newPassword.value },
    })
    currentPassword.value = newPassword.value = confirm.value = ''
    toast.add({ title: t('password.changed'), description: t('password.changedDescription'), color: 'success', icon: 'i-lucide-check' })
  }
  catch (e) {
    error.value = problemMessage(e)
  }
  finally {
    loading.value = false
  }
}
</script>

<template>
  <section class="space-y-4">
    <AppSectionHeader :title="t('password.title')" :description="t('password.intro')" />
    <form class="space-y-4 max-w-md" @submit.prevent="changePassword">
      <UFormField :label="t('password.current')" name="currentPassword">
        <UInput v-model="currentPassword" type="password" autocomplete="current-password" required class="w-full" />
      </UFormField>
      <UFormField :label="t('password.new')" name="newPassword" :help="t('password.newHelp')">
        <UInput v-model="newPassword" type="password" autocomplete="new-password" required minlength="12" class="w-full" />
      </UFormField>
      <UFormField :label="t('password.confirm')" name="confirm">
        <UInput v-model="confirm" type="password" autocomplete="new-password" required class="w-full" />
      </UFormField>
      <UAlert v-if="error" color="error" variant="subtle" :title="error" icon="i-lucide-circle-alert" />
      <UButton type="submit" :loading="loading">
        {{ t('password.submit') }}
      </UButton>
    </form>
  </section>
</template>
