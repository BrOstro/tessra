<template>
	<div class="overflow-hidden rounded-lg border border-default bg-default">
		<div class="flex items-center justify-between border-b border-default py-1.5 ps-4 pe-1.5">
			<span class="font-mono text-xs text-muted">{{ filename }}</span>
			<UButton :icon="copied ? 'i-lucide-check' : 'i-lucide-copy'" :aria-label="copied ? 'Copied' : `Copy ${filename}`" color="neutral" variant="ghost" size="sm" @click="copy" />
		</div>
		<pre class="overflow-x-auto p-4 font-mono text-[0.8125rem] leading-relaxed text-highlighted"><code>{{ code }}</code></pre>
	</div>
</template>

<script setup lang="ts">
const props = defineProps<{ filename: string, code: string }>()

const copied = ref(false)
async function copy() {
	await navigator.clipboard.writeText(props.code)
	copied.value = true
	setTimeout(() => copied.value = false, 1500)
}
</script>
