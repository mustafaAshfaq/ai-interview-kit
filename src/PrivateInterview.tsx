import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { InterviewItem, InterviewSection, Score } from './interviewData'
import {
  clearPrivateInterviewDraft,
  createPrivateInterviewRecoveryExport,
  readPrivateInterviewDraft,
  writePrivateInterviewDraft,
} from './privateInterviewDraft.mjs'
import type { PrivateInterviewDraft } from './privateInterviewDraft.mjs'
import {
  buildInterviewConflictFields,
  resolveInterviewConflict,
} from './privateInterviewConflict.mjs'
import type { ConflictChoice } from './privateInterviewConflict.mjs'
import './preview.css'

interface Answer {
  notes: string
  score: Score | null
}

interface Interview {
  id: string
  candidateName: string
  interviewerName: string
  activeItemId: string
  remainingSeconds: number
  timerRunning: boolean
  revision: number
  answers: Record<string, Answer>
  template: {
    version: string
    scoreLabels: Record<Score, string>
    sections: InterviewSection[]
  }
}

interface Props {
  interviewId: string
  onBack: () => void
  onSignOut: () => void
}

const EMPTY_SECTIONS: InterviewSection[] = []

interface InterviewConflict {
  server: Interview
  draft: PrivateInterviewDraft
}

function applyDraft(interview: Interview, draft: PrivateInterviewDraft, revision: number): Interview {
  return {
    ...interview,
    candidateName: draft.candidateName,
    interviewerName: draft.interviewerName,
    activeItemId: draft.activeItemId,
    answers: draft.answers,
    revision,
  }
}

function formatConflictValue(value: string | number | null): string {
  if (value === null) return 'Not set'
  if (typeof value === 'string' && value.length === 0) return 'Empty'
  return String(value)
}

function PrivateInterview({ interviewId, onBack, onSignOut }: Props) {
  const [interview, setInterview] = useState<Interview | null>(null)
  const interviewRef = useRef<Interview | null>(null)
  const [ownerKey, setOwnerKey] = useState('')
  const [recoveryDraft, setRecoveryDraft] = useState<PrivateInterviewDraft | null>(null)
  const [conflict, setConflict] = useState<InterviewConflict | null>(null)
  const [conflictChoices, setConflictChoices] = useState<Record<string, ConflictChoice>>({})
  const [storageError, setStorageError] = useState('')
  const [loadError, setLoadError] = useState('')
  const [saveError, setSaveError] = useState('')
  const [timerError, setTimerError] = useState('')
  const [saving, setSaving] = useState(false)
  const [timerBusy, setTimerBusy] = useState(false)
  const [dirty, setDirty] = useState(false)
  const [showSignOutChoices, setShowSignOutChoices] = useState(false)
  const changeCounter = useRef(0)
  const draftTimestamp = useRef('')
  const [timerAnchor, setTimerAnchor] = useState(0)
  const [timerClock, setTimerClock] = useState(0)

  useEffect(() => {
    let active = true
    async function loadInterview() {
      try {
        const identityResponse = await fetch('/bff/me', {
          credentials: 'same-origin',
          cache: 'no-store',
        })
        if (!identityResponse.ok) throw new Error('Your sign-in could not be verified.')
        const identity = await identityResponse.json() as { ownerKey: string }
        if (!identity.ownerKey) throw new Error('Your account could not be identified for local recovery.')
        const response = await fetch(`/bff/interviews/${interviewId}`, {
          credentials: 'same-origin',
          cache: 'no-store',
        })
        if (!response.ok) throw new Error(response.status === 404
          ? 'This interview is unavailable.'
          : 'Could not load this interview.')
        const loaded = await response.json() as Interview
        let draft: PrivateInterviewDraft | null = null
        try {
          draft = readPrivateInterviewDraft(localStorage, identity.ownerKey, interviewId)
          draftTimestamp.current = draft?.updatedAt ?? ''
        } catch (error) {
          setStorageError(error instanceof Error
            ? error.message
            : 'The browser recovery draft could not be read.')
        }
        if (!active) return
        setOwnerKey(identity.ownerKey)
        setRecoveryDraft(draft)
        const anchor = performance.now()
        setTimerAnchor(anchor)
        setTimerClock(anchor)
        interviewRef.current = loaded
        setInterview(loaded)
      } catch (error) {
        if (active) setLoadError(error instanceof Error ? error.message : 'Could not load this interview.')
      }
    }

    void loadInterview()

    return () => { active = false }
  }, [interviewId])

  useEffect(() => {
    if (!interview?.timerRunning) return
    const intervalId = window.setInterval(() => {
      const now = performance.now()
      setTimerClock(now)
      const elapsed = Math.floor(Math.max(0, now - timerAnchor) / 1000)
      if (elapsed >= interview.remainingSeconds) {
        const current = interviewRef.current
        if (current) {
          const expired = { ...current, remainingSeconds: 0, timerRunning: false }
          interviewRef.current = expired
          setInterview(expired)
        }
      }
    }, 1000)
    return () => window.clearInterval(intervalId)
  }, [interview?.remainingSeconds, interview?.timerRunning, timerAnchor])

  const sections = interview?.template.sections ?? EMPTY_SECTIONS
  const items = useMemo(
    () => sections.flatMap((section) => section.items),
    [sections],
  )
  const activeIndex = items.findIndex((item) => item.id === interview?.activeItemId)
  const activeItem = items[Math.max(activeIndex, 0)]
  const answers = interview?.answers ?? {}
  const conflictFields = useMemo(
    () => conflict ? buildInterviewConflictFields(conflict.server, conflict.draft) : [],
    [conflict],
  )

  const toDraft = useCallback((snapshot: Interview): PrivateInterviewDraft => ({
    ownerKey,
    interviewId,
    revision: snapshot.revision,
    updatedAt: String(Math.max(
      Date.now(),
      (Number(draftTimestamp.current) || 0) + 1,
    )),
    candidateName: snapshot.candidateName,
    interviewerName: snapshot.interviewerName,
    activeItemId: snapshot.activeItemId,
    answers: snapshot.answers,
  }), [interviewId, ownerKey])

  const persistDraft = useCallback((snapshot: Interview) => {
    if (!ownerKey) return null
    try {
      const saved = writePrivateInterviewDraft(localStorage, toDraft(snapshot))
      draftTimestamp.current = saved.updatedAt
      setRecoveryDraft(saved)
      setStorageError('')
      return saved
    } catch (error) {
      setStorageError(error instanceof Error
        ? `Browser recovery could not be saved: ${error.message}`
        : 'Browser recovery could not be saved.')
      return null
    }
  }, [ownerKey, toDraft])

  const discardDraft = useCallback((expectedUpdatedAt: string) => {
    if (!ownerKey) return false
    try {
      const removed = clearPrivateInterviewDraft(
        localStorage,
        ownerKey,
        interviewId,
        expectedUpdatedAt,
      )
      if (removed) {
        draftTimestamp.current = ''
        setRecoveryDraft(null)
        setStorageError('')
      } else {
        const remaining = readPrivateInterviewDraft(localStorage, ownerKey, interviewId)
        draftTimestamp.current = remaining?.updatedAt ?? ''
        setRecoveryDraft(remaining)
      }
      return removed
    } catch (error) {
      setStorageError(error instanceof Error
        ? `The browser recovery draft could not be cleared: ${error.message}`
        : 'The browser recovery draft could not be cleared.')
      return false
    }
  }, [interviewId, ownerKey])

  const save = useCallback(async (next: Interview): Promise<boolean> => {
    const savedCounter = changeCounter.current
    const savedDraftTimestamp = draftTimestamp.current
    setSaving(true)
    setSaveError('')
    try {
      const csrf = await fetch('/bff/csrf', { credentials: 'same-origin', cache: 'no-store' })
      if (!csrf.ok) throw new Error('Could not prepare a secure save.')
      const { requestToken } = await csrf.json() as { requestToken: string }
      const response = await fetch(`/bff/interviews/${interviewId}`, {
        method: 'PUT',
        credentials: 'same-origin',
        headers: {
          'Content-Type': 'application/json',
          'X-CSRF-TOKEN': requestToken,
        },
        body: JSON.stringify({
          candidateName: next.candidateName,
          interviewerName: next.interviewerName,
          activeItemId: next.activeItemId,
          expectedRevision: next.revision,
          answers: next.answers,
        }),
      })
      if (response.status === 409) {
        const identityResponse = await fetch('/bff/me', {
          credentials: 'same-origin',
          cache: 'no-store',
        })
        const currentIdentity = identityResponse.ok
          ? await identityResponse.json() as { ownerKey: string }
          : null
        if (!currentIdentity?.ownerKey || currentIdentity.ownerKey !== ownerKey) {
          setConflict(null)
          setInterview(null)
          interviewRef.current = null
          setRecoveryDraft(null)
          setOwnerKey('')
          setLoadError('Your sign-in changed or could not be verified. This interview is hidden.')
          throw new Error('Your sign-in could not be verified. Your local recovery draft remains on this device.')
        }
        const latestResponse = await fetch(`/bff/interviews/${interviewId}`, {
          credentials: 'same-origin',
          cache: 'no-store',
        })
        if (!latestResponse.ok) {
          throw new Error('This interview changed elsewhere. The latest version could not be loaded; your local draft remains.')
        }
        const latest = await latestResponse.json() as Interview
        let draft: PrivateInterviewDraft
        try {
          draft = readPrivateInterviewDraft(localStorage, ownerKey, interviewId) ?? toDraft(next)
        } catch (error) {
          setStorageError(error instanceof Error
            ? `The local recovery record could not be compared: ${error.message}`
            : 'The local recovery record could not be compared.')
          draft = toDraft(next)
        }
        setConflictChoices({})
        setConflict({ server: latest, draft })
        setRecoveryDraft(draft)
        throw new Error('This interview changed elsewhere. Compare both versions and choose which one to keep.')
      }
      if (!response.ok) throw new Error('Could not save this interview. Your recovery draft remains on this device.')
      const current = interviewRef.current
      if (current) {
        const acknowledged = { ...current, revision: next.revision + 1 }
        interviewRef.current = acknowledged
        setInterview(acknowledged)
      }
      if (changeCounter.current === savedCounter) {
        discardDraft(savedDraftTimestamp)
        setDirty(false)
      } else if (current) {
        persistDraft({ ...current, revision: next.revision + 1 })
      }
      return true
    } catch (error) {
      setSaveError(error instanceof Error ? error.message : 'Could not save this interview. Your edits remain in this session.')
      return false
    } finally {
      setSaving(false)
    }
  }, [discardDraft, interviewId, ownerKey, persistDraft, toDraft])

  async function toggleTimer() {
    if (!interview) return
    setTimerBusy(true)
    setTimerError('')
    try {
      const csrf = await fetch('/bff/csrf', { credentials: 'same-origin', cache: 'no-store' })
      if (!csrf.ok) throw new Error('Could not prepare a secure timer request.')
      const { requestToken } = await csrf.json() as { requestToken: string }
      const response = await fetch(`/bff/interviews/${interviewId}/timer`, {
        method: 'POST',
        credentials: 'same-origin',
        headers: {
          'Content-Type': 'application/json',
          'X-CSRF-TOKEN': requestToken,
        },
        body: JSON.stringify({ running: !interview.timerRunning }),
      })
      if (!response.ok) throw new Error('Could not update the interview timer. No timer change was confirmed.')
      const timer = await response.json() as Pick<Interview, 'remainingSeconds' | 'timerRunning'>
      const anchor = performance.now()
      setTimerAnchor(anchor)
      setTimerClock(anchor)
      const current = interviewRef.current
      if (current) {
        const updated = { ...current, ...timer }
        interviewRef.current = updated
        setInterview(updated)
      }
    } catch (error) {
      setTimerError(error instanceof Error ? error.message : 'Could not update the interview timer.')
    } finally {
      setTimerBusy(false)
    }
  }

  useEffect(() => {
    if (!interview || !dirty || saving || saveError) return
    const timerId = window.setTimeout(() => { void save(interview) }, 500)
    return () => window.clearTimeout(timerId)
  }, [interview, dirty, saving, saveError, save])

  function update(patch: Partial<Interview>) {
    const current = interviewRef.current
    if (!current || conflict) return
    changeCounter.current += 1
    const updated = { ...current, ...patch }
    interviewRef.current = updated
    persistDraft(updated)
    setSaveError('')
    setDirty(true)
    setInterview(updated)
  }

  function updateAnswer(item: InterviewItem, patch: Partial<Answer>) {
    if (!interview) return
    const current = interview.answers[item.id] ?? { notes: '', score: null }
    update({
      answers: {
        ...interview.answers,
        [item.id]: { ...current, ...patch },
      },
    })
  }

  function move(offset: number) {
    if (!interview) return
    const index = Math.min(items.length - 1, Math.max(0, activeIndex + offset))
    update({ activeItemId: items[index].id })
    window.scrollTo({ top: 0, behavior: 'smooth' })
  }

  function recoverDraft() {
    if (!interview || !recoveryDraft) return
    if (recoveryDraft.revision !== interview.revision) {
      setConflictChoices({})
      setConflict({ server: interview, draft: recoveryDraft })
      setSaveError('The server has newer edits. Compare both versions before choosing one.')
      return
    }
    const recovered = applyDraft(interview, recoveryDraft, recoveryDraft.revision)
    changeCounter.current += 1
    interviewRef.current = recovered
    setInterview(recovered)
    setRecoveryDraft(null)
    setDirty(true)
  }

  async function saveConflictResolution() {
    if (!conflict) return
    const mergedDraft = resolveInterviewConflict(
      conflict.server,
      conflict.draft,
      conflictChoices,
    )
    const next = applyDraft(conflict.server, mergedDraft, conflict.server.revision)
    const anchor = performance.now()
    setTimerAnchor(anchor)
    setTimerClock(anchor)
    changeCounter.current += 1
    interviewRef.current = next
    setInterview(next)
    setConflict(null)
    setDirty(true)
    setSaveError('')
    persistDraft(next)
    await save(next)
  }

  function keepServerVersion() {
    if (!conflict) return
    const updated = conflict.server
    const anchor = performance.now()
    setTimerAnchor(anchor)
    setTimerClock(anchor)
    interviewRef.current = updated
    setInterview(updated)
    setConflict(null)
    setDirty(false)
    setSaveError('')
    discardDraft(conflict.draft.updatedAt)
  }

  function downloadRecoveryDraft(draft: PrivateInterviewDraft) {
    const blob = new Blob([createPrivateInterviewRecoveryExport(draft)], {
      type: 'application/json',
    })
    const url = URL.createObjectURL(blob)
    const link = document.createElement('a')
    link.href = url
    link.download = `interview-recovery-${draft.interviewId}.json`
    link.click()
    URL.revokeObjectURL(url)
  }

  function beginSignOut() {
    if (dirty || recoveryDraft || conflict) {
      setShowSignOutChoices(true)
      return
    }
    onSignOut()
  }

  async function saveAndSignOut() {
    if (!interview || conflict) return
    let next = interview
    if (recoveryDraft && !dirty) {
      next = applyDraft(interview, recoveryDraft, recoveryDraft.revision)
      interviewRef.current = next
      setInterview(next)
      setDirty(true)
    }
    if (await save(next)) onSignOut()
  }

  function discardAndSignOut() {
    const expected = draftTimestamp.current
    if (expected && !discardDraft(expected)) {
      setSaveError('The recovery draft changed and was not discarded.')
      return
    }
    setDirty(false)
    setShowSignOutChoices(false)
    onSignOut()
  }

  function exportAndSignOut() {
    if (!interview) return
    downloadRecoveryDraft(recoveryDraft ?? toDraft(interview))
    setShowSignOutChoices(false)
    onSignOut()
  }

  if (loadError) {
    return (
      <main className="preview-shell">
        <p role="alert">{loadError}</p>
        <button type="button" className="preview-secondary" onClick={onBack}>Back to interviews</button>
        <button type="button" className="preview-secondary" onClick={onSignOut}>Sign out</button>
      </main>
    )
  }

  if (!interview || !activeItem) {
    return <main className="preview-shell"><p role="status">Loading interview…</p></main>
  }

  const activeSection = sections.find((section) => section.id === activeItem.sectionId)!
  const remainingSeconds = Math.max(
    0,
    interview.remainingSeconds - (interview.timerRunning
      ? Math.floor(Math.max(0, timerClock - timerAnchor) / 1000)
      : 0),
  )
  const timerRunning = interview.timerRunning && remainingSeconds > 0
  const scored = items.flatMap((item) => {
    const score = answers[item.id]?.score
    return score ? [{ item, score }] : []
  })
  const weightedAverage = scored.length
    ? scored.reduce((sum, entry) => sum + entry.score * entry.item.weight, 0)
      / scored.reduce((sum, entry) => sum + entry.item.weight, 0)
    : 0
  const requiredItems = items.filter((item) => !item.optional && item.kind !== 'decision')
  const completion = requiredItems.length
    ? Math.round(requiredItems.filter((item) => answers[item.id]?.score).length / requiredItems.length * 100)
    : 0
  const criticalSections = ['fundamentals', 'backend', 'frontend', 'ai', 'coding', 'design']
    .map((id) => {
      const section = sections.find((candidate) => candidate.id === id)
      const scores = section?.items.flatMap((item) => {
        const score = answers[item.id]?.score
        return score ? [score] : []
      }) ?? []
      return { section, average: scores.length ? scores.reduce((sum, score) => sum + score, 0) / scores.length : undefined }
    })
    .filter((entry) => entry.average !== undefined && entry.average < 3)
  const recommendation = (() => {
    if (completion < 70) return 'Incomplete evidence'
    if (criticalSections.length) return 'No hire'
    if (weightedAverage >= 4.2) return 'Strong hire'
    if (weightedAverage >= 3.5) return 'Hire'
    if (weightedAverage >= 3) return 'Mixed / debrief'
    return 'No hire'
  })()
  let saveStatus = `Saved · revision ${interview.revision}`
  if (saving) {
    saveStatus = 'Saving…'
  } else if (dirty && storageError) {
    saveStatus = 'Unsaved changes are still open.'
  } else if (dirty) {
    saveStatus = 'Unsaved changes are saved in browser recovery.'
  }

  return (
    <main className="preview-shell private-interview">
      <header className="preview-header">
        <div>
          <p className="preview-eyebrow">Private interview · Template {interview.template.version}</p>
          <h1>{interview.candidateName}</h1>
          {interview.interviewerName && <p>Interviewer: {interview.interviewerName}</p>}
        </div>
        <div className="private-actions">
          <div className={`private-timer${remainingSeconds <= 5 * 60 ? ' urgent' : ''}`} aria-live="polite">
            <span>{`${Math.floor(remainingSeconds / 60).toString().padStart(2, '0')}:${(remainingSeconds % 60).toString().padStart(2, '0')}`}</span>
            <button
              type="button"
              className="preview-secondary"
              onClick={() => void toggleTimer()}
              disabled={timerBusy || remainingSeconds === 0}
            >
              {timerBusy ? 'Updating…' : timerRunning ? 'Pause' : 'Resume'}
            </button>
          </div>
          <button type="button" className="preview-secondary" onClick={onBack}>All interviews</button>
          <button type="button" className="preview-secondary" onClick={() => window.print()}>Print</button>
          <button type="button" className="preview-secondary" onClick={beginSignOut}>Sign out</button>
        </div>
      </header>

      <div className="private-save-status" aria-live="polite">
        {saveError
          ? <p role="alert">{saveError}</p>
          : <p>{saveStatus}</p>}
        {saveError && dirty && !conflict && (
          <button type="button" className="preview-secondary" onClick={() => void save(interview)} disabled={saving}>
            Retry save
          </button>
        )}
        {timerError && <p role="alert">{timerError}</p>}
        {storageError && <p role="alert">{storageError}</p>}
        <p>
          Unsaved recovery drafts are stored unencrypted in this browser profile and can be read
          by anyone with access to this device. Closing the browser, losing connectivity, or
          session expiry does not delete the draft; it stays until saved or explicitly discarded.
        </p>
      </div>

      {recoveryDraft && !conflict && (
        <section className="private-recovery" aria-labelledby="private-recovery-heading">
          <h2 id="private-recovery-heading">Unsaved browser draft found</h2>
          <p>
            A draft for {recoveryDraft.candidateName} was saved {new Date(Number(recoveryDraft.updatedAt)).toLocaleString()}.
            Review or export it before choosing which version to keep.
          </p>
          <button type="button" className="preview-secondary" onClick={recoverDraft}>Recover draft</button>
          <button type="button" className="preview-secondary" onClick={() => downloadRecoveryDraft(recoveryDraft)}>
            Export recovery copy
          </button>
          <button type="button" className="preview-secondary" onClick={() => discardDraft(recoveryDraft.updatedAt)}>
            Discard draft and use server version
          </button>
        </section>
      )}

      {conflict && (
        <section className="private-recovery" role="alert" aria-labelledby="private-conflict-heading">
          <h2 id="private-conflict-heading">Resolve conflicting interview versions</h2>
          <p>
            Your draft is based on revision {conflict.draft.revision}; the server is at
            {' '}revision {conflict.server.revision}. Choose which version to keep for each
            changed value. Nothing will be saved until you confirm the resolution.
          </p>
          {conflictFields.length === 0
            ? <p>The saved values already match your draft. Confirm to save against the latest revision.</p>
            : conflictFields.map((field) => {
              const [, itemId, answerField] = field.key.split(':')
              const item = itemId ? items.find((candidate) => candidate.id === itemId) : undefined
              const label = item ? `${item.title} — ${answerField}` : field.label
              return (
                <fieldset className="private-conflict-field" key={field.key}>
                  <legend>{label}</legend>
                  <label>
                    <input
                      type="radio"
                      name={`conflict-${field.key}`}
                      checked={conflictChoices[field.key] === 'server'}
                      onChange={() => setConflictChoices((choices) => ({ ...choices, [field.key]: 'server' }))}
                      disabled={saving}
                    />
                    Saved: <output>{formatConflictValue(field.serverValue)}</output>
                  </label>
                  <label>
                    <input
                      type="radio"
                      name={`conflict-${field.key}`}
                      checked={conflictChoices[field.key] === 'draft'}
                      onChange={() => setConflictChoices((choices) => ({ ...choices, [field.key]: 'draft' }))}
                      disabled={saving}
                    />
                    Draft: <output>{formatConflictValue(field.draftValue)}</output>
                  </label>
                </fieldset>
              )
            })}
          <button
            type="button"
            className="preview-secondary"
            onClick={() => void saveConflictResolution()}
            disabled={saving || !conflictFields.every((field) => conflictChoices[field.key])}
          >
            Save selected resolution
          </button>
          <button type="button" className="preview-secondary" onClick={keepServerVersion} disabled={saving}>
            Use server version and discard draft
          </button>
        </section>
      )}

      {showSignOutChoices && (
        <section className="private-recovery" role="dialog" aria-modal="true" aria-labelledby="private-signout-heading">
          <h2 id="private-signout-heading">Unsaved interview work</h2>
          <p>Before signing out, save the draft, export a recovery copy, or explicitly discard it.</p>
          <button
            type="button"
            className="preview-secondary"
            onClick={() => void saveAndSignOut()}
            disabled={saving || Boolean(conflict)}
          >
            Save and sign out
          </button>
          <button type="button" className="preview-secondary" onClick={exportAndSignOut}>
            Export recovery copy and sign out
          </button>
          <button type="button" className="preview-secondary" onClick={discardAndSignOut} disabled={saving}>
            Discard draft and sign out
          </button>
          <button type="button" className="preview-secondary" onClick={() => setShowSignOutChoices(false)}>
            Continue interview
          </button>
        </section>
      )}

      <div className="private-interview-layout">
        <nav className="private-section-nav" aria-label="Interview questions">
          {sections.map((section) => (
            <section key={section.id}>
              <h2>{section.title}</h2>
              {section.items.map((item) => (
                <button
                  type="button"
                  key={item.id}
                  aria-current={activeItem.id === item.id ? 'step' : undefined}
                  onClick={() => update({ activeItemId: item.id })}
                  disabled={Boolean(conflict)}
                >
                  {item.title}
                  {answers[item.id]?.score && <span> · {answers[item.id].score}/5</span>}
                </button>
              ))}
            </section>
          ))}
        </nav>

        <article className="private-question">
          <p className="question-meta">{activeSection.title} · {activeItem.kind}</p>
          <h2>{activeItem.title}</h2>
          {activeItem.kind === 'decision' ? (
            <section className="private-recommendation">
              <h3>Calculated recommendation: {recommendation}</h3>
              <p>{scored.length ? `${weightedAverage.toFixed(1)} / 5 weighted score` : 'No scored evidence yet'}</p>
              {criticalSections.length > 0 && (
                <p>Critical gaps: {criticalSections.map((entry) => entry.section?.title).join(', ')}</p>
              )}
            </section>
          ) : (
            <>
              <p className="private-prompt">{activeItem.prompt}</p>
              {activeItem.code && <pre><code>{activeItem.code}</code></pre>}
              <h3>Probe deeper</h3>
              <ol>{activeItem.followUps.map((followUp) => <li key={followUp}>{followUp}</li>)}</ol>
              <fieldset className="private-scores">
                <legend>Evidence score</legend>
                {([1, 2, 3, 4, 5] as Score[]).map((score) => (
                  <button
                    type="button"
                    key={score}
                    aria-pressed={answers[activeItem.id]?.score === score}
                    onClick={() => updateAnswer(activeItem, { score })}
                    disabled={Boolean(conflict)}
                  >
                    {score} · {interview.template.scoreLabels[score]}
                  </button>
                ))}
                <button type="button" onClick={() => updateAnswer(activeItem, { score: null })} disabled={Boolean(conflict)}>Clear score</button>
              </fieldset>
            </>
          )}
          <label className="private-notes">
            Interview evidence and quotes
            <textarea
              value={answers[activeItem.id]?.notes ?? ''}
              onChange={(event) => updateAnswer(activeItem, { notes: event.target.value })}
              rows={8}
              disabled={Boolean(conflict)}
            />
          </label>
          <footer className="private-question-footer">
            <button type="button" className="preview-secondary" onClick={() => move(-1)} disabled={activeIndex === 0 || Boolean(conflict)}>Previous</button>
            <span>{activeIndex + 1} of {items.length}</span>
            <button type="button" className="preview-secondary" onClick={() => move(1)} disabled={activeIndex === items.length - 1 || Boolean(conflict)}>Next</button>
          </footer>
        </article>
      </div>
    </main>
  )
}

export default PrivateInterview
