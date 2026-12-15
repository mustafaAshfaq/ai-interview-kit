import { lazy, StrictMode, Suspense } from 'react'

const isPreview = window.location.pathname === '/preview'
  || window.location.pathname === '/preview/'
const privateInterviewMatch = window.location.pathname.match(
  /^\/preview\/interview\/([0-9a-f-]{36})$/i,
)

async function signOutFromInterview() {
  try {
    const response = await fetch('/bff/csrf', { credentials: 'same-origin', cache: 'no-store' })
    if (!response.ok) return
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
    window.alert('Sign-out is unavailable. Try again.')
  }
}

const App = lazy(() => {
  if (privateInterviewMatch) {
    const interviewId = privateInterviewMatch[1]
    return import('./PrivateInterview.tsx').then(({ default: PrivateInterview }) => ({
      default: () => (
        <PrivateInterview
          interviewId={interviewId}
          onBack={() => window.location.assign('/preview')}
          onSignOut={() => { void signOutFromInterview() }}
        />
      ),
    }))
  }

  return import(isPreview ? './Preview.tsx' : './App.tsx')
})

function Entry() {
  return (
    <StrictMode>
      <Suspense fallback={<main className="preview-shell">Loading interview kit…</main>}>
        <App />
      </Suspense>
    </StrictMode>
  )
}

export default Entry
