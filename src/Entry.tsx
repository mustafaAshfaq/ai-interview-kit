import { lazy, StrictMode, Suspense } from 'react'

const isPreview = window.location.pathname === '/preview'
  || window.location.pathname === '/preview/'
const App = lazy(() => import(isPreview ? './Preview.tsx' : './App.tsx'))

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
