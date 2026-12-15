export type ConflictChoice = 'server' | 'draft'

export interface InterviewConflictSnapshot {
  revision: number
  candidateName: string
  interviewerName: string
  activeItemId: string
  answers: Record<string, { notes: string; score: number | null }>
}

export interface InterviewConflictField {
  key: string
  label: string
  serverValue: string | number | null
  draftValue: string | number | null
}

export function buildInterviewConflictFields(
  server: InterviewConflictSnapshot,
  draft: InterviewConflictSnapshot,
): InterviewConflictField[]

export function resolveInterviewConflict<TDraft extends InterviewConflictSnapshot>(
  server: InterviewConflictSnapshot,
  draft: TDraft,
  choices: Record<string, ConflictChoice>,
): TDraft
