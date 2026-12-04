import { expect, test as base } from '@playwright/test'

export * from '@playwright/test'

/** Fails any test whose pages hit a Content-Security-Policy violation. */
export const test = base.extend<{ cspGuard: undefined }>({
	cspGuard: [async ({ context }, use) => {
		const violations: string[] = []
		context.on('console', (message) => {
			if (message.type() === 'error' && message.text().includes('Content Security Policy')) violations.push(message.text())
		})
		await use()
		expect(violations, 'Content-Security-Policy violations').toEqual([])
	}, { auto: true }],
})
