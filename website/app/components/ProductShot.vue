<template>
	<picture>
		<template v-if="mode">
			<source type="image/avif" :srcset="srcset(mode, 'avif')" :sizes="sizes">
			<source type="image/webp" :srcset="srcset(mode, 'webp')" :sizes="sizes">
		</template>
		<template v-else>
			<source type="image/avif" media="(prefers-color-scheme: dark)" :srcset="srcset('dark', 'avif')" :sizes="sizes">
			<source type="image/webp" media="(prefers-color-scheme: dark)" :srcset="srcset('dark', 'webp')" :sizes="sizes">
			<source type="image/avif" :srcset="srcset('light', 'avif')" :sizes="sizes">
			<source type="image/webp" :srcset="srcset('light', 'webp')" :sizes="sizes">
		</template>
		<img
			:src="`/screenshots/${name}-${mode ?? 'light'}.webp`"
			:alt="alt"
			:width="width"
			:height="height"
			:loading="eager ? 'eager' : 'lazy'"
			:fetchpriority="eager ? 'high' : undefined"
			decoding="async"
			class="block h-auto w-full"
		>
	</picture>
</template>

<script setup lang="ts">
const props = defineProps<{
	name: string
	alt: string
	width: number
	height: number
	sizes?: string
	eager?: boolean
	theme?: 'light' | 'dark'
}>()

const colorMode = useColorMode()
const mounted = ref(false)
onMounted(() => mounted.value = true)
const mode = computed(() => props.theme ?? (mounted.value && colorMode.preference !== 'system' ? colorMode.value as 'light' | 'dark' : null))

function srcset(theme: string, format: string) {
	const file = `/screenshots/${props.name}-${theme}`
	return `${file}.${format} ${props.width}w, ${file}@2x.${format} ${props.width * 2}w`
}
</script>
