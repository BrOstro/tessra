export interface CapabilityFeature {
  id: string
  name: string
  description: string
}

export interface CapabilityItem {
  id: string
  version: number
  name: string
  features: CapabilityFeature[]
}

export interface ProvidedCapability {
  id: string
  version: number
  name: string
  features: string[]
}

export interface ConnectionType {
  id: string
  name: string
  description: string
  icon: string
  pluginId: string
  pluginRelease: string
  timeoutSeconds: number
  provides: ProvidedCapability[]
  settings: ObjectSchema
}

export type CheckStatus = 'passed' | 'warning' | 'failed' | 'skipped'

export interface ConnectionCheck {
  id: string
  name: string
  status: CheckStatus
  message: string | null
}

export interface ConnectionUsage {
  day: string
  requests: number
  inputTokens: number
  outputTokens: number
  unknownTokenRequests: number
}

export interface ConnectionLimits {
  perMinute: number | null
  perDay: number | null
  concurrent: number | null
}

export interface ConnectionItem {
  id: string
  typeId: string
  installed: boolean
  name: string
  settings: Record<string, unknown>
  features: Record<string, string[]>
  provides: ProvidedCapability[]
  endpoint: string | null
  allowPrivateNetwork: boolean
  limits: ConnectionLimits
  lastTest: { at: string, passed: boolean, checks: ConnectionCheck[] | null } | null
  today: ConnectionUsage | null
  usedBy: { workflowId: string, name: string }[]
  revision: number
  createdAt: string
  updatedAt: string
}

export function isSecretValue(value: unknown): value is { set: boolean } {
  return !!value && typeof value === 'object' && !Array.isArray(value) && 'set' in value
}

export function useConnections() {
  const connections = useState<ConnectionItem[]>('connections', () => [])
  const types = useState<ConnectionType[]>('connection-types', () => [])
  const capabilities = useState<CapabilityItem[]>('connection-capabilities', () => [])
  const loaded = useState('connections-loaded', () => false)
  const { t, te } = useI18n()

  async function refresh() {
    const [list, catalogue] = await Promise.all([
      api<{ items: ConnectionItem[] }>('/api/v1/connections'),
      types.value.length ? null : api<{ items: ConnectionType[], capabilities: CapabilityItem[] }>('/api/v1/connection-types'),
    ])
    connections.value = list.items
    if (catalogue) {
      types.value = catalogue.items
      capabilities.value = catalogue.capabilities
    }
    loaded.value = true
  }

  function upsert(item: ConnectionItem) {
    const i = connections.value.findIndex(c => c.id === item.id)
    if (i >= 0) connections.value.splice(i, 1, item)
    else connections.value = [...connections.value, item].sort((a, b) => a.name.localeCompare(b.name))
  }

  function remove(id: string) {
    connections.value = connections.value.filter(c => c.id !== id)
  }

  function type(id: string | undefined) {
    return id ? types.value.find(x => x.id === id) : undefined
  }

  function text(typeId: string | undefined, part: string, fallback: string) {
    const key = `connectionTypes.${typeId}.${part}`
    return typeId && te(key, 'en') ? t(key) : fallback
  }

  function typeName(typeId: string | undefined) {
    return text(typeId, 'name', type(typeId)?.name ?? typeId ?? '')
  }

  function typeDescription(typeId: string | undefined) {
    return text(typeId, 'description', type(typeId)?.description ?? '')
  }

  function settingTitle(typeId: string, key: string, schema: SettingSchema) {
    return text(typeId, `settings.${key}.title`, schema.title ?? key)
  }

  function settingDescription(typeId: string, key: string, schema: SettingSchema) {
    return text(typeId, `settings.${key}.description`, schema.description ?? '')
  }

  function capabilityName(id: string, version = 1) {
    const key = `connections.capabilities.${id}`
    return te(key, 'en') ? t(key) : capabilities.value.find(c => c.id === id && c.version === version)?.name ?? id
  }

  function featureName(capability: string, feature: string) {
    const key = `connections.features.${capability}.${feature}`
    return te(key, 'en') ? t(key) : capabilities.value.find(c => c.id === capability)?.features.find(f => f.id === feature)?.name ?? feature
  }

  /** Connections that provide the capability with every feature. */
  function fitting(capability: string, version: number, features: string[] = []) {
    return connections.value.filter(c => c.provides.some(p => p.id === capability && p.version === version)
      && features.every(f => c.features[capability]?.includes(f)))
  }

  const byId = computed(() => new Map(connections.value.map(c => [c.id, c])))

  return { connections, types, capabilities, loaded, refresh, upsert, remove, type, typeName, typeDescription, settingTitle, settingDescription, capabilityName, featureName, fitting, byId }
}
