import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import test from 'node:test'
import {
  clearPrivateInterviewDraft,
  createPrivateInterviewRecoveryExport,
  privateInterviewDraftKey,
  readPrivateInterviewDraft,
  writePrivateInterviewDraft,
} from '../src/privateInterviewDraft.mjs'
import {
  buildInterviewConflictFields,
  resolveInterviewConflict,
} from '../src/privateInterviewConflict.mjs'
import { deletePrivateInterviewSafely } from '../src/privateInterviewDeletion.mjs'

const privateInterview = await readFile(new URL('../src/PrivateInterview.tsx', import.meta.url), 'utf8')
const preview = await readFile(new URL('../src/Preview.tsx', import.meta.url), 'utf8')

function createStorage() {
  const values = new Map()
  return {
    getItem: (key) => values.get(key) ?? null,
    setItem: (key, value) => values.set(key, value),
    removeItem: (key) => values.delete(key),
  }
}

const draft = {
  ownerKey: 'owner/one',
  interviewId: 'interview:one',
  revision: 3,
  updatedAt: '1797336000000',
  candidateName: 'Candidate',
  interviewerName: 'Interviewer',
  activeItemId: 'question-1',
  answers: { 'question-1': { notes: 'Unsaved evidence', score: 4 } },
}

test('drafts are isolated by owner and interview across accounts', () => {
  const storage = createStorage()
  writePrivateInterviewDraft(storage, draft)

  assert.notEqual(
    privateInterviewDraftKey(draft.ownerKey, draft.interviewId),
    privateInterviewDraftKey('owner/two', draft.interviewId),
  )
  assert.deepEqual(readPrivateInterviewDraft(storage, draft.ownerKey, draft.interviewId), {
    formatVersion: 1,
    ...draft,
  })
  assert.equal(readPrivateInterviewDraft(storage, 'owner/two', draft.interviewId), null)
  assert.equal(readPrivateInterviewDraft(storage, draft.ownerKey, 'interview:two'), null)
})

test('a saved draft is available after the editing session is recreated', () => {
  const browserStorage = createStorage()
  writePrivateInterviewDraft(browserStorage, draft)
  const restartedSession = {
    getItem: browserStorage.getItem,
    setItem: browserStorage.setItem,
    removeItem: browserStorage.removeItem,
  }

  assert.equal(
    readPrivateInterviewDraft(restartedSession, draft.ownerKey, draft.interviewId).answers['question-1'].notes,
    'Unsaved evidence',
  )
})

test('acknowledging a draft does not clear a newer recovery record', () => {
  const storage = createStorage()
  writePrivateInterviewDraft(storage, draft)
  writePrivateInterviewDraft(storage, { ...draft, updatedAt: '1797336000001' })

  assert.equal(
    clearPrivateInterviewDraft(storage, draft.ownerKey, draft.interviewId, draft.updatedAt),
    false,
  )
  assert.ok(readPrivateInterviewDraft(storage, draft.ownerKey, draft.interviewId))
})

test('malformed local evidence is reported instead of being restored', () => {
  const storage = createStorage()
  writePrivateInterviewDraft(storage, draft)
  storage.setItem(
    privateInterviewDraftKey(draft.ownerKey, draft.interviewId),
    JSON.stringify({
      formatVersion: 1,
      ...draft,
      answers: { 'question-1': { notes: 12, score: 9 } },
    }),
  )

  assert.throws(
    () => readPrivateInterviewDraft(storage, draft.ownerKey, draft.interviewId),
    /invalid and was not changed/,
  )
})

test('recovery export contains the user-triggered unsaved snapshot', () => {
  const exported = JSON.parse(createPrivateInterviewRecoveryExport(draft))

  assert.equal(exported.format, 'private-interview-recovery')
  assert.deepEqual(exported.draft, draft)
})

test('cancelling deletion leaves the server and current-browser recovery draft untouched', async () => {
  const browserStorage = createStorage()
  writePrivateInterviewDraft(browserStorage, draft)
  let serverDeleteCalls = 0

  const deleted = await deletePrivateInterviewSafely(
    browserStorage,
    draft.ownerKey,
    draft.interviewId,
    () => false,
    async () => { serverDeleteCalls++ },
  )

  assert.equal(deleted, false)
  assert.equal(serverDeleteCalls, 0)
  assert.ok(readPrivateInterviewDraft(browserStorage, draft.ownerKey, draft.interviewId))
})

test('failed server deletion preserves the current-browser recovery draft', async () => {
  const browserStorage = createStorage()
  writePrivateInterviewDraft(browserStorage, draft)

  await assert.rejects(
    deletePrivateInterviewSafely(
      browserStorage,
      draft.ownerKey,
      draft.interviewId,
      () => true,
      async () => { throw new Error('server unavailable') },
    ),
    /server unavailable/,
  )

  assert.ok(readPrivateInterviewDraft(browserStorage, draft.ownerKey, draft.interviewId))
})

test('successful deletion clears only the matching draft in the current browser', async () => {
  const browserStorage = createStorage()
  const otherBrowserStorage = createStorage()
  const otherOwnerDraft = { ...draft, ownerKey: 'owner/two' }
  writePrivateInterviewDraft(browserStorage, draft)
  writePrivateInterviewDraft(browserStorage, otherOwnerDraft)
  writePrivateInterviewDraft(otherBrowserStorage, draft)

  const deleted = await deletePrivateInterviewSafely(
    browserStorage,
    draft.ownerKey,
    draft.interviewId,
    () => true,
    async () => {},
  )

  assert.equal(deleted, true)
  assert.equal(readPrivateInterviewDraft(browserStorage, draft.ownerKey, draft.interviewId), null)
  assert.ok(readPrivateInterviewDraft(browserStorage, otherOwnerDraft.ownerKey, otherOwnerDraft.interviewId))
  assert.ok(readPrivateInterviewDraft(otherBrowserStorage, draft.ownerKey, draft.interviewId))
})

test('private interview gates draft recovery by authenticated owner and requires explicit conflict and sign-out choices', () => {
  assert.match(privateInterview, /fetch\('\/bff\/me'/)
  assert.match(privateInterview, /readPrivateInterviewDraft\(localStorage, identity\.ownerKey, interviewId\)/)
  assert.match(privateInterview, /persistDraft\(updated\)/)
  assert.match(privateInterview, /response\.status === 409/)
  assert.match(privateInterview, /Your recovery draft remains on this device/)
  assert.match(privateInterview, /if \(changeCounter\.current === savedCounter\)/)
  assert.match(privateInterview, /Save selected resolution/)
  assert.match(privateInterview, /buildInterviewConflictFields\(conflict\.server, conflict\.draft\)/)
  assert.match(privateInterview, /resolveInterviewConflict\(/)
  assert.match(privateInterview, /currentIdentity\.ownerKey !== ownerKey/)
  assert.match(privateInterview, /Your local recovery draft remains on this device/)
  assert.match(privateInterview, /latestResponse = await fetch\(`\/bff\/interviews\/\$\{interviewId\}`/)
  assert.match(privateInterview, /Use server version and discard draft/)
  assert.match(privateInterview, /Save and sign out/)
  assert.match(privateInterview, /Export recovery copy and sign out/)
  assert.match(privateInterview, /Discard draft and sign out/)
  assert.match(privateInterview, /stored unencrypted in this browser profile/)
  assert.match(privateInterview, /session expiry does not delete the draft/)
  assert.doesNotMatch(privateInterview, /localStorage\.removeItem/)
})

test('a stale draft cannot recreate a deleted interview, and the preview warns about off-device copies', () => {
  const serverLookup = privateInterview.indexOf('const response = await fetch(`/bff/interviews/${interviewId}`')
  const draftLookup = privateInterview.indexOf('readPrivateInterviewDraft(localStorage, identity.ownerKey, interviewId)')

  assert.ok(serverLookup >= 0 && draftLookup > serverLookup)
  assert.match(privateInterview, /response\.status === 404[\s\S]*This interview is unavailable/)
  assert.match(preview, /window\.confirm\(/)
  assert.match(preview, /Starting one will not change your browser interview/)
  assert.match(preview, /drafts on other devices and downloaded recovery exports cannot be removed/)
  assert.match(preview, /method: 'DELETE'/)
})

test('conflicts compare independently edited fields and resolve each selection against latest server data', () => {
  const server = {
    candidateName: 'Server candidate',
    interviewerName: 'Server interviewer',
    activeItemId: 'question-2',
    answers: {
      'question-1': { notes: 'Server notes', score: 2 },
    },
  }
  const local = {
    ...draft,
    candidateName: 'Local candidate',
    interviewerName: 'Local interviewer',
    activeItemId: 'question-1',
    answers: {
      'question-1': { notes: 'Local notes', score: 5 },
    },
  }
  const fields = buildInterviewConflictFields(server, local)

  assert.deepEqual(fields.map(({ key }) => key), [
    'candidateName',
    'interviewerName',
    'activeItemId',
    'answer:question-1:notes',
    'answer:question-1:score',
  ])
  const resolved = resolveInterviewConflict(server, local, {
    candidateName: 'draft',
    interviewerName: 'server',
    activeItemId: 'server',
    'answer:question-1:notes': 'draft',
    'answer:question-1:score': 'server',
  })

  assert.equal(resolved.candidateName, 'Local candidate')
  assert.equal(resolved.interviewerName, 'Server interviewer')
  assert.equal(resolved.activeItemId, 'question-2')
  assert.deepEqual(resolved.answers['question-1'], { notes: 'Local notes', score: 2 })
})

test('conflict resolution requires a choice for every changed field', () => {
  assert.throws(
    () => resolveInterviewConflict(
      { ...draft, candidateName: 'Server candidate' },
      draft,
      {},
    ),
    /explicit choice/,
  )
})
