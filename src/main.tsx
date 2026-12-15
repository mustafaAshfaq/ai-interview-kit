import { createRoot } from 'react-dom/client'
import './index.css'

import Entry from './Entry.tsx'

createRoot(document.getElementById('root')!).render(
  <Entry />,
)
