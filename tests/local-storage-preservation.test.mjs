import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import test from 'node:test'

const app = await readFile(new URL('../src/App.tsx', import.meta.url), 'utf8')
const preview = await readFile(new URL('../src/Preview.tsx', import.meta.url), 'utf8')
const entry = await readFile(new URL('../src/Entry.tsx', import.meta.url), 'utf8')

test('authenticated preview leaves existing browser interview storage untouched', () => {
  assert.match(app, /senior-dotnet-interview-kit:v1/)
  assert.match(app, /localStorage\.setItem\(STORAGE_KEY/)
  assert.match(app, /localStorage\.removeItem\(STORAGE_KEY\)/)
  assert.doesNotMatch(preview, /localStorage/)
  assert.match(entry, /window\.location\.pathname === '\/preview'/)
  assert.match(entry, /import\('\.\/PrivateInterview\.tsx'\)/)
  assert.match(
    entry,
    /return import\(isPreview \? '\.\/Preview\.tsx' : '\.\/App\.tsx'\)/,
  )
  assert.doesNotMatch(entry, /^import\s+.*['"]\.\/App\.tsx['"]/m)
})
