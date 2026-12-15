import { privateInterviewDraftKey } from './privateInterviewDraft.mjs'

export async function deletePrivateInterviewSafely(
  storage,
  ownerKey,
  interviewId,
  confirmDeletion,
  deleteFromServer,
) {
  if (!confirmDeletion()) return false
  await deleteFromServer()
  storage.removeItem(privateInterviewDraftKey(ownerKey, interviewId))
  return true
}
