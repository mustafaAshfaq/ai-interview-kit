import { useEffect, useState } from 'react'
import './App.css'
import {
  interviewSections,
  scoreLabels,
  type InterviewItem,
  type Score,
} from './interviewData'
import {
  calculateLegacyTimerPreview,
  downloadRecoveryExport,
  LEGACY_STORAGE_KEY,
  parseLegacyInterview,
} from './legacyInterviewImport.mjs'

const TOTAL_SECONDS = 60 * 60

interface AnswerState {
  notes: string
  score?: Score
}

interface SessionState {
  version: 1
  candidateName: string
  interviewerName: string
  startedAt?: string
  activeItemId: string
  answers: Record<string, AnswerState>
  remainingSeconds: number
  timerRunning: boolean
  lastTickAt?: number
}

const allItems = interviewSections.flatMap((section) => section.items)
const knownItemIds = new Set(allItems.map((item) => item.id))
const requiredItems = allItems.filter(
  (item) => !item.optional && item.kind !== 'decision',
)

function createInitialSession(): SessionState {
  return {
    version: 1,
    candidateName: '',
    interviewerName: '',
    activeItemId: allItems[0].id,
    answers: {},
    remainingSeconds: TOTAL_SECONDS,
    timerRunning: false,
  }
}

function formatTime(seconds: number) {
  const minutes = Math.floor(seconds / 60)
  const remainder = seconds % 60
  return `${String(minutes).padStart(2, '0')}:${String(remainder).padStart(2, '0')}`
}

function sectionScore(sectionId: string, answers: Record<string, AnswerState>) {
  const scored = interviewSections
    .find((section) => section.id === sectionId)
    ?.items.map((item) => answers[item.id]?.score)
    .filter((score): score is Score => score !== undefined)

  if (!scored?.length) return undefined
  return scored.reduce((sum, score) => sum + score, 0) / scored.length
}

function Icon({
  name,
}: {
  name: 'clock' | 'pause' | 'play' | 'print' | 'reset'
}) {
  const paths = {
    clock: <><circle cx="12" cy="12" r="8" /><path d="M12 7v5l3 2" /></>,
    pause: <><path d="M9 7v10M15 7v10" /></>,
    play: <path d="m9 7 8 5-8 5Z" />,
    print: <><path d="M7 9V5h10v4M7 17H5v-6h14v6h-2M7 14h10v5H7Z" /></>,
    reset: <><path d="M5 8V4m0 0h4M5 4l3 3a7 7 0 1 1-2 7" /></>,
  }

  return (
    <svg viewBox="0 0 24 24" aria-hidden="true" className="icon">
      {paths[name]}
    </svg>
  )
}

function ScorePicker({
  value,
  onChange,
}: {
  value?: Score
  onChange: (score: Score) => void
}) {
  return (
    <fieldset className="score-picker">
      <legend>Evidence score</legend>
      <div className="score-options">
        {([1, 2, 3, 4, 5] as Score[]).map((score) => (
          <button
            type="button"
            className={value === score ? 'score-button selected' : 'score-button'}
            onClick={() => onChange(score)}
            aria-pressed={value === score}
            key={score}
          >
            <span>{score}</span>
            <small>{scoreLabels[score]}</small>
          </button>
        ))}
      </div>
    </fieldset>
  )
}

function EvidenceGuide({ item }: { item: InterviewItem }) {
  return (
    <div className="evidence-grid">
      <details open>
        <summary>Strong evidence</summary>
        <ul>
          {item.strongSignals.map((signal) => <li key={signal}>{signal}</li>)}
        </ul>
      </details>
      <details>
        <summary>Warning signs</summary>
        <ul>
          {item.warningSigns.map((signal) => <li key={signal}>{signal}</li>)}
        </ul>
      </details>
    </div>
  )
}

function App() {
  const [restore] = useState(() => {
    let raw: string | null
    try {
      raw = localStorage.getItem(LEGACY_STORAGE_KEY)
    } catch {
      return {
        session: createInitialSession(),
        raw: null,
        error: 'Browser storage is unavailable. The saved interview was not changed.',
      }
    }

    if (raw === null) {
      return { session: createInitialSession(), raw, error: '' }
    }

    const parsed = parseLegacyInterview(raw, knownItemIds)
    if (parsed.kind !== 'valid') {
      return { session: createInitialSession(), raw, error: parsed.error }
    }

    const timer = calculateLegacyTimerPreview(parsed.session, Date.now())
    if (timer.requiresCorrection) {
      return {
        session: createInitialSession(),
        raw,
        error: 'The running interview timer has a missing, invalid, or future timestamp. Review a corrected remaining time in the authenticated import preview.',
      }
    }

    const session: SessionState = {
      ...parsed.session,
      remainingSeconds: timer.remainingSeconds ?? parsed.session.remainingSeconds,
      timerRunning: parsed.session.timerRunning && (timer.remainingSeconds ?? 0) > 0,
      lastTickAt: parsed.session.timerRunning ? Date.now() : undefined,
    }
    return { session, raw, error: '' }
  })
  const [session, setSession] = useState<SessionState>(restore.session)

  useEffect(() => {
    if (restore.error) return
    localStorage.setItem(LEGACY_STORAGE_KEY, JSON.stringify(session))
  }, [session, restore.error])

  useEffect(() => {
    if (!session.timerRunning) return

    const intervalId = window.setInterval(() => {
      setSession((current) => {
        if (!current.timerRunning) return current
        const now = Date.now()
        const elapsed = Math.max(
          1,
          Math.floor((now - (current.lastTickAt ?? now)) / 1000),
        )
        const remainingSeconds = Math.max(0, current.remainingSeconds - elapsed)
        return {
          ...current,
          remainingSeconds,
          timerRunning: remainingSeconds > 0,
          lastTickAt: now,
        }
      })
    }, 1000)

    return () => window.clearInterval(intervalId)
  }, [session.timerRunning])

  const activeIndex = allItems.findIndex((item) => item.id === session.activeItemId)
  const activeItem = allItems[Math.max(activeIndex, 0)]
  const activeSection = interviewSections.find(
    (section) => section.id === activeItem.sectionId,
  )!
  const answer = session.answers[activeItem.id] ?? { notes: '' }
  const scoredCount = requiredItems.filter(
    (item) => session.answers[item.id]?.score !== undefined,
  ).length
  const completion = Math.round((scoredCount / requiredItems.length) * 100)

  const weightedScores = allItems.flatMap((item) => {
    const score = session.answers[item.id]?.score
    return score ? [{ score, weight: item.weight }] : []
  })
  const weightedAverage = weightedScores.length
    ? weightedScores.reduce((sum, entry) => sum + entry.score * entry.weight, 0)
      / weightedScores.reduce((sum, entry) => sum + entry.weight, 0)
    : 0
  const criticalSections = [
    'fundamentals',
    'backend',
    'frontend',
    'ai',
    'coding',
    'design',
  ]
    .map((id) => ({
      id,
      score: sectionScore(id, session.answers),
      title: interviewSections.find((section) => section.id === id)?.title,
    }))
    .filter((entry) => entry.score !== undefined && entry.score < 3)

  const recommendation = (() => {
    if (completion < 70) return { label: 'Incomplete evidence', tone: 'neutral' }
    if (criticalSections.length) return { label: 'No hire', tone: 'negative' }
    if (weightedAverage >= 4.2) return { label: 'Strong hire', tone: 'positive' }
    if (weightedAverage >= 3.5) return { label: 'Hire', tone: 'positive' }
    if (weightedAverage >= 3) return { label: 'Mixed / debrief', tone: 'warning' }
    return { label: 'No hire', tone: 'negative' }
  })()

  if (restore.error) {
    return (
      <main className="setup-shell">
        <section className="setup-panel">
          <div className="setup-copy">
            <p className="eyebrow">Browser interview recovery</p>
            <h1>Your saved interview was not changed.</h1>
            <p role="alert">{restore.error}</p>
            {restore.raw !== null && (
              <button
                type="button"
                className="primary-button"
                onClick={() => downloadRecoveryExport(restore.raw!)}
              >
                Export recovery copy
              </button>
            )}
            <p>
              <a href="/preview">Open the authenticated preview to review or import this record.</a>
            </p>
          </div>
        </section>
      </main>
    )
  }

  function updateAnswer(patch: Partial<AnswerState>) {
    setSession((current) => {
      const currentAnswer = current.answers[activeItem.id] ?? { notes: '' }
      return {
        ...current,
        answers: {
          ...current.answers,
          [activeItem.id]: {
            ...currentAnswer,
            ...patch,
          },
        },
      }
    })
  }

  function startInterview() {
    if (!session.candidateName.trim()) return
    setSession((current) => ({
      ...current,
      candidateName: current.candidateName.trim(),
      interviewerName: current.interviewerName.trim(),
      startedAt: new Date().toISOString(),
      timerRunning: true,
      lastTickAt: Date.now(),
    }))
  }

  function toggleTimer() {
    setSession((current) => ({
      ...current,
      timerRunning: current.remainingSeconds > 0 && !current.timerRunning,
      lastTickAt: Date.now(),
    }))
  }

  function resetInterview() {
    if (!window.confirm('Reset this interview and permanently clear all notes and scores?')) {
      return
    }
    localStorage.removeItem(LEGACY_STORAGE_KEY)
    setSession(createInitialSession())
  }

  function moveItem(offset: number) {
    const nextIndex = Math.min(
      allItems.length - 1,
      Math.max(0, activeIndex + offset),
    )
    setSession((current) => ({
      ...current,
      activeItemId: allItems[nextIndex].id,
    }))
    window.scrollTo({ top: 0, behavior: 'smooth' })
  }

  if (!session.startedAt) {
    return (
      <main className="setup-shell">
        <section className="setup-panel">
          <div className="setup-copy">
            <p className="eyebrow">Senior engineering interview</p>
            <h1>Turn broad claims into clear evidence.</h1>
            <p className="setup-intro">
              A structured 60-minute assessment for senior .NET full-stack
              candidates with React, Angular, Azure, GCP, RAG, and agentic AI
              experience.
            </p>
            <div className="session-map" aria-label="Interview structure">
              {interviewSections.map((section) => (
                <div key={section.id}>
                  <span>{section.minutes}m</span>
                  <p>{section.title}</p>
                </div>
              ))}
            </div>
          </div>

          <form
            className="setup-form"
            onSubmit={(event) => {
              event.preventDefault()
              startInterview()
            }}
          >
            <p className="form-code">SESSION / 60:00</p>
            <label>
              Candidate name
              <input
                autoFocus
                value={session.candidateName}
                onChange={(event) => setSession((current) => ({
                  ...current,
                  candidateName: event.target.value,
                }))}
                placeholder="Enter candidate name"
                required
              />
            </label>
            <label>
              Interviewer
              <input
                value={session.interviewerName}
                onChange={(event) => setSession((current) => ({
                  ...current,
                  interviewerName: event.target.value,
                }))}
                placeholder="Optional"
              />
            </label>
            <button type="submit" className="primary-button">Start interview</button>
            <p className="privacy-note">
              Notes stay in this browser. No candidate data is sent anywhere.
            </p>
          </form>
        </section>
      </main>
    )
  }

  const isDecision = activeItem.kind === 'decision'

  return (
    <div className="app-shell">
      <header className="topbar">
        <div>
          <p className="eyebrow">Senior .NET full-stack</p>
          <h1>{session.candidateName}</h1>
        </div>
        <div className="session-controls">
          <div
            className={session.remainingSeconds <= 5 * 60 ? 'timer urgent' : 'timer'}
            aria-live="polite"
          >
            <Icon name="clock" />
            <span>{formatTime(session.remainingSeconds)}</span>
          </div>
          <button type="button" className="icon-button" onClick={toggleTimer}>
            <Icon name={session.timerRunning ? 'pause' : 'play'} />
            <span>{session.timerRunning ? 'Pause' : 'Resume'}</span>
          </button>
          <button type="button" className="icon-button" onClick={() => window.print()}>
            <Icon name="print" />
            <span>Print</span>
          </button>
          <button type="button" className="icon-button danger" onClick={resetInterview}>
            <Icon name="reset" />
            <span>Reset</span>
          </button>
        </div>
      </header>

      <div className="progress-track" aria-label={`${completion}% assessed`}>
        <span style={{ width: `${completion}%` }} />
      </div>

      <main className="interview-layout">
        <aside className="evidence-rail" aria-label="Interview sections">
          <div className="rail-heading">
            <span>{scoredCount}/{requiredItems.length}</span>
            <p>Evidence captured</p>
          </div>
          <nav>
            {interviewSections.map((section) => {
              const score = sectionScore(section.id, session.answers)
              const sectionScored = section.items.filter(
                (item) => session.answers[item.id]?.score !== undefined,
              ).length
              const sectionAssessable = section.items.filter(
                (item) => item.kind !== 'decision',
              ).length
              const isActive = section.id === activeSection.id

              return (
                <button
                  type="button"
                  className={isActive ? 'rail-section active' : 'rail-section'}
                  onClick={() => setSession((current) => ({
                    ...current,
                    activeItemId: section.items[0].id,
                  }))}
                  key={section.id}
                >
                  <span className="section-code">{section.code}</span>
                  <span className="section-label">
                    <strong>{section.title}</strong>
                    <small>
                      {sectionAssessable
                        ? `${sectionScored}/${sectionAssessable} scored`
                        : 'Final debrief'}
                    </small>
                  </span>
                  <span className="section-score">
                    {score ? score.toFixed(1) : '—'}
                  </span>
                </button>
              )
            })}
          </nav>
        </aside>

        <section className="workspace">
          <div className="workspace-heading">
            <div>
              <p className="question-meta">
                {activeSection.code} · {activeSection.title} · {activeSection.minutes} min
                {activeItem.optional ? ' · Optional alternative' : ''}
              </p>
              <h2>{activeItem.title}</h2>
            </div>
            <span className={`kind-badge ${activeItem.kind}`}>
              {activeItem.optional
                ? 'Optional exercise'
                : activeItem.kind === 'decision'
                  ? 'Decision'
                  : activeItem.kind}
            </span>
          </div>

          {isDecision ? (
            <section className="decision-panel">
              <div className={`recommendation ${recommendation.tone}`}>
                <p>Calculated recommendation</p>
                <strong>{recommendation.label}</strong>
                <span>
                  {weightedScores.length
                    ? `${weightedAverage.toFixed(1)} / 5 weighted score`
                    : 'No scored evidence yet'}
                </span>
              </div>

              <div className="score-summary">
                {interviewSections
                  .filter((section) => section.id !== 'decision')
                  .map((section) => {
                    const score = sectionScore(section.id, session.answers)
                    return (
                      <div key={section.id}>
                        <span>{section.code}</span>
                        <p>{section.title}</p>
                        <strong>{score ? score.toFixed(1) : '—'}</strong>
                      </div>
                    )
                  })}
              </div>

              {criticalSections.length > 0 && (
                <div className="critical-alert">
                  <strong>Critical gaps cannot be averaged away</strong>
                  <p>
                    {criticalSections.map((entry) => entry.title).join(', ')}
                    {' '}scored below the senior-level threshold.
                  </p>
                </div>
              )}

              <div className="decision-prompts">
                <h3>Debrief before deciding</h3>
                <ul>
                  {activeItem.followUps.map((followUp) => (
                    <li key={followUp}>{followUp}</li>
                  ))}
                </ul>
              </div>
            </section>
          ) : (
            <>
              <div className="prompt-card">
                <p className="prompt-label">Ask</p>
                <p className="prompt-text">{activeItem.prompt}</p>
                {activeItem.code && <pre><code>{activeItem.code}</code></pre>}
              </div>

              <div className="follow-ups">
                <h3>Probe deeper</h3>
                <ol>
                  {activeItem.followUps.map((followUp) => (
                    <li key={followUp}>{followUp}</li>
                  ))}
                </ol>
              </div>

              <EvidenceGuide item={activeItem} />

              <ScorePicker
                value={answer.score}
                onChange={(score) => updateAnswer({ score })}
              />
            </>
          )}

          <label className="notes-field">
            Interview evidence and quotes
            <textarea
              value={answer.notes}
              onChange={(event) => updateAnswer({ notes: event.target.value })}
              placeholder="Capture decisions, trade-offs, specific examples, and exact claims to verify..."
              rows={6}
            />
          </label>

          <footer className="workspace-footer">
            <button
              type="button"
              className="secondary-button"
              onClick={() => moveItem(-1)}
              disabled={activeIndex === 0}
            >
              Previous
            </button>
            <span>{activeIndex + 1} of {allItems.length}</span>
            <button
              type="button"
              className="primary-button"
              onClick={() => moveItem(1)}
              disabled={activeIndex === allItems.length - 1}
            >
              Next prompt
            </button>
          </footer>
        </section>
      </main>
    </div>
  )
}

export default App
