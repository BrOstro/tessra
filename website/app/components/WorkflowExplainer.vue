<template>
	<div class="overflow-hidden rounded-xl border border-default bg-default">
		<div role="tablist" aria-label="Workflow examples" class="flex overflow-x-auto border-b border-default" @keydown="onKeydown">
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
				class="relative shrink-0 px-5 py-4 text-sm font-medium whitespace-nowrap transition-colors focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-primary"
				:class="index === active ? 'text-highlighted' : 'text-muted hover:text-highlighted'"
				@click="active = index"
			>
				{{ example.label }}
				<span v-if="example.ai" class="ms-1.5 font-mono text-xs text-dimmed">AI</span>
				<span v-if="index === active" class="absolute inset-x-5 bottom-0 h-0.5 bg-primary" />
			</button>
		</div>

		<Transition mode="out-in" enter-active-class="transition-opacity duration-150 motion-reduce:transition-none" leave-active-class="transition-opacity duration-100 motion-reduce:transition-none" enter-from-class="opacity-0" leave-to-class="opacity-0">
			<div
				:id="`example-panel-${current.id}`"
				:key="current.id"
				role="tabpanel"
				:aria-labelledby="`example-tab-${current.id}`"
				class="grid gap-px bg-(--ui-border) lg:grid-cols-[1fr_1.35fr_1fr]"
			>
				<div class="flex flex-col gap-4 bg-default p-6 sm:p-8">
					<p class="text-xs font-medium tracking-wide text-dimmed uppercase">
						Arrives
					</p>
					<div class="flex items-start gap-3 rounded-lg border border-default bg-muted p-4">
						<UIcon :name="current.incoming.icon" class="mt-0.5 size-5 shrink-0 text-muted" />
						<div class="min-w-0">
							<p class="font-mono text-sm break-words text-highlighted">
								{{ current.incoming.name }}
							</p>
							<p class="mt-1 text-sm text-muted">
								{{ current.incoming.detail }}
							</p>
						</div>
					</div>
					<p class="text-sm leading-relaxed text-toned">
						{{ current.summary }}
					</p>
				</div>

				<div class="bg-default p-6 sm:p-8">
					<p class="mb-4 text-xs font-medium tracking-wide text-dimmed uppercase">
						Steps
					</p>
					<ol class="relative">
						<li v-for="(step, index) in current.steps" :key="step.name + index" class="relative flex gap-4 pb-5 last:pb-0">
							<span v-if="index < current.steps.length - 1" class="absolute top-9 bottom-1 left-[1.0625rem] w-px bg-(--ui-border-accented)" aria-hidden="true" />
							<span class="grid size-9 shrink-0 place-items-center rounded-md border border-default bg-muted">
								<UIcon :name="step.icon" class="size-4 text-toned" />
							</span>
							<div class="min-w-0 pt-1">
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

				<div class="flex flex-col gap-4 bg-default p-6 sm:p-8">
					<p class="text-xs font-medium tracking-wide text-dimmed uppercase">
						Result
					</p>
					<dl class="divide-y divide-(--ui-border) rounded-lg border border-default">
						<div v-for="row in current.result" :key="row.label" class="grid gap-1 px-4 py-3">
							<dt class="text-xs text-muted">
								{{ row.label }}
							</dt>
							<dd class="text-sm break-words text-highlighted">
								{{ row.value }}
							</dd>
						</div>
					</dl>
					<p class="flex items-start gap-2 text-sm" :class="current.ai ? 'text-toned' : 'text-muted'">
						<UIcon :name="current.ai ? 'i-lucide-plug' : 'i-lucide-check'" class="mt-0.5 size-4 shrink-0" />
						<span>{{ current.ai || 'No AI connection needed.' }}</span>
					</p>
					<a :href="current.docs" class="mt-auto inline-flex items-center gap-1 text-sm font-medium text-primary hover:underline">
						Read the guide <UIcon name="i-lucide-arrow-right" class="size-4" />
					</a>
				</div>
			</div>
		</Transition>
	</div>
</template>

<script setup lang="ts">
import { examples } from '~/utils/examples'

const active = ref(0)
const current = computed(() => examples[active.value]!)
const tabs = useTemplateRef<HTMLButtonElement[]>('tabs')

function onKeydown(event: KeyboardEvent) {
	const keys: Record<string, number> = { ArrowRight: 1, ArrowLeft: -1 }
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
