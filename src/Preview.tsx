import { useEffect, useState, type FormEvent } from 'react'
import './preview.css'

type PreviewUser = { name: string }
type InterviewSummary = {
  id: string
  candidateName: string
  interviewerName: string
  startedAt: string
  templateVersion: string
  revision: number
}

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
                    <a href={`/preview/interview/${interview.id}`}>
                      <strong>{interview.candidateName}</strong>
                      <span>
                        {interview.interviewerName ? ` · ${interview.interviewerName}` : ''}
                        {' · '}{new Date(interview.startedAt).toLocaleString()}
                        {' · '}Template {interview.templateVersion}
                      </span>
                    </a>
                  </li>
                ))}
              </ul>
            )}
          </section>
        </>
      )}
    </main>
  )
}

export default Preview
