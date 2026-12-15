import { useEffect, useState, type FormEvent } from 'react'
import { interviewSections } from './interviewData'
import {
  calculateLegacyTimerPreview,
  createLegacyImportFingerprint,
  createLegacyImportId,
  downloadRecoveryExport,
  LEGACY_STORAGE_KEY,
  parseLegacyInterview,
} from './legacyInterviewImport.mjs'
import { deletePrivateInterviewSafely } from './privateInterviewDeletion.mjs'
import './preview.css'

type PreviewUser = { name: string; ownerKey: string }
type InterviewSummary = {
  id: string
  candidateName: string
  interviewerName: string
  startedAt: string
  templateVersion: string
  revision: number
}

const itemsById = new Map(
  interviewSections.flatMap((section) => section.items.map((item) => [item.id, item] as const)),
)
const knownItemIds = new Set(itemsById.keys())

function Preview() {
  const [user, setUser] = useState<PreviewUser | null>(null)
  const [interviews, setInterviews] = useState<InterviewSummary[]>([])
  const [status, setStatus] = useState<
    'loading' | 'anonymous' | 'denied' | 'ready' | 'unavailable'
  >('loading')
  const [listError, setListError] = useState('')
  const [candidateName, setCandidateName] = useState('')
  const [interviewerName, setInterviewerName] = useState('')
  const [creating, setCreating] = useState(false)
  const [deletingInterviewId, setDeletingInterviewId] = useState('')

  const returnUrl = `${window.location.origin}${window.location.pathname}`

  useEffect(() => {
    let active = true
    async function checkAuthorization() {
      try {
        const response = await fetch('/bff/me', {
          credentials: 'same-origin',
          cache: 'no-store',
        })
        if (!active) return
        if (response.status === 401) {
          setUser(null)
          setStatus('anonymous')
        } else if (response.status === 403) {
          setUser(null)
          setStatus('denied')
        } else if (response.ok) {
          setUser(await response.json() as PreviewUser)
          setStatus('ready')
          const list = await fetch('/bff/interviews', {
            credentials: 'same-origin',
            cache: 'no-store',
          })
          if (!active) return
          if (!list.ok) {
            setListError('Interview storage is unavailable. No interview was changed.')
          } else {
            setInterviews(await list.json() as InterviewSummary[])
            setListError('')
          }
        } else {
          setStatus('unavailable')
        }
      } catch {
        if (active) setStatus('unavailable')
      }
    }

    void checkAuthorization()
    const intervalId = window.setInterval(() => { void checkAuthorization() }, 30_000)
    return () => {
      active = false
      window.clearInterval(intervalId)
    }
  }, [])

  function signIn() {
    window.location.assign(`/bff/login?returnUrl=${encodeURIComponent(returnUrl)}`)
  }

  async function signOut() {
    try {
      const response = await fetch('/bff/csrf', { credentials: 'same-origin', cache: 'no-store' })
      if (!response.ok) {
        setStatus('unavailable')
        return
      }

      const { requestToken } = await response.json() as { requestToken: string }
      const form = document.createElement('form')
      form.method = 'post'
      form.action = `/bff/logout?returnUrl=${encodeURIComponent(returnUrl)}`
      const token = document.createElement('input')
      token.type = 'hidden'
      token.name = '__RequestVerificationToken'
      token.value = requestToken
      form.append(token)
      document.body.append(form)
      form.submit()
    } catch {
      setStatus('unavailable')
    }
  }

  async function createInterview(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setCreating(true)
    setListError('')
    try {
      const csrf = await fetch('/bff/csrf', { credentials: 'same-origin', cache: 'no-store' })
      if (!csrf.ok) throw new Error('Could not prepare a secure interview creation request.')
      const { requestToken } = await csrf.json() as { requestToken: string }
      const response = await fetch('/bff/interviews', {
        method: 'POST',
        credentials: 'same-origin',
        headers: {
          'Content-Type': 'application/json',
          'X-CSRF-TOKEN': requestToken,
        },
        body: JSON.stringify({ candidateName, interviewerName }),
      })
      if (!response.ok) throw new Error(response.status === 400
        ? 'Enter a candidate name and keep names within 200 characters.'
        : 'Could not create the interview. Your existing interviews are unchanged.')
      const created = await response.json() as { id: string }
      window.location.assign(`/preview/interview/${created.id}`)
    } catch (error) {
      setListError(error instanceof Error ? error.message : 'Could not create the interview.')
      setCreating(false)
    }
  }

  async function deleteInterview(interview: InterviewSummary) {
    if (!user || deletingInterviewId) return
    setDeletingInterviewId(interview.id)
    setListError('')
    let serverDeleted = false
    try {
      const deleted = await deletePrivateInterviewSafely(
        localStorage,
        user.ownerKey,
        interview.id,
        () => window.confirm(
          `Permanently delete the interview for ${interview.candidateName}? `
          + 'This cannot be undone. This browser draft will also be deleted, but drafts on other devices and downloaded recovery exports cannot be removed.',
        ),
        async () => {
          const csrf = await fetch('/bff/csrf', { credentials: 'same-origin', cache: 'no-store' })
          if (!csrf.ok) throw new Error('Could not prepare a secure deletion request.')
          const { requestToken } = await csrf.json() as { requestToken: string }
          const response = await fetch(`/bff/interviews/${interview.id}`, {
            method: 'DELETE',
            credentials: 'same-origin',
            headers: { 'X-CSRF-TOKEN': requestToken },
          })
          if (!response.ok) {
            throw new Error(response.status === 404
              ? 'This interview is unavailable. Its browser recovery draft was not changed.'
              : 'Could not delete the interview. Its browser recovery draft was not changed.')
          }
          serverDeleted = true
          setInterviews((current) => current.filter((item) => item.id !== interview.id))
        },
      )
      if (!deleted) return
    } catch (error) {
      if (serverDeleted) {
        setListError(
          'The interview was deleted from the server, but its browser recovery draft could not be removed.',
        )
      } else if (error instanceof Error) {
        setListError(error.message)
      } else {
        setListError('Could not confirm interview deletion. Its browser recovery draft was not changed.')
      }
    } finally {
      setDeletingInterviewId('')
    }
  }

  return (
    <main className="preview-shell">
      <header className="preview-header">
        <div>
          <p className="preview-eyebrow">Local-only authenticated preview</p>
          <h1>Interview kit</h1>
        </div>
        <a href="/">Open the browser interview</a>
      </header>

      {status === 'loading' && <p role="status">Checking your sign-in…</p>}
      {status === 'anonymous' && (
        <section className="preview-card">
          <h2>Sign in to access private interviews</h2>
          <p>Access is granted only to accounts explicitly authorized by a Keycloak administrator.</p>
          <button type="button" onClick={signIn}>Sign in</button>
        </section>
      )}
      {status === 'denied' && (
        <section className="preview-card" role="alert">
          <h2>This account is not authorized for the preview</h2>
          <p>Ask a Keycloak administrator to grant access, or sign out.</p>
          <button type="button" className="preview-secondary" onClick={signOut}>Sign out</button>
        </section>
      )}
      {status === 'unavailable' && (
        <section className="preview-card" role="alert">
          <h2>Preview access is unavailable</h2>
          <p>Authorization could not be verified. No catalog content is displayed.</p>
          <button type="button" onClick={() => window.location.reload()}>Try again</button>
          {user && (
            <button type="button" className="preview-secondary" onClick={signOut}>Sign out</button>
          )}
        </section>
      )}
      {status === 'ready' && (
        <>
          <div className="preview-signed-in">
            <p>Signed in as <strong>{user?.name}</strong></p>
            <button type="button" className="preview-secondary" onClick={signOut}>Sign out</button>
          </div>
          <section className="private-list">
            <div className="private-list-heading">
              <div>
                <h2>Your private interviews</h2>
                <p>Only you can view and update these interviews.</p>
              </div>
            </div>
            {listError && <p role="alert">{listError}</p>}
            <form className="private-create" onSubmit={(event) => void createInterview(event)}>
              <label>
                Candidate name
                <input
                  required
                  maxLength={200}
                  value={candidateName}
                  onChange={(event) => setCandidateName(event.target.value)}
                />
              </label>
              <label>
                Interviewer
                <input
                  maxLength={200}
                  value={interviewerName}
                  onChange={(event) => setInterviewerName(event.target.value)}
                />
              </label>
              <button type="submit" className="preview-secondary" disabled={creating}>Start new interview</button>
            </form>
            {interviews.length === 0 ? (
              <p>No interviews yet. Starting one will not change your browser interview.</p>
            ) : (
              <ul className="private-interview-list">
                {interviews.map((interview) => (
                  <li key={interview.id}>
                    <div className="private-interview-row">
                      <a href={`/preview/interview/${interview.id}`}>
                        <strong>{interview.candidateName}</strong>
                        <span>
                          {interview.interviewerName ? ` · ${interview.interviewerName}` : ''}
                          {' · '}{new Date(interview.startedAt).toLocaleString()}
                          {' · '}Template {interview.templateVersion}
                        </span>
                      </a>
                      <button
                        type="button"
                        className="preview-secondary"
                        disabled={Boolean(deletingInterviewId)}
                        onClick={() => void deleteInterview(interview)}
                      >
                        {deletingInterviewId === interview.id ? 'Deleting…' : 'Delete…'}
                      </button>
                    </div>
                  </li>
                ))}
              </ul>
            )}
          </section>
          <LegacyImportPanel />
        </>
      )}
    </main>
  )
}

function LegacyImportPanel() {
  const [source] = useState(() => {
    try {
      const raw = localStorage.getItem(LEGACY_STORAGE_KEY)
      return {
        raw,
        record: raw === null ? null : parseLegacyInterview(raw, knownItemIds),
        storageError: '',
        previewedAt: Date.now(),
      }
    } catch {
      return {
        raw: null,
        record: null,
        storageError: 'Browser storage is unavailable. No local interview was changed.',
        previewedAt: Date.now(),
      }
    }
  })
  const [correctedRemaining, setCorrectedRemaining] = useState('')
  const [timerCorrectionConfirmed, setTimerCorrectionConfirmed] = useState(false)
  const [timerCorrectionConfirmedAt, setTimerCorrectionConfirmedAt] = useState<number | null>(null)
  const [importConfirmed, setImportConfirmed] = useState(false)
  const [importing, setImporting] = useState(false)
  const [importError, setImportError] = useState('')
  const [importedInterviewId, setImportedInterviewId] = useState('')
  const [importWasReplay, setImportWasReplay] = useState(false)
  const [importVerified, setImportVerified] = useState(false)
  const [originalDeleted, setOriginalDeleted] = useState(false)

  const { raw: legacyRaw, record: legacyRecord, storageError: legacyStorageError } = source
  const timerPreview = legacyRecord?.kind === 'valid'
    ? calculateLegacyTimerPreview(legacyRecord.session, source.previewedAt)
    : null
  const correctedRemainingSeconds = Number(correctedRemaining)
  const canImportLegacy = legacyRecord?.kind === 'valid'
    && Boolean(legacyRecord.session.startedAt)
    && timerPreview !== null
    && (!timerPreview.requiresCorrection
      || (Number.isInteger(correctedRemainingSeconds)
        && correctedRemaining.trim() !== ''
        && correctedRemainingSeconds >= 0
        && correctedRemainingSeconds <= 3600
        && timerCorrectionConfirmed))

  async function importLegacyInterview() {
    if (!legacyRaw || legacyRecord?.kind !== 'valid' || !canImportLegacy) return
    const session = legacyRecord.session
    const startedAt = session.startedAt
    if (!startedAt) return
    setImporting(true)
    setImportError('')
    try {
      const csrf = await fetch('/bff/csrf', {
        credentials: 'same-origin',
        cache: 'no-store',
      })
      if (!csrf.ok) throw new Error('Could not prepare a secure import request.')
      const { requestToken } = await csrf.json() as { requestToken: string }

      const stableImportId = await createLegacyImportId(startedAt)
      const sourceFingerprint = await createLegacyImportFingerprint(legacyRaw)
      const timestampCorrection = timerPreview?.requiresCorrection ?? false
      const requestPreviewedAt = timerCorrectionConfirmedAt ?? source.previewedAt
      const response = await fetch('/bff/interviews/import', {
        method: 'POST',
        credentials: 'same-origin',
        headers: {
          'Content-Type': 'application/json',
          'X-CSRF-TOKEN': requestToken,
        },
        body: JSON.stringify({
          importId: stableImportId,
          sourceFingerprint,
          candidateName: session.candidateName,
          interviewerName: session.interviewerName,
          startedAt: session.startedAt,
          activeItemId: session.activeItemId,
          remainingSeconds: session.remainingSeconds,
          timerRunning: session.timerRunning,
          lastTickAtMilliseconds: typeof session.lastTickAt === 'number'
            ? session.lastTickAt
            : null,
          correctedRemainingSeconds: timestampCorrection ? correctedRemainingSeconds : null,
          timerCorrectionConfirmed: timestampCorrection,
          previewedAt: new Date(source.previewedAt).toISOString(),
          timerCorrectionConfirmedAt: timestampCorrection
            ? new Date(requestPreviewedAt).toISOString()
            : null,
          answers: Object.fromEntries(
            Object.entries(session.answers).map(([itemId, answer]) => [
              itemId,
              { notes: answer.notes, score: answer.score ?? null },
            ]),
          ),
        }),
      })
      if (!response.ok) {
        let message = 'The import was not confirmed by the server. The browser copy is unchanged; retrying is safe.'
        if (response.status === 400) {
          message = 'The server rejected this interview or timer correction. The browser copy is unchanged.'
        } else if (response.status === 409) {
          message = 'This browser interview changed after a previous attempt. The earlier import was not duplicated; keep and review the browser copy.'
        }
        throw new Error(message)
      }

      const imported = await response.json() as { id?: unknown }
      if (typeof imported.id !== 'string') {
        throw new Error('The server response did not confirm an imported interview. The browser copy is unchanged.')
      }
      setImportWasReplay(response.status === 200)
      setImportedInterviewId(imported.id)
    } catch (error) {
      setImportError(error instanceof Error ? error.message : 'The import was not confirmed. The browser copy is unchanged.')
    } finally {
      setImporting(false)
    }
  }

  function deleteOriginalAfterVerification() {
    if (!importVerified || !legacyRaw) return
    if (!window.confirm('Delete the original browser copy? This cannot be undone.')) return
    try {
      if (localStorage.getItem(LEGACY_STORAGE_KEY) !== legacyRaw) {
        setImportError('The browser interview changed after import. It was not deleted; export or review the newer copy.')
        return
      }
      localStorage.removeItem(LEGACY_STORAGE_KEY)
      setOriginalDeleted(true)
    } catch {
      setImportError('The original browser interview could not be deleted. It remains unchanged.')
    }
  }

  return (
    <section className="legacy-import preview-card" aria-labelledby="legacy-import-heading">
      <h2 id="legacy-import-heading">Import an existing browser interview</h2>
      <p>
        This reads the v1 browser record without changing it. It has no recorded
        owner and will only be assigned to your signed-in account after you confirm.
        Original question wording and catalog version cannot be proven; only reviewed
        matching item IDs are mapped, and unknown IDs or invalid evidence block import.
      </p>
      {legacyStorageError && <p role="alert">{legacyStorageError}</p>}
      {!legacyStorageError && legacyRaw === null && (
        <p>No existing browser interview record was found.</p>
      )}
      {legacyRecord?.kind === 'invalid' && legacyRaw !== null && (
        <div role="alert">
          <p>{legacyRecord.error}</p>
          <button type="button" onClick={() => downloadRecoveryExport(legacyRaw)}>
            Export recovery copy
          </button>
        </div>
      )}
      {legacyRecord?.kind === 'unsupported' && legacyRaw !== null && (
        <div role="alert">
          <p>{legacyRecord.error} Nothing was discarded or imported.</p>
          <button type="button" onClick={() => downloadRecoveryExport(legacyRaw)}>
            Export recovery copy
          </button>
        </div>
      )}
      {legacyRecord?.kind === 'valid' && !legacyRecord.session.startedAt && (
        <p role="alert">This browser record has not started an interview, so it cannot be imported.</p>
      )}
      {legacyRecord?.kind === 'valid' && legacyRecord.session.startedAt && !importedInterviewId && (
        <>
          <dl className="legacy-import-summary">
            <div><dt>Candidate</dt><dd>{legacyRecord.session.candidateName}</dd></div>
            <div><dt>Interviewer</dt><dd>{legacyRecord.session.interviewerName || 'Not recorded'}</dd></div>
            <div><dt>Evidence entries</dt><dd>{Object.keys(legacyRecord.session.answers).length}</dd></div>
            <div><dt>Started</dt><dd>{new Date(legacyRecord.session.startedAt).toLocaleString()}</dd></div>
          </dl>
          <details className="legacy-evidence-preview" open>
            <summary>Review all captured evidence</summary>
            {Object.keys(legacyRecord.session.answers).length === 0 ? (
              <p>No evidence entries were saved.</p>
            ) : (
              <ul>
                {Object.entries(legacyRecord.session.answers).map(([itemId, answer]) => {
                  const item = itemsById.get(itemId)
                  return (
                    <li key={itemId}>
                      <h3>{item?.title ?? itemId}</h3>
                      <p>Score: {answer.score ?? 'Not scored'}</p>
                      <pre>{answer.notes || '(No notes)'}</pre>
                    </li>
                  )
                })}
              </ul>
            )}
          </details>
          {timerPreview?.requiresCorrection ? (
            <div className="legacy-timer-correction">
              <p role="alert">
                The timer was running, but its saved timestamp is missing, invalid,
                or in the future. Enter and confirm the corrected time remaining;
                time since your confirmation will be deducted at import.
              </p>
              <label>
                Corrected remaining seconds (0–3600)
                <input
                  type="number"
                  min={0}
                  max={3600}
                  step={1}
                  value={correctedRemaining}
                  onChange={(event) => {
                    setCorrectedRemaining(event.target.value)
                    setTimerCorrectionConfirmed(false)
                    setTimerCorrectionConfirmedAt(null)
                  }}
                />
              </label>
              <label className="legacy-confirm">
                <input
                  type="checkbox"
                  checked={timerCorrectionConfirmed}
                  onChange={(event) => {
                    setTimerCorrectionConfirmed(event.target.checked)
                    setTimerCorrectionConfirmedAt(event.target.checked ? Date.now() : null)
                  }}
                />
                I confirm this corrected remaining time.
              </label>
            </div>
          ) : (
            <p>
              Timer preview:{' '}
              {legacyRecord.session.timerRunning
                ? `${legacyRecord.session.remainingSeconds}s saved − ${timerPreview?.elapsedSeconds ?? 0}s elapsed = ${timerPreview?.remainingSeconds ?? 0}s at preview`
                : `${legacyRecord.session.remainingSeconds}s remaining; paused`}
              {legacyRecord.session.timerRunning
                ? '. More time will be deducted through the successful import.'
                : ''}
            </p>
          )}
          <label className="legacy-confirm">
            <input
              type="checkbox"
              checked={importConfirmed}
              onChange={(event) => setImportConfirmed(event.target.checked)}
            />
            I reviewed the preview and understand the owner and original question wording/version cannot be verified.
          </label>
          {importError && <p role="alert">{importError}</p>}
          <button
            type="button"
            disabled={!canImportLegacy || !importConfirmed || importing}
            onClick={() => void importLegacyInterview()}
          >
            {importing ? 'Importing…' : 'Import this interview'}
          </button>
          <button
            type="button"
            className="preview-secondary"
            onClick={() => downloadRecoveryExport(legacyRaw!)}
          >
            Export a recovery copy
          </button>
        </>
      )}
      {importedInterviewId && (
        <div>
          <p role="status">
            {importWasReplay
              ? 'An earlier request already imported this browser interview; the server returned the existing interview.'
              : 'The server confirmed the import.'}
            {' '}The original browser copy is still preserved.
          </p>
          <p>
            <a href={`/preview/interview/${importedInterviewId}`}>Open the imported interview and verify its evidence.</a>
          </p>
          {!originalDeleted && (
            <>
              <label className="legacy-confirm">
                <input
                  type="checkbox"
                  checked={importVerified}
                  onChange={(event) => setImportVerified(event.target.checked)}
                />
                I opened and verified the imported interview.
              </label>
              <button
                type="button"
                className="preview-secondary"
                disabled={!importVerified}
                onClick={deleteOriginalAfterVerification}
              >
                Delete the original browser copy…
              </button>
            </>
          )}
          {originalDeleted && <p>The original browser copy was deleted after your confirmation.</p>}
          {importError && <p role="alert">{importError}</p>}
        </div>
      )}
    </section>
  )
}

export default Preview
