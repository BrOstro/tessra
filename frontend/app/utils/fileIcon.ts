export function fileIcon(mimeType: string) {
  if (mimeType.startsWith('image/')) return 'i-lucide-file-image'
  if (mimeType.startsWith('video/')) return 'i-lucide-file-video'
  if (mimeType.startsWith('audio/')) return 'i-lucide-file-audio'
  if (mimeType.startsWith('text/') || mimeType === 'application/pdf') return 'i-lucide-file-text'
  return 'i-lucide-file'
}
