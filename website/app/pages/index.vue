<template>
	<main id="content">
		<section class="px-4 pt-12 sm:px-6 sm:pt-16 lg:pt-20">
			<div class="mx-auto max-w-(--site-wide)">
				<p class="flex items-center gap-3 text-sm text-muted">
					<BrandMark class="size-7" />
					<span class="font-medium text-highlighted">Avenvail</span>
					<span class="h-4 w-px bg-(--ui-border-accented)" aria-hidden="true" />
					<span>Self-hosted file library</span>
				</p>
				<div class="mt-8 grid gap-8 lg:grid-cols-12 lg:items-end lg:gap-10">
					<h1 class="text-[2.75rem] leading-[0.98] font-semibold tracking-[-0.045em] text-balance text-highlighted sm:text-6xl lg:col-span-8 lg:text-[4.5rem] xl:text-[5rem]">
						A place for everything you keep.
					</h1>
					<div class="lg:col-span-4 lg:pb-2">
						<p class="text-lg leading-relaxed text-toned">
							Capture, organize, share and automate your files with a self-hosted library that belongs to you.
						</p>
						<div class="mt-6 flex flex-wrap items-center gap-3">
							<UButton href="#install" label="Install Avenvail" size="lg" />
							<UButton :href="links.github" label="View on GitHub" icon="i-simple-icons-github" color="neutral" variant="outline" size="lg" />
						</div>
					</div>
				</div>

				<div class="mt-10 sm:mt-14">
					<ShotFrame class="shadow-[0_24px_60px_-30px_rgb(0_0_0/0.35)] dark:shadow-none">
						<ProductShot name="library" alt="The Avenvail file library: a folder tree, a grid of photos and an inspector showing a photo's details, tags and share link." :width="1440" :height="900" sizes="(min-width: 85rem) 85rem, 100vw" eager />
					</ShotFrame>
					<div class="mt-3 hidden grid-cols-[15.6fr_16.7fr_42.7fr_25fr] text-xs text-muted lg:grid" aria-hidden="true">
						<div v-for="part in anatomy" :key="part.label" class="border-t border-(--ui-border-accented) pt-2 pe-4">
							<span class="font-medium text-toned">{{ part.label }}</span> {{ part.text }}
						</div>
					</div>
				</div>
			</div>
		</section>

		<section aria-labelledby="library" class="px-4 pt-20 pb-20 sm:px-6 lg:pt-28 lg:pb-24">
			<div class="mx-auto max-w-(--site-width)">
				<SectionLabel index="01">
					Library
				</SectionLabel>
				<div class="mt-5 grid gap-6 lg:grid-cols-12 lg:gap-10">
					<h2 id="library" class="text-3xl font-semibold tracking-tight text-balance text-highlighted sm:text-[2.75rem] sm:leading-[1.08] lg:col-span-6">
						Organized the way you think about it.
					</h2>
					<p class="text-lg leading-relaxed text-toned lg:col-span-5 lg:col-start-8 lg:pt-1">
						Folders for where things belong, tags for what they are, and your own typed fields for the details that matter: a merchant, a due date, a rating.
					</p>
				</div>

				<div class="mt-12 grid gap-10 lg:grid-cols-[minmax(0,1fr)_22.5rem] lg:gap-8">
					<div class="min-w-0">
						<div class="flex flex-wrap items-center gap-x-4 gap-y-2">
							<p class="inline-flex items-center gap-2 rounded-md border border-default bg-muted px-3 py-1.5 font-mono text-sm text-highlighted">
								<UIcon name="i-lucide-search" class="size-4 text-muted" />tag:receipts total&gt;25
							</p>
							<p class="text-sm text-muted">
								Search understands words, tags, folders, types and fields.
							</p>
						</div>
						<ShotFrame class="mt-4">
							<ProductShot name="search" alt="Search results for tag:receipts total>25, with the query turned into two filter chips and two matching receipts." :width="976" :height="440" sizes="(min-width: 75rem) 51rem, 100vw" />
						</ShotFrame>
						<dl class="mt-10 grid gap-x-8 gap-y-6 sm:grid-cols-2">
							<div v-for="item in library" :key="item.title" class="border-t border-default pt-4">
								<dt class="font-medium text-highlighted">
									{{ item.title }}
								</dt>
								<dd class="mt-1 text-sm leading-relaxed text-muted">
									{{ item.text }}
								</dd>
							</div>
						</dl>
					</div>
					<figure class="lg:pt-12">
						<ShotFrame class="mx-auto max-w-[22.5rem]">
							<ProductShot name="inspector" alt="The inspector for a receipt image: the tags garden and receipts, the fields Merchant, Receipt date and Total, and an OCR text attachment." :width="360" :height="496" sizes="22.5rem" />
						</ShotFrame>
						<figcaption class="mx-auto mt-3 max-w-[22.5rem] text-sm text-muted">
							One receipt in the inspector: tags, fields read from the receipt, and the text found in the image.
						</figcaption>
					</figure>
				</div>
			</div>
		</section>

		<section aria-labelledby="workflows" class="dark bg-muted px-4 py-20 text-default sm:px-6 lg:py-28 border-y border-default">
			<div class="mx-auto max-w-(--site-wide)">
				<SectionLabel index="02">
					Workflows
				</SectionLabel>
				<div class="mt-5 grid gap-6 lg:grid-cols-12 lg:gap-10">
					<h2 id="workflows" class="text-4xl leading-[1.02] font-semibold tracking-[-0.035em] text-balance text-highlighted sm:text-5xl lg:col-span-7 lg:text-[4rem]">
						Files arrive. Workflows take it from there.
					</h2>
					<p class="text-lg leading-relaxed text-toned lg:col-span-4 lg:col-start-9 lg:self-end">
						Build workflows from steps on a canvas. They run when a file is uploaded, when a tag or field changes, or when you start them.
					</p>
				</div>

				<ShotFrame class="mt-10 border-(--ui-border-accented) lg:mt-14">
					<ProductShot name="editor" theme="dark" alt="The workflow editor showing Organize screenshots: File uploaded, then a Condition on the file name. True goes to Rename and Move to folder, false goes to Add tags." :width="1440" :height="560" sizes="(min-width: 85rem) 85rem, 100vw" />
				</ShotFrame>

				<div class="mt-20 lg:mt-24">
					<div class="mb-8 grid gap-3 lg:grid-cols-12 lg:gap-8">
						<h3 class="text-2xl font-semibold tracking-tight text-highlighted sm:text-3xl lg:col-span-3">
							Pick a job.
						</h3>
						<p class="text-toned lg:col-span-6 lg:pt-1.5">
							Each example uses Avenvail's own steps, as you would build it from a guide.
						</p>
					</div>
					<WorkflowExplainer />
				</div>

				<div class="mt-20 grid gap-10 lg:mt-24 lg:grid-cols-12 lg:gap-8">
					<div class="lg:col-span-4">
						<h3 class="text-2xl font-semibold tracking-tight text-highlighted sm:text-3xl">
							Know what happened.
						</h3>
						<dl class="mt-6 space-y-5">
							<div v-for="fact in runFacts" :key="fact.title">
								<dt class="font-medium text-highlighted">
									{{ fact.title }}
								</dt>
								<dd class="mt-1 text-sm leading-relaxed text-muted">
									{{ fact.text }}
								</dd>
							</div>
						</dl>
						<p class="mt-8 border-t border-default pt-6 text-sm leading-relaxed text-muted">
							AI steps are optional. Classify, extract, describe and tag with a provider you choose, including local models, or never connect one.
							<a :href="`${links.docs}/ai`" class="font-medium text-primary hover:underline">About AI steps</a>
						</p>
					</div>
					<ShotFrame class="self-start border-(--ui-border-accented) lg:col-span-8">
						<ProductShot name="run" theme="dark" alt="A finished run of Back up photos: Trigger, Load content, Compress image, Strip metadata and Copy to WebDAV all succeeded, with timings, and the last step's settings and outputs show the copy saved to Photos/2026 on the Home NAS." :width="960" :height="858" sizes="(min-width: 85rem) 56rem, 100vw" />
					</ShotFrame>
				</div>
			</div>
		</section>

		<section aria-labelledby="sharing" class="px-4 pt-20 pb-16 sm:px-6 lg:pt-28 lg:pb-20">
			<div class="mx-auto grid max-w-(--site-width) gap-12 lg:grid-cols-12 lg:items-center">
				<div class="lg:col-span-5">
					<SectionLabel index="03">
						Sharing
					</SectionLabel>
					<h2 id="sharing" class="mt-5 text-3xl font-semibold tracking-tight text-highlighted sm:text-[2.75rem] sm:leading-[1.08]">
						Share a link, not an account.
					</h2>
					<p class="mt-5 text-lg leading-relaxed text-toned">
						Every file can have unlisted links that open a clean preview page. Give a link an expiry date, or revoke it when you're done.
					</p>
					<p class="mt-4 text-lg leading-relaxed text-toned">
						Capture with ShareX on Windows, upload from the browser on any device, or use the API with scoped tokens. Large uploads pick up where they left off.
					</p>
				</div>
				<div class="flex items-end gap-4 lg:col-span-7">
					<ShotFrame class="min-w-0 flex-1">
						<ProductShot name="share-page" alt="A public share page showing a poster image with its name, size and a Download button." :width="1440" :height="900" sizes="(min-width: 75rem) 34rem, 100vw" />
					</ShotFrame>
					<ShotFrame class="hidden w-36 shrink-0 sm:block lg:w-40">
						<ProductShot name="mobile-library" alt="The Design inspiration folder on a phone." :width="390" :height="844" sizes="10rem" />
					</ShotFrame>
				</div>
			</div>
		</section>

		<section aria-labelledby="integrations" class="px-4 pt-16 pb-16 sm:px-6 lg:pt-24 lg:pb-20">
			<div class="mx-auto max-w-(--site-width)">
				<div class="grid gap-4 lg:grid-cols-12 lg:items-end lg:gap-10">
					<div class="lg:col-span-7">
						<SectionLabel index="04">
							Integrations
						</SectionLabel>
						<h2 id="integrations" class="mt-5 text-3xl font-semibold tracking-tight text-highlighted sm:text-[2.75rem] sm:leading-[1.08]">
							Works with what you already run.
						</h2>
					</div>
					<p class="text-toned lg:col-span-4 lg:col-start-9">
						Connections keep each service's address and secrets in one place, encrypted. <a :href="`${links.docs}/connections`" class="font-medium text-primary hover:underline">See every connection</a>
					</p>
				</div>
				<dl class="mt-10 border-b border-default">
					<div v-for="group in integrations" :key="group.title" class="grid gap-3 border-t border-default py-5 sm:grid-cols-[11rem_1fr] sm:gap-8 lg:grid-cols-[14rem_1fr]">
						<dt class="text-sm text-muted sm:pt-1">
							{{ group.title }}
						</dt>
						<dd>
							<ul class="flex flex-wrap items-center gap-x-6 gap-y-2.5">
								<li v-for="item in group.items" :key="item.name" class="inline-flex items-center gap-2 text-lg font-medium tracking-tight text-highlighted">
									<UIcon v-if="item.icon" :name="item.icon" class="size-[1.125rem] text-toned" />{{ item.name }}
								</li>
							</ul>
						</dd>
					</div>
				</dl>
			</div>
		</section>

		<section id="install" aria-labelledby="install-heading" class="scroll-mt-16 border-t border-default bg-muted px-4 py-20 sm:px-6 lg:py-24">
			<div class="mx-auto grid max-w-(--site-width) gap-12 lg:grid-cols-12 lg:gap-10">
				<div class="lg:col-span-5">
					<SectionLabel index="05">
						Self-hosting
					</SectionLabel>
					<h2 id="install-heading" class="mt-5 text-4xl font-semibold tracking-[-0.035em] text-highlighted sm:text-5xl">
						Install Avenvail
					</h2>
					<p class="mt-5 text-lg leading-relaxed text-toned">
						One container and one data volume, on any server with Docker Engine and Docker Compose. Put it behind a reverse proxy with HTTPS for anything beyond trying it out.
					</p>
					<div class="mt-8 flex flex-wrap items-center gap-3">
						<UButton :href="links.install" label="Read the installation guide" trailing-icon="i-lucide-arrow-right" size="xl" />
						<UButton :href="links.releases" label="Releases" color="neutral" variant="ghost" size="xl" />
					</div>
				</div>
				<div class="min-w-0 lg:col-span-6 lg:col-start-7">
					<CodeBlock filename="compose.yaml" :code="compose" />
					<p class="mt-4 text-sm leading-relaxed text-muted">
						Set <code class="font-mono text-[0.8125rem] text-highlighted">Avenvail__BaseUrl</code> in a <code class="font-mono text-[0.8125rem] text-highlighted">.env</code> file next to it, start it, and create the first administrator with the setup secret the guide shows you how to read.
					</p>
					<p class="mt-6 border-t border-default pt-6 text-sm text-muted">
						Avenvail is in active development, and minor versions can change things.
						Read the <a :href="links.releases" class="underline underline-offset-4 hover:text-highlighted">release notes</a> and <a :href="links.upgrades" class="underline underline-offset-4 hover:text-highlighted">upgrade guide</a> before you update.
					</p>
				</div>
				<dl class="grid gap-x-10 gap-y-6 sm:grid-cols-2 lg:col-span-12 lg:grid-cols-3">
					<div v-for="row in spec" :key="row.label" class="border-t border-(--ui-border-accented) pt-4">
						<dt class="text-sm text-muted">
							{{ row.label }}
						</dt>
						<dd class="mt-1 text-highlighted">
							{{ row.value }}
						</dd>
					</div>
				</dl>
			</div>
		</section>
	</main>
</template>

<script setup lang="ts">
const { links, imageTag } = useAppConfig()

const anatomy = [
	{ label: 'Navigation', text: 'Files, shared links, automations' },
	{ label: 'Folders', text: 'Nested, drag to move' },
	{ label: 'Library', text: 'Grid or list, search and filters' },
	{ label: 'Inspector', text: 'Details, tags, fields and links' },
]

const library = [
	{ title: 'Folders and tags', text: 'Nest folders, tag files, and select many to move or tag at once.' },
	{ title: 'Your own fields', text: 'Text, numbers, dates, choices, lists, links and yes or no, all searchable.' },
	{ title: 'Attachments', text: 'Keep notes and extracted text with a file, such as OCR results.' },
	{ title: 'Trash', text: 'Deleted files wait 30 days in Trash before they are gone for good.' },
]

const runFacts = [
	{ title: 'Test before you publish', text: 'Run a draft against a real file and see each step\'s output.' },
	{ title: 'Every run is recorded', text: 'Status, timings, settings and outputs for each step.' },
	{ title: 'Check uploads before they land', text: 'Intake workflows run before a file is saved. Files that fail wait in Quarantine.' },
]

const integrations = [
	{ title: 'Capture', items: [
		{ name: 'ShareX', icon: 'i-simple-icons-sharex' },
		{ name: 'Any browser' },
		{ name: 'HTTP API with scoped tokens' },
	] },
	{ title: 'Send files on', items: [
		{ name: 'Immich', icon: 'i-simple-icons-immich' },
		{ name: 'Paperless-ngx', icon: 'i-simple-icons-paperlessngx' },
		{ name: 'Nextcloud', icon: 'i-simple-icons-nextcloud' },
		{ name: 'Synology' },
		{ name: 'WebDAV' },
		{ name: 'Discord', icon: 'i-simple-icons-discord' },
		{ name: 'Webhooks' },
	] },
	{ title: 'AI, when you want it', items: [
		{ name: 'Ollama', icon: 'i-simple-icons-ollama' },
		{ name: 'LM Studio' },
		{ name: 'OpenAI', icon: 'i-simple-icons-openai' },
		{ name: 'Anthropic', icon: 'i-simple-icons-anthropic' },
		{ name: 'Google Gemini' },
		{ name: 'OpenRouter' },
		{ name: 'Cloudflare Workers AI' },
	] },
	{ title: 'Text recognition', items: [
		{ name: 'Avenvail OCR, on your server' },
	] },
	{ title: 'Storage', items: [
		{ name: 'Local disk' },
		{ name: 'Cloudflare R2', icon: 'i-simple-icons-cloudflare' },
		{ name: 'Amazon S3' },
		{ name: 'DigitalOcean Spaces' },
		{ name: 'Any S3-compatible bucket' },
	] },
	{ title: 'Sign-in', items: [
		{ name: 'OpenID Connect', icon: 'i-simple-icons-openid' },
		{ name: 'Pocket ID' },
		{ name: 'Authentik' },
		{ name: 'Keycloak' },
		{ name: 'Passkeys' },
		{ name: 'Two-factor codes' },
	] },
	{ title: 'Move in from', items: [
		{ name: 'Zipline' },
		{ name: 'XBackBone' },
		{ name: 'A folder of files' },
	] },
]

const spec = [
	{ label: 'Runs as', value: 'One Docker container, amd64 or arm64' },
	{ label: 'Database', value: 'SQLite in the data volume. No separate database, cache or queue.' },
	{ label: 'File storage', value: 'Local disk or an S3-compatible bucket' },
	{ label: 'Backups', value: 'Built-in backup and restore commands' },
	{ label: 'Accounts', value: 'Multiple users with admin and member roles' },
	{ label: 'API', value: 'Documented REST API with an OpenAPI spec' },
]

const compose = `services:
  avenvail:
    image: ghcr.io/avenvail/avenvail:${imageTag}
    restart: unless-stopped
    ports:
      - "8080:8080"
    volumes:
      - avenvail-data:/data
    env_file: .env

volumes:
  avenvail-data:`
</script>
