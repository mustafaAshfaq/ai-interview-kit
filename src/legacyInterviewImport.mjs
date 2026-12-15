export const LEGACY_STORAGE_KEY = 'senior-dotnet-interview-kit:v1'

const MIN_UNIX_MILLISECONDS = -62135596800000
const MAX_UNIX_MILLISECONDS = 253402300799999
const REVIEWED_V1_ITEM_MAP = Object.freeze({
  'profile-ownership': 'profile-ownership',
  'fundamentals-types': 'fundamentals-types',
  'fundamentals-runtime': 'fundamentals-runtime',
  'fundamentals-async': 'fundamentals-async',
  'fundamentals-oop-solid': 'fundamentals-oop-solid',
  'backend-api': 'backend-api',
  'backend-events': 'backend-events',
  'backend-saga-data': 'backend-saga-data',
  'frontend-react': 'frontend-react',
  'frontend-angular': 'frontend-angular',
  'frontend-quality': 'frontend-quality',
  'cloud-platform': 'cloud-platform',
  'cloud-data-messaging': 'cloud-data-messaging',
  'cloud-delivery': 'cloud-delivery',
  'ai-rag-pipeline': 'ai-rag-pipeline',
  'ai-langchain-langgraph': 'ai-langchain-langgraph',
  'ai-autonomous-agents': 'ai-autonomous-agents',
  'coding-idempotency': 'coding-idempotency',
  'coding-solid-refactor': 'coding-solid-refactor',
  'coding-async-resources': 'coding-async-resources',
  'design-claims-platform': 'design-claims-platform',
  'decision-summary': 'decision-summary',
})

function isObject(value) {
  return value !== null && typeof value === 'object' && !Array.isArray(value)
}

export function parseLegacyInterview(raw, knownItemIds, previewedAtMilliseconds = Date.now()) {
  let value
  try {
    value = JSON.parse(raw)
  } catch {
    return { kind: 'invalid', error: 'The saved browser interview is not valid JSON.' }
  }

  if (!isObject(value)) {
    return { kind: 'invalid', error: 'The saved browser interview has an invalid structure.' }
  }
  if (value.version !== 1) {
    return { kind: 'unsupported', error: 'Only browser interview version 1 can be imported.' }
  }

  const allowedFields = new Set([
    'version',
    'candidateName',
    'interviewerName',
    'startedAt',
    'activeItemId',
    'answers',
    'remainingSeconds',
    'timerRunning',
    'lastTickAt',
  ])
  if (Object.keys(value).some((field) => !allowedFields.has(field))) {
    return { kind: 'invalid', error: 'The saved browser interview has unsupported fields.' }
  }

  const mappedActiveItemId = REVIEWED_V1_ITEM_MAP[value.activeItemId]
  if (typeof value.candidateName !== 'string'
    || (value.startedAt !== undefined && !value.candidateName.trim())
    || value.candidateName.length > 200
    || typeof value.interviewerName !== 'string'
    || value.interviewerName.length > 200
    || typeof value.activeItemId !== 'string'
    || typeof mappedActiveItemId !== 'string'
    || !knownItemIds.has(mappedActiveItemId)
    || !Number.isInteger(value.remainingSeconds)
    || value.remainingSeconds < 0
    || value.remainingSeconds > 3600
    || typeof value.timerRunning !== 'boolean'
    || !isObject(value.answers)) {
    return { kind: 'invalid', error: 'The saved browser interview contains invalid or unknown data.' }
  }

  if (value.startedAt !== undefined) {
    const isoDateTime = typeof value.startedAt === 'string'
      && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$/.test(value.startedAt)
    const startedAt = isoDateTime ? Date.parse(value.startedAt) : Number.NaN
    if (!Number.isFinite(startedAt) || startedAt > previewedAtMilliseconds) {
      return { kind: 'invalid', error: 'The saved interview start time is invalid or in the future.' }
    }
  }

  const answers = {}
  for (const [itemId, answer] of Object.entries(value.answers)) {
    const mappedItemId = REVIEWED_V1_ITEM_MAP[itemId]
    if (typeof mappedItemId !== 'string'
      || !knownItemIds.has(mappedItemId)
      || !isObject(answer)
      || typeof answer.notes !== 'string'
      || Object.keys(answer).some((field) => field !== 'notes' && field !== 'score')
      || (Object.hasOwn(answer, 'score')
        && (!Number.isInteger(answer.score) || answer.score < 1 || answer.score > 5))) {
      return { kind: 'invalid', error: 'Interview evidence has an unknown item or invalid score. Nothing was omitted.' }
    }

    answers[mappedItemId] = {
      notes: answer.notes,
      ...(Object.hasOwn(answer, 'score') ? { score: answer.score } : {}),
    }
  }

  return {
    kind: 'valid',
    session: {
      version: 1,
      candidateName: value.candidateName,
      interviewerName: value.interviewerName,
      ...(value.startedAt !== undefined ? { startedAt: value.startedAt } : {}),
      activeItemId: mappedActiveItemId,
      answers,
      remainingSeconds: value.remainingSeconds,
      timerRunning: value.timerRunning,
      ...(Object.hasOwn(value, 'lastTickAt') ? { lastTickAt: value.lastTickAt } : {}),
    },
  }
}

export function calculateLegacyTimerPreview(session, previewedAtMilliseconds) {
  if (!session.timerRunning) {
    return { requiresCorrection: false, elapsedSeconds: 0, remainingSeconds: session.remainingSeconds }
  }

  const lastTickAt = session.lastTickAt
  const timestampValid = Number.isSafeInteger(lastTickAt)
    && lastTickAt >= MIN_UNIX_MILLISECONDS
    && lastTickAt <= MAX_UNIX_MILLISECONDS
    && lastTickAt <= previewedAtMilliseconds
  if (!timestampValid) {
    return { requiresCorrection: true, elapsedSeconds: null, remainingSeconds: null }
  }

  const elapsedSeconds = Math.floor((previewedAtMilliseconds - lastTickAt) / 1000)
  return {
    requiresCorrection: false,
    elapsedSeconds,
    remainingSeconds: Math.max(0, session.remainingSeconds - elapsedSeconds),
  }
}

export async function createLegacyImportId(interviewIdentity) {
  const digest = new Uint8Array(await hash(interviewIdentity))
  const bytes = digest.slice(0, 16)
  bytes[6] = (bytes[6] & 0x0f) | 0x80
  bytes[8] = (bytes[8] & 0x3f) | 0x80
  const hex = [...bytes].map((byte) => byte.toString(16).padStart(2, '0')).join('')
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`
}

export async function createLegacyImportFingerprint(raw) {
  return [...new Uint8Array(await hash(raw))]
    .map((byte) => byte.toString(16).padStart(2, '0'))
    .join('')
}

function hash(value) {
  return globalThis.crypto.subtle.digest('SHA-256', new TextEncoder().encode(value))
}

export function downloadRecoveryExport(raw) {
  const url = URL.createObjectURL(new Blob([raw], { type: 'text/plain;charset=utf-8' }))
  const link = document.createElement('a')
  link.href = url
  link.download = 'browser-interview-recovery.txt'
  document.body.append(link)
  link.click()
  link.remove()
  window.setTimeout(() => URL.revokeObjectURL(url), 60_000)
}
