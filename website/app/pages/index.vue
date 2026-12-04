<template>
	<main id="content">
		<section class="px-4 pt-16 sm:px-6 sm:pt-24 lg:pt-28">
			<div class="mx-auto max-w-(--site-width)">
				<h1 class="max-w-[13ch] text-[2.75rem] leading-[1.02] font-semibold tracking-[-0.035em] text-highlighted sm:text-6xl lg:text-[4.5rem]">
					A place for everything you keep.
				</h1>
				<p class="mt-6 max-w-[34rem] text-lg leading-relaxed text-toned sm:text-xl">
					Capture, organize, share and automate your files with a self-hosted library that belongs to you.
				</p>
				<div class="mt-8 flex flex-wrap items-center gap-3">
					<UButton href="#install" label="Install Avenvail" size="lg" />
					<UButton :href="links.github" label="View on GitHub" icon="i-simple-icons-github" color="neutral" variant="outline" size="lg" />
				</div>
				<p class="mt-6 text-sm text-muted">
					Free and open source under the MIT license. Runs on your server with Docker.
				</p>
			</div>

			<div class="mx-auto mt-14 max-w-(--site-wide) sm:mt-20">
				<ShotFrame class="shadow-[0_24px_60px_-30px_rgb(0_0_0/0.35)] dark:shadow-none">
					<ProductShot name="library" alt="The Avenvail file library: a folder tree, a grid of photos and an inspector showing a photo's details, tags and share link." :width="1440" :height="900" sizes="(min-width: 85rem) 85rem, 100vw" eager />
				</ShotFrame>
				<div class="mt-3 hidden grid-cols-[15.6fr_16.7fr_42.7fr_25fr] text-xs text-muted lg:grid" aria-hidden="true">
					<div v-for="part in anatomy" :key="part.label" class="border-t border-(--ui-border-accented) pt-2 pe-4">
						<span class="font-medium text-toned">{{ part.label }}</span> {{ part.text }}
					</div>
				</div>
			</div>
		</section>

		<section aria-labelledby="library" class="px-4 py-24 sm:px-6 lg:py-32">
			<div class="mx-auto grid max-w-(--site-width) gap-12 lg:grid-cols-12 lg:gap-10">
				<div class="lg:col-span-7">
					<SectionLabel index="01">
						Library
					</SectionLabel>
					<h2 id="library" class="mt-4 max-w-[18ch] text-3xl font-semibold tracking-tight text-highlighted sm:text-4xl">
						Organized the way you think about it.
					</h2>
					<p class="mt-5 max-w-[36rem] text-lg leading-relaxed text-toned">
						Folders for where things belong, tags for what they are, and your own typed fields for the details that matter: a merchant, a due date, a rating.
					</p>
					<dl class="mt-10 grid gap-x-10 gap-y-6 sm:grid-cols-2">
						<div v-for="item in library" :key="item.title">
							<dt class="font-medium text-highlighted">
								{{ item.title }}
							</dt>
							<dd class="mt-1 text-sm leading-relaxed text-muted">
								{{ item.text }}
							</dd>
						</div>
					</dl>

					<div class="mt-14">
						<p class="text-sm text-muted">
							Search understands words, tags, folders, types and fields.
						</p>
						<p class="mt-3 inline-flex items-center gap-2 rounded-md border border-default bg-muted px-3 py-2 font-mono text-sm text-highlighted">
							<UIcon name="i-lucide-search" class="size-4 text-muted" />tag:receipts total&gt;25
						</p>
						<ShotFrame class="mt-4">
							<ProductShot name="search" alt="Search results for tag:receipts total>25, with the query turned into two filter chips and two matching receipts." :width="976" :height="440" sizes="(min-width: 64rem) 42rem, 100vw" />
						</ShotFrame>
					</div>
				</div>
				<div class="lg:col-span-4 lg:col-start-9 lg:pt-40">
					<ShotFrame class="mx-auto max-w-[22.5rem]">
						<ProductShot name="inspector" alt="The inspector for a receipt image, with its tags and the Merchant, Receipt date and Total fields." :width="360" :height="900" sizes="22.5rem" />
					</ShotFrame>
					<p class="mx-auto mt-3 max-w-[22.5rem] text-sm text-muted">
						The inspector keeps everything about a file in one place: details, tags, fields, attachments and share links.
					</p>
				</div>
			</div>
		</section>

		<section aria-labelledby="workflows" class="border-y border-default bg-muted px-4 py-24 sm:px-6 lg:py-36">
			<div class="mx-auto max-w-(--site-width)">
				<SectionLabel index="02">
					Workflows
				</SectionLabel>
				<div class="mt-4 grid gap-8 lg:grid-cols-12">
					<h2 id="workflows" class="text-4xl font-semibold tracking-tight text-highlighted sm:text-5xl lg:col-span-7">
						Files arrive. Workflows take it from there.
					</h2>
					<p class="text-lg leading-relaxed text-toned lg:col-span-5 lg:pt-2">
						Build workflows from steps on a canvas: check a condition, rename, move, tag, compress, read text, send it somewhere. They run when a file is uploaded, when a tag or field changes, or when you start them.
					</p>
				</div>
			</div>

			<div class="mx-auto mt-14 max-w-(--site-wide)">
				<ShotFrame class="bg-default">
					<ProductShot name="editor" alt="The workflow editor with Organize screenshots on the canvas: File uploaded, Condition, Rename, Move to folder and Add tags, and the Move to folder step's settings open." :width="1440" :height="900" sizes="(min-width: 85rem) 85rem, 100vw" />
				</ShotFrame>
			</div>

			<div class="mx-auto mt-24 max-w-(--site-width)">
				<div class="mb-8 flex flex-col gap-2 sm:flex-row sm:items-end sm:justify-between">
					<h3 class="text-2xl font-semibold tracking-tight text-highlighted">
						What a workflow does
					</h3>
					<p class="text-sm text-muted sm:max-w-sm sm:text-right">
						An illustration built from real steps. Pick an example to see the file, the steps and the result.
					</p>
				</div>
				<WorkflowExplainer />
			</div>

			<div class="mx-auto mt-24 grid max-w-(--site-width) gap-12 lg:grid-cols-12 lg:items-start">
				<div class="lg:col-span-4">
					<h3 class="text-2xl font-semibold tracking-tight text-highlighted">
						Know what happened.
					</h3>
					<ul class="mt-6 space-y-5">
						<li v-for="fact in runFacts" :key="fact.title" class="border-s-2 border-(--ui-border-accented) ps-4">
							<p class="font-medium text-highlighted">
								{{ fact.title }}
							</p>
							<p class="mt-1 text-sm leading-relaxed text-muted">
								{{ fact.text }}
							</p>
						</li>
					</ul>
					<p class="mt-8 text-sm text-muted">
						AI steps are optional. Classify, extract, describe and tag with a provider you choose, including local models, or never connect one.
						<a :href="`${links.docs}/ai`" class="font-medium text-primary hover:underline">About AI steps</a>
					</p>
				</div>
				<div class="lg:col-span-8">
					<ShotFrame class="bg-default">
						<ProductShot name="run" alt="A finished run of Back up photos: every step succeeded, from File uploaded through Compress image and Strip metadata to Copy to WebDAV, with timings." :width="1440" :height="900" sizes="(min-width: 75rem) 50rem, 100vw" />
					</ShotFrame>
				</div>
			</div>
		</section>

		<section aria-labelledby="sharing" class="px-4 py-24 sm:px-6 lg:py-32">
			<div class="mx-auto grid max-w-(--site-width) gap-12 lg:grid-cols-12 lg:items-center">
				<div class="relative lg:col-span-7">
					<ShotFrame>
						<ProductShot name="share-page" alt="A public share page showing a poster image with its name, size and a Download button." :width="1440" :height="900" sizes="(min-width: 75rem) 44rem, 100vw" />
					</ShotFrame>
					<ShotFrame class="absolute -bottom-10 -left-4 hidden w-40 shadow-[0_20px_40px_-20px_rgb(0_0_0/0.4)] sm:block lg:-left-10 lg:w-44">
						<ProductShot name="mobile-library" alt="The Design inspiration folder on a phone." :width="390" :height="844" sizes="11rem" />
					</ShotFrame>
				</div>
				<div class="lg:col-span-5">
					<SectionLabel index="03">
						Sharing
					</SectionLabel>
					<h2 id="sharing" class="mt-4 text-3xl font-semibold tracking-tight text-highlighted sm:text-4xl">
						Share a link, not an account.
					</h2>
					<p class="mt-5 text-lg leading-relaxed text-toned">
						Every file can have unlisted links that open a clean preview page. Give a link an expiry date, or revoke it when you're done.
					</p>
					<p class="mt-4 text-lg leading-relaxed text-toned">
						Capture with ShareX on Windows, upload from the browser on any device, or use the API with scoped tokens. Large uploads pick up where they left off.
					</p>
				</div>
			</div>

			<div class="mx-auto mt-24 max-w-(--site-width) lg:mt-32">
				<h3 class="text-2xl font-semibold tracking-tight text-highlighted">
					Works with what you already run.
				</h3>
				<dl class="mt-8 grid gap-px overflow-hidden rounded-lg border border-default bg-(--ui-border) sm:grid-cols-2 lg:grid-cols-3">
					<div v-for="group in integrations" :key="group.title" class="bg-default p-6">
						<dt class="flex items-center gap-2 font-medium text-highlighted">
							<UIcon :name="group.icon" class="size-4 text-muted" />{{ group.title }}
						</dt>
						<dd class="mt-2 text-sm leading-relaxed text-muted">
							{{ group.text }}
						</dd>
					</div>
				</dl>
				<p class="mt-4 text-sm text-muted">
					<a :href="`${links.docs}/connections`" class="font-medium text-primary hover:underline">See every connection</a> in the documentation.
				</p>
			</div>
		</section>

		<section aria-labelledby="self-hosting" class="border-t border-default px-4 py-24 sm:px-6 lg:py-28">
			<div class="mx-auto grid max-w-(--site-width) gap-12 lg:grid-cols-12">
				<div class="lg:col-span-5">
					<SectionLabel index="04">
						Self-hosting
					</SectionLabel>
					<h2 id="self-hosting" class="mt-4 text-3xl font-semibold tracking-tight text-highlighted sm:text-4xl">
						Your server, your storage, your files.
					</h2>
					<p class="mt-5 text-lg leading-relaxed text-toned">
						Avenvail is one container with one data volume. Your files live on a disk or in a bucket you control, and nothing depends on a hosted service.
					</p>
				</div>
				<table class="w-full text-sm lg:col-span-7">
					<caption class="sr-only">
						What running Avenvail involves
					</caption>
					<tbody class="divide-y divide-(--ui-border)">
						<tr v-for="row in spec" :key="row.label" class="align-top">
							<th scope="row" class="w-2/5 py-3.5 pe-6 text-start font-normal text-muted">
								{{ row.label }}
							</th>
							<td class="py-3.5 text-highlighted">
								{{ row.value }}
							</td>
						</tr>
					</tbody>
				</table>
			</div>
		</section>

		<section id="install" aria-labelledby="install-heading" class="scroll-mt-16 bg-muted px-4 py-24 sm:px-6 lg:py-28">
			<div class="mx-auto grid max-w-(--site-width) gap-12 lg:grid-cols-12">
				<div class="lg:col-span-5">
					<h2 id="install-heading" class="text-3xl font-semibold tracking-tight text-highlighted sm:text-4xl">
						Install Avenvail
					</h2>
					<p class="mt-5 leading-relaxed text-toned">
						You need a Linux server or a computer with Docker Engine and Docker Compose. For anything beyond trying it out, put it behind a reverse proxy with HTTPS.
					</p>
					<ol class="mt-8 space-y-4 text-sm">
						<li v-for="(step, index) in installSteps" :key="step" class="flex gap-3">
							<span class="grid size-6 shrink-0 place-items-center rounded-full border border-(--ui-border-accented) font-mono text-xs text-muted">{{ index + 1 }}</span>
							<span class="pt-0.5 text-toned">{{ step }}</span>
						</li>
					</ol>
					<div class="mt-8 flex flex-wrap gap-3">
						<UButton :href="links.install" label="Read the installation guide" trailing-icon="i-lucide-arrow-right" />
					</div>
					<p class="mt-8 text-sm text-muted">
						Avenvail is in active development, and minor versions can change things.
						Read the <a :href="links.releases" class="underline underline-offset-4 hover:text-highlighted">release notes</a> and <a :href="links.upgrades" class="underline underline-offset-4 hover:text-highlighted">upgrade guide</a> before you update.
					</p>
				</div>
				<div class="min-w-0 lg:col-span-7">
					<CodeBlock filename="compose.yaml" :code="compose" />
					<CodeBlock filename="Terminal" :code="commands" class="mt-4" />
				</div>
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
	{ title: 'Capture', icon: 'i-lucide-upload', text: 'ShareX, the browser, and an HTTP API with scoped tokens.' },
	{ title: 'Send on', icon: 'i-lucide-send', text: 'Photo libraries, document archives, WebDAV servers, chat notifications and webhooks.' },
	{ title: 'Read and understand', icon: 'i-lucide-scan-text', text: 'OCR on your own server, and AI providers, hosted or local, when you want them.' },
	{ title: 'Sign in', icon: 'i-lucide-key-round', text: 'Single sign-on with OpenID Connect, passkeys and two-factor codes.' },
	{ title: 'Store', icon: 'i-lucide-hard-drive', text: 'A local disk, or any S3-compatible bucket.' },
	{ title: 'Move in', icon: 'i-lucide-import', text: 'Import from Zipline, XBackBone or a folder, keeping old links working.' },
]

const spec = [
	{ label: 'Runs as', value: 'One Docker container, amd64 or arm64' },
	{ label: 'Database', value: 'SQLite inside the data volume. No separate database, cache or queue.' },
	{ label: 'File storage', value: 'Local disk or an S3-compatible bucket' },
	{ label: 'Backups', value: 'Built-in backup and restore commands' },
	{ label: 'Accounts', value: 'Multiple users with admin and member roles' },
	{ label: 'API', value: 'Documented REST API with an OpenAPI spec' },
	{ label: 'License', value: 'MIT' },
]

const installSteps = [
	'Create a folder with this compose.yaml.',
	'Add a .env file with the address people will use to reach Avenvail.',
	'Start it, read the one-time setup secret, and create the administrator.',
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

const commands = `echo "Avenvail__BaseUrl=https://files.example.com" > .env
docker compose up -d
docker compose exec avenvail cat /data/bootstrap-secret`
</script>
