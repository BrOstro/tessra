#!/usr/bin/env node
// Seeds a throwaway Avenvail instance with demo data, runs real workflows and saves the website screenshots.
// Usage: pnpm screenshots [--keep]   (--keep leaves the containers running)
// Optional live AI run: set SHOTS_AI_CONNECTION to a connection create request as JSON.
import { execFileSync } from 'node:child_process'
import { createHash } from 'node:crypto'
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'
import { chromium } from 'playwright'
import sharp from 'sharp'
import { samples } from '../screenshots/samples.mjs'

const root = join(dirname(fileURLToPath(import.meta.url)), '..')
const shotsDir = join(root, 'screenshots')
const cacheDir = join(shotsDir, '.cache')
const outDir = join(root, 'public', 'screenshots')
const local = 'http://localhost:8090'
const base = 'http://files.home.arpa'
const launch = { args: ['--host-resolver-rules=MAP files.home.arpa:80 127.0.0.1:8090'] }
const user = { userName: 'maya', password: 'website screenshots password' }
const keep = process.argv.includes('--keep')
const ai = process.env.SHOTS_AI_CONNECTION ? JSON.parse(process.env.SHOTS_AI_CONNECTION) : null
const photos = JSON.parse(readFileSync(join(shotsDir, 'photos.json'), 'utf8'))

function compose(...args) {
	execFileSync('docker', ['compose', '-f', join(shotsDir, 'compose.yaml'), ...args], { stdio: 'inherit' })
}

async function waitFor(check, what, timeoutMs = 120_000) {
	const end = Date.now() + timeoutMs
	while (Date.now() < end) {
		if (await check().catch(() => false)) return
		await new Promise(r => setTimeout(r, 1000))
	}
	throw new Error(`Timed out waiting for ${what}`)
}

async function photo(entry) {
	const path = join(cacheDir, 'photos', entry.file)
	if (!existsSync(path)) {
		mkdirSync(dirname(path), { recursive: true })
		const res = await fetch(entry.download, { headers: { 'User-Agent': 'AvenvailWebsiteScreenshots/1.0 (https://github.com/avenvail/avenvail)' } })
		if (!res.ok) throw new Error(`${entry.file}: ${res.status} from ${entry.download}`)
		writeFileSync(path, Buffer.from(await res.arrayBuffer()))
	}
	const buffer = readFileSync(path)
	const hash = createHash('sha256').update(buffer).digest('hex')
	if (hash !== entry.sha256) throw new Error(`${entry.file}: checksum ${hash} does not match photos.json`)
	return buffer
}

async function render(browser, sample) {
	const page = await browser.newPage({ viewport: { width: sample.size?.[0] ?? 900, height: sample.size?.[1] ?? 1200 } })
	await page.setContent(sample.html ?? sample.pdf)
	const buffer = sample.pdf ? await page.pdf({ format: 'A4' }) : await page.screenshot({ type: 'png' })
	await page.close()
	return buffer
}

function api(request) {
	const headers = { 'Origin': base, 'X-Avenvail-Request': '1' }
	const call = async (method, path, data, options = {}) => {
		const res = await request.fetch(local + path, { method, headers, data, ...options })
		if (!res.ok()) throw new Error(`${method} ${path}: ${res.status()} ${await res.text()}`)
		return res.status() === 204 ? null : res.json()
	}
	return {
		get: path => call('GET', path),
		post: (path, data) => call('POST', path, data),
		put: (path, data) => call('PUT', path, data),
		upload: (folderId, name, mimeType, buffer) => call('POST', `/api/v1/uploads${folderId ? `?folderId=${folderId}` : ''}`, undefined, { multipart: { file: { name, mimeType, buffer } } }),
	}
}

const ref = path => ({ ref: path })

async function seed(browser, request) {
	const a = api(request)
	await a.post('/api/v1/setup', { bootstrapSecret: 'website-screenshots-bootstrap-secret', ...user })
	await a.post('/api/v1/auth/login', user)

	const folders = {}
	for (const name of ['Photos', 'Screenshots', 'Receipts', 'Design inspiration', 'Documents']) {
		folders[name] = (await a.post('/api/v1/folders', { name })).id
	}
	const fields = {}
	for (const [key, label, type] of [['merchant', 'Merchant', 'text'], ['receipt-date', 'Receipt date', 'date'], ['total', 'Total', 'number']]) {
		fields[key] = (await a.post('/api/v1/fields', { key, label, type, searchable: true })).id
	}

	const ocr = await a.post('/api/v1/connections', { typeId: 'avenvail.ocr.worker', presetId: 'avenvail-ocr', name: 'Avenvail OCR', settings: { url: 'http://avenvail-ocr:8080', apiKey: 'website-screenshots-ocr-token' } })
	const nas = await a.post('/api/v1/connections', { typeId: 'avenvail.webdav.server', name: 'Home NAS', settings: { url: 'http://webdav:8080/', username: 'photos', password: 'website-screenshots' } })

	const workflows = {}
	async function publish(name, definition) {
		const created = await a.post('/api/v1/workflows', { name, definition })
		await a.post(`/api/v1/workflows/${created.id}/publish`)
		await a.post(`/api/v1/workflows/${created.id}/enable`)
		workflows[name] = created.id
	}

	await publish('Organize screenshots', {
		schemaVersion: 1,
		kind: 'library',
		trigger: { type: 'avenvail.core.file-uploaded@1', settings: { mimeTypes: ['image/png'] } },
		steps: [
			{ id: 'is-screenshot', type: 'avenvail.core.condition@1', settings: { match: 'all', rules: [{ value: ref('trigger.file.name'), operator: 'starts-with', operand: 'Screenshot' }] } },
			{ id: 'rename', type: 'avenvail.core.rename@1', settings: { name: 'screenshot {{ trigger.file.createdAt | date: \'yyyy-MM-dd HHmmss\' }}', keepExtension: true } },
			{ id: 'move', type: 'avenvail.core.move-to-folder@1', settings: { folder: { id: folders.Screenshots }, createPath: '{{ trigger.file.createdAt | date: \'yyyy-MM\' }}' } },
			{ id: 'tag', type: 'avenvail.core.add-tags@1', settings: { names: ['screenshot'] } },
			{ id: 'other', type: 'avenvail.core.add-tags@1', settings: { names: ['to sort'] } },
		],
		edges: [
			{ from: 'trigger', to: 'is-screenshot' },
			{ from: 'is-screenshot', port: 'true', to: 'rename' },
			{ from: 'is-screenshot', port: 'false', to: 'other' },
			{ from: 'rename', to: 'move' },
			{ from: 'move', to: 'tag' },
		],
	})

	await publish('Back up photos', {
		schemaVersion: 1,
		kind: 'library',
		trigger: { type: 'avenvail.core.file-uploaded@1', settings: { mimeTypes: ['image/jpeg'], folder: { id: folders.Photos } } },
		steps: [
			{ id: 'load', type: 'avenvail.core.load-content@1', settings: {} },
			{ id: 'compress', type: 'avenvail.images.compress@1', settings: { content: ref('steps.load.content'), quality: 82 } },
			{ id: 'strip', type: 'avenvail.images.strip-metadata@1', settings: { content: ref('steps.compress.content') } },
			{ id: 'copy', type: 'avenvail.webdav.copy@1', settings: { connection: { id: nas.id }, content: ref('steps.strip.content'), folder: 'Photos/{{ trigger.file.createdAt | date: \'yyyy\' }}' } },
		],
		edges: [
			{ from: 'trigger', to: 'load' },
			{ from: 'load', to: 'compress' },
			{ from: 'compress', to: 'strip' },
			{ from: 'strip', to: 'copy' },
		],
	})

	const searchable = await a.post('/api/v1/workflows/import', { templateId: 'avenvail.ocr.searchable-images', resources: { ocr: { id: ocr.id } } })
	await a.post(`/api/v1/workflows/${searchable.id}/publish`)
	await a.post(`/api/v1/workflows/${searchable.id}/enable`)
	workflows['Make images searchable'] = searchable.id

	if (ai) {
		const connection = await a.post('/api/v1/connections', ai)
		const receipts = await a.post('/api/v1/workflows/import', {
			templateId: 'avenvail.ai.receipts',
			resources: { ai: { id: connection.id }, merchant: { id: fields.merchant }, date: { id: fields['receipt-date'] }, total: { id: fields.total }, receipts: { id: folders.Receipts } },
		})
		await a.post(`/api/v1/workflows/${receipts.id}/publish`)
		await a.post(`/api/v1/workflows/${receipts.id}/enable`)
		workflows['Extract receipt details'] = receipts.id
	}

	const files = {}
	const tagged = async (file, tags) => {
		for (const name of tags) await a.post(`/api/v1/files/${file.id}/tags`, { name })
	}
	for (const entry of photos) {
		const file = await a.upload(folders.Photos, entry.name, 'image/jpeg', await photo(entry))
		await tagged(file, entry.tags)
		files[entry.name] = file
	}
	for (const sample of samples) {
		const buffer = await render(browser, sample)
		const isReceipt = !!sample.fields
		const folder = sample.folder && !(isReceipt && ai) ? folders[sample.folder] : null
		const file = await a.upload(folder, sample.name, sample.pdf ? 'application/pdf' : 'image/png', buffer)
		await tagged(file, sample.tags)
		if (isReceipt && !ai) {
			for (const [key, value] of Object.entries(sample.fields)) await a.put(`/api/v1/files/${file.id}/fields/${fields[key]}`, { value })
		}
		files[sample.name] = file
	}

	await waitFor(async () => {
		for (const id of Object.values(workflows)) {
			const { items } = await a.get(`/api/v1/workflows/${id}/runs`)
			if (items.some(run => !run.completedAt)) return false
		}
		return true
	}, 'workflow runs', 300_000)

	const shares = []
	for (const name of ['Chateau Frontenac at dusk.jpg', 'poster-night-market.png', 'Garden plan 2027.pdf']) {
		if (!files[name]) continue
		const expiresAt = name.endsWith('.pdf') ? new Date(Date.now() + 14 * 86_400_000).toISOString() : null
		shares.push({ name, ...(await a.post(`/api/v1/files/${files[name].id}/shares`, { expiresAt })) })
	}
	const backupRun = (await a.get(`/api/v1/workflows/${workflows['Back up photos']}/runs`)).items[0].id
	return { folders, files, workflows, shares, backupRun }
}

async function save(name, theme, png) {
	mkdirSync(outDir, { recursive: true })
	const image = sharp(png)
	const { width } = await image.metadata()
	for (const [suffix, scale] of [['', 1], ['@2x', 2]]) {
		const resized = sharp(png).resize({ width: Math.round(width * scale / 2) })
		await resized.clone().avif({ quality: 60, effort: 6 }).toFile(join(outDir, `${name}-${theme}${suffix}.avif`))
		await resized.clone().webp({ quality: 82 }).toFile(join(outDir, `${name}-${theme}${suffix}.webp`))
	}
}

async function signIn(page) {
	await page.goto('/login')
	await page.evaluate(async (body) => {
		await fetch('/api/v1/auth/login', { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Avenvail-Request': '1' }, body })
	}, JSON.stringify(user))
}

async function shoot(browser, data, theme) {
	const desktop = await browser.newContext({ baseURL: base, viewport: { width: 1440, height: 900 }, deviceScaleFactor: 2, colorScheme: theme })
	await desktop.addInitScript(mode => localStorage.setItem('nuxt-color-mode', mode), theme)
	const page = await desktop.newPage()
	await signIn(page)
	const settle = async () => {
		await page.waitForLoadState('networkidle')
		await page.evaluate(() => document.fonts.ready)
		await page.waitForTimeout(400)
	}
	const photoId = data.files['Chateau Frontenac at dusk.jpg']?.id ?? Object.values(data.files)[0].id
	const receipt = data.files['receipt-greenway-hardware.png']

	await page.goto(`/?folder=${data.folders.Photos}&file=${photoId}`)
	await settle()
	const library = await page.screenshot()
	await save('library', theme, library)
	if (theme === 'dark') await sharp(library).resize({ width: 1200 }).extract({ left: 0, top: 0, width: 1200, height: 630 }).png().toFile(join(root, 'public', 'og.png'))

	await page.goto(`/?folder=${data.folders.Receipts}&file=${receipt.id}`)
	await settle()
	await page.setViewportSize({ width: 1440, height: 1180 })
	await settle()
	await save('inspector', theme, await page.locator('[id*="file-inspector"]').first().screenshot())
	await page.setViewportSize({ width: 1440, height: 900 })

	const results = { x: 464, y: 56, width: 976, height: 440 }
	await page.goto(`/?q=${encodeURIComponent('tag:receipts total>25')}`)
	await settle()
	await save('search', theme, await page.screenshot({ clip: results }))

	await page.goto(`/?q=${encodeURIComponent('plum jam')}`)
	await settle()
	await save('search-ocr', theme, await page.screenshot({ clip: results }))

	await page.goto(`/automations/${data.workflows['Organize screenshots']}`)
	await settle()
	await page.getByRole('button', { name: /collapse sidebar/i }).first().click()
	await page.waitForTimeout(400)
	await page.getByRole('button', { name: 'Fit to screen' }).click()
	await settle()
	await save('editor', theme, await page.screenshot())

	await page.goto(`/automations/runs/${data.backupRun}`)
	await settle()
	await save('run', theme, await page.screenshot())

	await page.goto('/shares')
	await settle()
	await save('shares', theme, await page.screenshot())

	const share = data.shares.find(s => s.name.endsWith('.png')) ?? data.shares[0]
	await page.goto(share.url)
	await settle()
	await save('share-page', theme, await page.screenshot())

	const mobile = await browser.newContext({ baseURL: base, viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, colorScheme: theme, isMobile: true, hasTouch: true })
	await mobile.addInitScript(mode => localStorage.setItem('nuxt-color-mode', mode), theme)
	const phone = await mobile.newPage()
	await signIn(phone)
	await phone.goto(`/?folder=${data.folders['Design inspiration']}`)
	await phone.waitForLoadState('networkidle')
	await phone.waitForTimeout(400)
	await save('mobile-library', theme, await phone.screenshot())

	await mobile.close()
	await desktop.close()
}

if (!process.argv.includes('--no-compose')) {
	compose('down', '--volumes', '--remove-orphans')
	compose('up', '--detach', '--wait')
}
try {
	await waitFor(async () => (await fetch(`${local}/health/ready`)).ok, 'Avenvail')
	const browser = await chromium.launch(launch)
	const context = await browser.newContext()
	const data = await seed(browser, context.request)
	for (const theme of ['light', 'dark']) await shoot(browser, data, theme)
	await browser.close()
	console.log(`Screenshots written to ${outDir}`)
}
finally {
	if (!keep) compose('down', '--volumes', '--remove-orphans')
}
