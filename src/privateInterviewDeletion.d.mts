interface DraftStorage {
  removeItem(key: string): void
}

export function deletePrivateInterviewSafely(
  storage: DraftStorage,
  ownerKey: string,
  interviewId: string,
  confirmDeletion: () => boolean,
  deleteFromServer: () => Promise<void>,
): Promise<boolean>
