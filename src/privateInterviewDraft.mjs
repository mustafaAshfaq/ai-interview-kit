export const PRIVATE_INTERVIEW_DRAFT_PREFIX = 'private-interview-draft:v1:'

export function privateInterviewDraftKey(ownerKey, interviewId) {
  if (!ownerKey || !interviewId) {
    throw new TypeError('An owner and interview are required to address a recovery draft.')
  }
  return `${PRIVATE_INTERVIEW_DRAFT_PREFIX}${encodeURIComponent(ownerKey)}:${encodeURIComponent(interviewId)}`
}

export function readPrivateInterviewDraft(storage, ownerKey, interviewId) {
  const raw = storage.getItem(privateInterviewDraftKey(ownerKey, interviewId))
  if (raw === null) return null

  const draft = JSON.parse(raw)
  if (
    !draft
    || draft.formatVersion !== 1
    || draft.ownerKey !== ownerKey
    || draft.interviewId !== interviewId
    || !Number.isInteger(draft.revision)
    || draft.revision < 0
    || typeof draft.updatedAt !== 'string'
    || !Number.isFinite(Number(draft.updatedAt))
    || typeof draft.candidateName !== 'string'
    || typeof draft.interviewerName !== 'string'
    || typeof draft.activeItemId !== 'string'
    || !draft.answers
    || typeof draft.answers !== 'object'
    || Array.isArray(draft.answers)
    || Object.values(draft.answers).some((answer) => (
      !answer
      || typeof answer !== 'object'
      || typeof answer.notes !== 'string'
      || !(answer.score === null || [1, 2, 3, 4, 5].includes(answer.score))
    ))
  ) {
    throw new Error('The saved browser recovery draft is invalid and was not changed.')
  }
  return draft
}

export function writePrivateInterviewDraft(storage, draft) {
  const value = { formatVersion: 1, ...draft }
  storage.setItem(
    privateInterviewDraftKey(value.ownerKey, value.interviewId),
    JSON.stringify(value),
  )
  return value
}

export function clearPrivateInterviewDraft(storage, ownerKey, interviewId, expectedUpdatedAt) {
  const key = privateInterviewDraftKey(ownerKey, interviewId)
  const raw = storage.getItem(key)
  if (raw === null) return false
  const current = JSON.parse(raw)
  if (current.updatedAt !== expectedUpdatedAt) return false
  storage.removeItem(key)
  return true
}

export function createPrivateInterviewRecoveryExport(draft) {
  return JSON.stringify({
    format: 'private-interview-recovery',
    exportedAt: new Date().toISOString(),
    draft,
  }, null, 2)
}
