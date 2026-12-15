import { useEffect, useState } from 'react'
import { interviewSections } from './interviewData'
import './preview.css'

type PreviewUser = { name: string }

function Preview() {
  const [user, setUser] = useState<PreviewUser | null>(null)
  const [status, setStatus] = useState<
    'loading' | 'anonymous' | 'denied' | 'ready' | 'unavailable'
  >('loading')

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
    const returnUrl = encodeURIComponent(`${window.location.origin}/preview`)
    window.location.assign(`/bff/login?returnUrl=${returnUrl}`)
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
      form.action = `/bff/logout?returnUrl=${encodeURIComponent(`${window.location.origin}/preview`)}`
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
          <h2>Sign in to view the question catalog</h2>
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
          <section aria-label="Current question catalog" className="preview-catalog">
            <h2>Current question catalog</h2>
            {interviewSections.map((section) => (
              <details key={section.id}>
                <summary>{section.title} <span>{section.items.length} prompts</span></summary>
                <ol>
                  {section.items.map((item) => (
                    <li key={item.id}>
                      <h3>{item.title}</h3>
                      <p>{item.prompt}</p>
                    </li>
                  ))}
                </ol>
              </details>
            ))}
          </section>
          <p className="preview-notice">
            Preview only. Use synthetic data; this path does not save interview notes.
          </p>
        </>
      )}
    </main>
  )
}

export default Preview
