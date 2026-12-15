export const LEGACY_STORAGE_KEY: string

export interface LegacyAnswer {
  notes: string
  score?: 1 | 2 | 3 | 4 | 5
}

export interface LegacyInterviewSession {
  version: 1
  candidateName: string
  interviewerName: string
  startedAt?: string
  activeItemId: string
  answers: Record<string, LegacyAnswer>
  remainingSeconds: number
  timerRunning: boolean
  lastTickAt?: unknown
}

export type LegacyParseResult =
  | { kind: 'invalid' | 'unsupported'; error: string }
  | { kind: 'valid'; session: LegacyInterviewSession }

export function parseLegacyInterview(
  raw: string,
  knownItemIds: ReadonlySet<string>,
  previewedAtMilliseconds?: number,
): LegacyParseResult

export function calculateLegacyTimerPreview(
  session: LegacyInterviewSession,
  previewedAtMilliseconds: number,
): {
  requiresCorrection: boolean
  elapsedSeconds: number | null
  remainingSeconds: number | null
}

export function createLegacyImportId(interviewIdentity: string): Promise<string>
export function createLegacyImportFingerprint(raw: string): Promise<string>
export function downloadRecoveryExport(raw: string): void
