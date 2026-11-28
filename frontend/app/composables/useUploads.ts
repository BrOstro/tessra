export type UploadStatus = 'queued' | 'uploading' | 'done' | 'failed' | 'canceled'

export interface UploadJob {
  id: number
  name: string
  size: number
  progress: number
  status: UploadStatus
  error: string | null
}

const concurrency = 2

export function useUploads(onUploaded: () => void) {
  const { t } = useI18n()
  const jobs = ref<UploadJob[]>([])
  const files = new Map<number, File>()
  const aborts = new Map<number, () => void>()
  let nextId = 0

  const active = computed(() => jobs.value.filter(j => j.status === 'queued' || j.status === 'uploading').length)

  function add(list: Iterable<File>) {
    for (const file of list) {
      const id = nextId++
      files.set(id, file)
      jobs.value.push({ id, name: file.name || t('files.pastedFile'), size: file.size, progress: 0, status: 'queued', error: null })
    }
    pump()
  }

  function pump() {
    let running = jobs.value.filter(j => j.status === 'uploading').length
    for (const job of jobs.value) {
      if (running >= concurrency) return
      if (job.status !== 'queued') continue
      running++
      start(job.id)
    }
  }

  function find(id: number) {
    return jobs.value.find(j => j.id === id)
  }

  async function start(id: number) {
    const job = find(id)
    const file = files.get(id)
    if (!job || !file) return
    job.status = 'uploading'
    const { result, abort } = uploadFile(file, (p) => {
      const j = find(id)
      if (j) j.progress = p
    })
    aborts.set(id, abort)
    try {
      await result
      setStatus(id, 'done')
      onUploaded()
    }
    catch (e) {
      const err = e as Error
      setStatus(id, err.name === 'AbortError' ? 'canceled' : 'failed', err.name === 'AbortError' ? null : err.message)
    }
    finally {
      aborts.delete(id)
      files.delete(id)
      pump()
      if (active.value === 0) setTimeout(clearFinished, 3000)
    }
  }

  function setStatus(id: number, status: UploadStatus, error: string | null = null) {
    const job = find(id)
    if (!job) return
    job.status = status
    job.error = error
  }

  function cancel(id: number) {
    const job = find(id)
    if (!job) return
    if (job.status === 'uploading') {
      aborts.get(id)?.()
    }
    else if (job.status === 'queued') {
      files.delete(id)
      job.status = 'canceled'
    }
  }

  function dismiss(id: number) {
    jobs.value = jobs.value.filter(j => j.id !== id)
  }

  function clearFinished() {
    jobs.value = jobs.value.filter(j => j.status !== 'done' && j.status !== 'canceled')
  }

  return { jobs, active, add, cancel, dismiss }
}
