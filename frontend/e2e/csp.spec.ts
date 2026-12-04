// Uses the plain test: this spec triggers a violation on purpose.
import { expect, test } from '@playwright/test'

test('the dashboard runs under a hash-based Content-Security-Policy', async ({ page }) => {
	const response = await page.goto('/')
	const headers = response!.headers()
	expect(headers['content-security-policy']).toContain('frame-ancestors \'none\'')
	expect(headers['cross-origin-opener-policy']).toBe('same-origin')
	expect(headers['permissions-policy']).toContain('camera=()')

	const meta = await page.locator('meta[http-equiv="Content-Security-Policy"]').getAttribute('content')
	expect(meta).toContain('script-src \'self\' \'sha256-')
	expect(meta).toContain('connect-src \'self\'')
	expect(meta).not.toContain('\'unsafe-eval\'')
	await expect(page.getByRole('button', { name: 'Upload' })).toBeVisible()

	const violation = page.waitForEvent('console', m => m.type() === 'error' && m.text().includes('Content Security Policy'))
	await page.evaluate(() => {
		const script = document.createElement('script')
		script.textContent = 'window.__injected = true'
		document.body.append(script)
	})
	await violation
	expect(await page.evaluate(() => (window as { __injected?: boolean }).__injected)).toBeUndefined()
})
