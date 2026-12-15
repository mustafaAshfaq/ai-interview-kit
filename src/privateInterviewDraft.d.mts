export interface PrivateInterviewDraft {
  formatVersion?: 1
  ownerKey: string
  interviewId: string
  revision: number
  updatedAt: string
  candidateName: string
  interviewerName: string
  activeItemId: string
  answers: Record<string, { notes: string; score: 1 | 2 | 3 | 4 | 5 | null }>
}

interface DraftStorage {
  getItem(key: string): string | null
  setItem(key: string, value: string): void
  removeItem(key: string): void
}

export const PRIVATE_INTERVIEW_DRAFT_PREFIX: string
export function privateInterviewDraftKey(ownerKey: string, interviewId: string): string
export function readPrivateInterviewDraft(
  storage: DraftStorage,
  ownerKey: string,
  interviewId: string,
): PrivateInterviewDraft | null
export function writePrivateInterviewDraft(
  storage: DraftStorage,
  draft: PrivateInterviewDraft,
): PrivateInterviewDraft
export function clearPrivateInterviewDraft(
  storage: DraftStorage,
  ownerKey: string,
  interviewId: string,
  expectedUpdatedAt: string,
): boolean
export function createPrivateInterviewRecoveryExport(draft: PrivateInterviewDraft): string
