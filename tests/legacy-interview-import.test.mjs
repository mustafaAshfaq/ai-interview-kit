import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import test from 'node:test'
import {
  calculateLegacyTimerPreview,
  createLegacyImportFingerprint,
  createLegacyImportId,
  parseLegacyInterview,
} from '../src/legacyInterviewImport.mjs'

const knownItemIds = new Set(['profile-ownership'])
const baseSession = {
  version: 1,
  candidateName: 'Candidate',
  interviewerName: 'Interviewer',
  startedAt: new Date(Date.now() - 60_000).toISOString(),
  activeItemId: 'profile-ownership',
  answers: { 'profile-ownership': { notes: 'Evidence', score: 4 } },
  remainingSeconds: 300,
  timerRunning: true,
  lastTickAt: 100_000,
}

test('malformed and unsupported records remain distinguishable errors', () => {
  assert.equal(parseLegacyInterview('{', knownItemIds).kind, 'invalid')
  assert.equal(
    parseLegacyInterview(JSON.stringify({ ...baseSession, version: 2 }), knownItemIds).kind,
    'unsupported',
  )
  const unstarted = parseLegacyInterview(JSON.stringify({
    ...baseSession,
    candidateName: '',
    startedAt: undefined,
  }), knownItemIds)
  assert.equal(unstarted.kind, 'valid')
})

test('unknown item IDs and invalid evidence scores block the complete import', () => {
  const unknown = { ...baseSession, answers: { lost: { notes: 'Do not drop' } } }
  assert.equal(parseLegacyInterview(JSON.stringify(unknown), knownItemIds).kind, 'invalid')
  const badScore = {
    ...baseSession,
    answers: { 'profile-ownership': { notes: 'Evidence', score: 6 } },
  }
  assert.equal(parseLegacyInterview(JSON.stringify(badScore), knownItemIds).kind, 'invalid')
})

test('reviewed identity mapping covers all v1 catalog evidence IDs', async () => {
  const catalog = JSON.parse(await readFile(
    new URL('../server/InterviewKit.Bff/catalog-v1.json', import.meta.url),
    'utf8',
  ))
  const itemIds = catalog.sections.flatMap((section) => section.items.map((item) => item.id))
  const source = {
    ...baseSession,
    answers: Object.fromEntries(itemIds.map((itemId) => [itemId, { notes: `Evidence for ${itemId}` }])),
  }
  const parsed = parseLegacyInterview(JSON.stringify(source), new Set(itemIds))
  assert.equal(parsed.kind, 'valid')
  if (parsed.kind === 'valid') assert.deepEqual(Object.keys(parsed.session.answers), itemIds)
})

test('running timer preview accounts for elapsed time and flags missing or future timestamps', () => {
  const parsed = parseLegacyInterview(JSON.stringify(baseSession), knownItemIds)
  assert.equal(parsed.kind, 'valid')
  if (parsed.kind !== 'valid') return

  assert.deepEqual(calculateLegacyTimerPreview(parsed.session, 103_000), {
    requiresCorrection: false,
    elapsedSeconds: 3,
    remainingSeconds: 297,
  })
  assert.equal(
    calculateLegacyTimerPreview({ ...parsed.session, lastTickAt: undefined }, 103_000)
      .requiresCorrection,
    true,
  )
  assert.equal(
    calculateLegacyTimerPreview({ ...parsed.session, lastTickAt: 104_000 }, 103_000)
      .requiresCorrection,
    true,
  )
})

test('import id stays stable as the same browser interview record is updated', async () => {
  const updatedSession = { ...baseSession, remainingSeconds: 240 }
  assert.match(await createLegacyImportId(baseSession.startedAt), /^[0-9a-f]{8}-[0-9a-f-]{27}$/)
  assert.equal(
    await createLegacyImportId(baseSession.startedAt),
    await createLegacyImportId(updatedSession.startedAt),
  )
  assert.notEqual(
    await createLegacyImportFingerprint(JSON.stringify(baseSession)),
    await createLegacyImportFingerprint(JSON.stringify(updatedSession)),
  )
  assert.notEqual(JSON.stringify(baseSession), JSON.stringify(updatedSession))
})
