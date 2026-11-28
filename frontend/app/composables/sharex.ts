import type { CreatedToken, InstanceInfo } from './useApi'

export const tokenScopes: { value: string, label: string, description: string }[] = [
  { value: 'upload:create', label: 'Upload files', description: 'Needed by ShareX and any other uploader.' },
  { value: 'shares:create', label: 'Create share links', description: 'Uploads get a public link. Without it they stay private.' },
  { value: 'files:read', label: 'Read files', description: 'List and download your files through the API.' },
  { value: 'files:write', label: 'Change files', description: 'Reserved for file editing. No endpoint uses it yet.' },
]

export const shareXScopes = ['upload:create', 'shares:create']

export function sxcu(info: InstanceInfo, token: string) {
  return {
    Version: '18.0.1',
    Name: `Tessra (${new URL(info.baseUrl).host})`,
    DestinationType: 'ImageUploader, TextUploader, FileUploader',
    RequestMethod: 'POST',
    RequestURL: info.uploadUrl,
    Headers: { Authorization: `Bearer ${token}` },
    Body: 'MultipartFormData',
    FileFormName: 'file',
    URL: '{json:url}',
    ThumbnailURL: '{json:thumbnailUrl}',
    DeletionURL: '{json:deletionUrl}',
    ErrorMessage: '{json:detail}',
  }
}

export function downloadSxcu(info: InstanceInfo, created: CreatedToken) {
  const blob = new Blob([JSON.stringify(sxcu(info, created.token), null, 2)], { type: 'application/json' })
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = `tessra-${new URL(info.baseUrl).hostname}.sxcu`
  a.click()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}

export function curlExample(info: InstanceInfo, token: string) {
  return `curl -H "Authorization: Bearer ${token}" -F "file=@screenshot.png" ${info.uploadUrl}`
}
