import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import test from 'node:test'

const app = await readFile(new URL('../src/App.tsx', import.meta.url), 'utf8')
const preview = await readFile(new URL('../src/Preview.tsx', import.meta.url), 'utf8')
const entry = await readFile(new URL('../src/Entry.tsx', import.meta.url), 'utf8')
const importer = await readFile(new URL('../src/legacyInterviewImport.mjs', import.meta.url), 'utf8')

test('import preview preserves the original record unless deletion is explicitly confirmed', () => {
  assert.match(app, /localStorage\.setItem\(LEGACY_STORAGE_KEY/)
  assert.match(app, /if \(restore\.error\) return/)
  assert.match(app, /downloadRecoveryExport/)
  assert.match(preview, /localStorage\.getItem\(LEGACY_STORAGE_KEY\)/)
  assert.match(preview, /if \(localStorage\.getItem\(LEGACY_STORAGE_KEY\) !== legacyRaw\)/)
  assert.match(preview, /Review all captured evidence/)
  assert.match(preview, /localStorage\.removeItem\(LEGACY_STORAGE_KEY\)/)
  assert.match(preview, /window\.confirm\('Delete the original browser copy\? This cannot be undone\.'/)
  assert.match(preview, /The original browser copy is still preserved\./)
  assert.match(preview, /An earlier request already imported this browser interview/)
  assert.match(importer, /value\.version !== 1/)
  assert.match(importer, /unknown item or invalid score/)
  assert.doesNotMatch(importer, /localStorage\.removeItem/)
  assert.match(entry, /window\.location\.pathname === '\/preview'/)
  assert.match(entry, /import\('\.\/PrivateInterview\.tsx'\)/)
  assert.match(
    entry,
    /return import\(isPreview \? '\.\/Preview\.tsx' : '\.\/App\.tsx'\)/,
  )
  assert.doesNotMatch(entry, /^import\s+.*['"]\.\/App\.tsx['"]/m)
})
