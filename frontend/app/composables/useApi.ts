// Hand-written types until the generated OpenAPI client replaces them (A01/A09).
export interface Me {
  id: string
  name: string
}

export interface FileItem {
  id: string
  name: string
  mimeType: string
  size: number
  createdAt: string
  revision: number
  contentUrl: string
  shareUrl: string | null
}

export interface FilePage {
  items: FileItem[]
  nextCursor: string | null
}

export interface Share {
  id: string
  url: string
  rawUrl: string
  createdAt: string
  expiresAt: string | null
  revokedAt: string | null
  active: boolean
}

export interface SharedLink extends Share {
  file: { id: string, name: string, mimeType: string, size: number }
}

export interface SharedLinkPage {
  items: SharedLink[]
  nextCursor: string | null
}

export interface FileDetail {
  id: string
  name: string
  originalName: string
  mimeType: string
  size: number
  createdAt: string
  revision: number
  contentUrl: string
  shares: Share[]
}

export interface ApiToken {
  id: string
  name: string
  identifier: string
  scopes: string[]
  createdAt: string
  expiresAt: string | null
  linkExpiresInDays: number | null
  lastUsedAt: string | null
  revokedAt: string | null
}

export interface CreatedToken {
  id: string
  name: string
  identifier: string
  scopes: string[]
  createdAt: string
  expiresAt: string | null
  linkExpiresInDays: number | null
  token: string
}

export interface UploadResponse {
  id: string
  name: string
  mimeType: string
  size: number
  url: string
  shareUrl: string | null
  thumbnailUrl: string | null
  deletionUrl: string
}

export interface InstanceInfo {
  version: string
  baseUrl: string
  uploadUrl: string
  maxUploadBytes: number
  storage: {
    provider: string
    endpoint: string | null
    bucket: string | null
    prefix: string | null
    availableBytes: number | null
  }
}

export interface StorageTestResult {
  ok: boolean
  provider: string
  steps: { name: string, ok: boolean, elapsedMs: number, error: string | null }[]
}

export interface Problem {
  status: number
  code?: string
  detail?: string
  traceId?: string
}

/** Every unsafe request must carry this header (CSRF control, docs/adr/0003). */
export const csrfHeaders = { 'X-Tessra-Request': '1' } as const

export const api = $fetch.create({
  credentials: 'same-origin',
  headers: csrfHeaders,
  async onResponseError({ response }) {
    if (response.status === 401 && !['/login', '/setup'].includes(useRoute().path)) {
      useState<Me | null>('me').value = null
      await navigateTo('/login')
    }
  },
})

function i18n() {
  return useNuxtApp().$i18n
}

export function problemMessage(error: unknown): string {
  const data = (error as { data?: Problem })?.data
  return data?.detail ?? i18n().t('errors.generic')
}

/**
 * Multipart upload with progress. XHR is used because fetch() cannot report upload progress.
 * Returns an abort function alongside the result promise.
 */
export function uploadFile(file: File, onProgress: (fraction: number) => void) {
  const xhr = new XMLHttpRequest()
  const result = new Promise<UploadResponse>((resolve, reject) => {
    xhr.open('POST', '/api/v1/uploads')
    for (const [name, value] of Object.entries(csrfHeaders)) xhr.setRequestHeader(name, value)
    xhr.upload.onprogress = (e) => {
      if (e.lengthComputable) onProgress(e.loaded / e.total)
    }
    xhr.onload = () => {
      if (xhr.status >= 200 && xhr.status < 300) return resolve(JSON.parse(xhr.responseText) as UploadResponse)
      let detail = i18n().t('errors.uploadFailed', { status: xhr.status })
      try {
        detail = (JSON.parse(xhr.responseText) as Problem).detail ?? detail
      }
      catch { /* non-JSON error body */ }
      reject(new Error(detail))
    }
    xhr.onerror = () => reject(new Error(i18n().t('errors.uploadNetwork')))
    xhr.onabort = () => reject(new DOMException(i18n().t('errors.uploadCanceled'), 'AbortError'))
    const body = new FormData()
    body.append('file', file)
    xhr.send(body)
  })
  return { result, abort: () => xhr.abort() }
}

/** The browser's regional variant when it matches the UI language (en-GB dates for en), else the UI language. */
export function formatLocale(): string {
  const language = i18n().locale.value
  const base = language.split('-')[0]
  return navigator.languages.find(l => l.split('-')[0] === base) ?? language
}

export function formatDate(iso: string | null): string {
  return iso ? new Date(iso).toLocaleString(formatLocale(), { dateStyle: 'medium', timeStyle: 'short' }) : i18n().t('common.never')
}

export function formatBytes(bytes: number): string {
  const units = ['bytes', 'KiB', 'MiB', 'GiB']
  let value = bytes
  let unit = 0
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024
    unit++
  }
  const digits = unit === 0 ? 0 : 1
  const formatted = new Intl.NumberFormat(formatLocale(), { minimumFractionDigits: digits, maximumFractionDigits: digits }).format(value)
  return i18n().t(`size.${units[unit]}`, { value: formatted })
}
