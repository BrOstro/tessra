<template>
	<div class="grid grid-cols-1 gap-6 lg:grid-cols-12 lg:gap-8">
		<div
			role="tablist"
			aria-label="Workflow examples"
			aria-orientation="vertical"
			class="-mx-4 flex min-w-0 gap-2 overflow-x-auto px-4 pb-1 sm:-mx-6 sm:px-6 lg:col-span-3 lg:mx-0 lg:flex-col lg:gap-1 lg:overflow-visible lg:p-0"
			@keydown="onKeydown"
		>
			<button
				v-for="(example, index) in examples"
				:id="`example-tab-${example.id}`"
				:key="example.id"
				ref="tabs"
				type="button"
				role="tab"
				:aria-selected="index === active"
				:aria-controls="`example-panel-${example.id}`"
				:tabindex="index === active ? 0 : -1"
				class="group flex shrink-0 items-center gap-3 rounded-lg border px-4 py-3 text-start transition-colors focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary lg:shrink"
				:class="index === active ? 'border-(--ui-border-accented) bg-default' : 'border-transparent hover:bg-default/60'"
				@click="active = index"
			>
				<span class="font-mono text-xs" :class="index === active ? 'text-primary' : 'text-dimmed'">{{ String(index + 1).padStart(2, '0') }}</span>
				<span class="text-[0.9375rem] font-medium whitespace-nowrap" :class="index === active ? 'text-highlighted' : 'text-muted group-hover:text-highlighted'">{{ example.label }}</span>
				<span v-if="example.ai" class="ms-auto rounded border border-default px-1.5 font-mono text-[0.6875rem] leading-5 text-muted">AI</span>
			</button>
		</div>

		<div
			:id="`example-panel-${current.id}`"
			:key="current.id"
			role="tabpanel"
			:aria-labelledby="`example-tab-${current.id}`"
			class="grid min-w-0 overflow-hidden rounded-xl border border-default bg-default lg:col-span-9 lg:grid-cols-[1.25fr_1fr]"
		>
			<div class="p-6 sm:p-8">
				<p class="text-xs font-medium tracking-wide text-dimmed uppercase">
					Arrives
				</p>
				<div class="mt-3 flex items-center gap-3 rounded-lg border border-default bg-muted px-4 py-3">
					<UIcon :name="current.incoming.icon" class="size-5 shrink-0 text-muted" />
					<div class="min-w-0">
						<p class="truncate font-mono text-sm text-highlighted">
							{{ current.incoming.name }}
						</p>
						<p class="text-xs text-muted">
							{{ current.incoming.detail }}
						</p>
					</div>
				</div>

				<ol class="mt-2">
					<li v-for="(step, index) in current.steps" :key="step.name + index" class="relative flex gap-4 pt-4">
						<span class="absolute top-0 bottom-0 left-[1.0625rem] w-px bg-(--ui-border-accented)" :class="{ 'bottom-auto h-4': index === current.steps.length - 1 }" aria-hidden="true" />
						<span class="relative grid size-9 shrink-0 place-items-center rounded-md border border-default bg-default">
							<UIcon :name="step.icon" class="size-4 text-toned" />
						</span>
						<div class="min-w-0 pt-0.5">
							<p class="text-sm font-medium text-highlighted">
								{{ step.name }}
							</p>
							<p class="text-sm text-muted">
								{{ step.detail }}
							</p>
						</div>
					</li>
				</ol>
			</div>

			<div class="flex flex-col gap-5 border-t border-default bg-muted p-6 sm:p-8 lg:border-t-0 lg:border-s">
				<p class="text-xs font-medium tracking-wide text-dimmed uppercase">
					Result
				</p>
				<p class="text-lg leading-snug text-highlighted">
					{{ current.summary }}
				</p>
				<dl class="divide-y divide-(--ui-border) rounded-lg border border-(--ui-border-accented) bg-default">
					<div v-for="row in current.result" :key="row.label" class="grid gap-0.5 px-4 py-3">
						<dt class="text-xs text-muted">
							{{ row.label }}
						</dt>
						<dd class="text-sm break-words text-highlighted">
							{{ row.value }}
						</dd>
					</div>
				</dl>
				<p class="flex items-start gap-2 text-sm text-toned">
					<UIcon :name="current.ai ? 'i-lucide-plug' : 'i-lucide-check'" class="mt-0.5 size-4 shrink-0" />
					<span>{{ current.ai || 'No AI connection needed.' }}</span>
				</p>
				<a :href="current.docs" class="mt-auto inline-flex items-center gap-1 text-sm font-medium text-primary hover:underline">
					Build it with the guide <UIcon name="i-lucide-arrow-right" class="size-4" />
				</a>
			</div>
		</div>
	</div>
</template>

<script setup lang="ts">
import { examples } from '~/utils/examples'

const active = ref(0)
const current = computed(() => examples[active.value]!)
const tabs = useTemplateRef<HTMLButtonElement[]>('tabs')

function onKeydown(event: KeyboardEvent) {
	const keys: Record<string, number> = { ArrowRight: 1, ArrowDown: 1, ArrowLeft: -1, ArrowUp: -1 }
	let next: number | null = null
	if (event.key in keys) next = (active.value + keys[event.key]! + examples.length) % examples.length
	else if (event.key === 'Home') next = 0
	else if (event.key === 'End') next = examples.length - 1
	if (next === null) return
	event.preventDefault()
	active.value = next
	tabs.value?.[next]?.focus()
}
</script>
