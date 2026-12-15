function answerValue(answers, itemId, field) {
  const answer = answers[itemId]
  return field === 'notes' ? answer?.notes ?? '' : answer?.score ?? null
}

function addField(fields, key, label, serverValue, draftValue) {
  if (serverValue !== draftValue) {
    fields.push({ key, label, serverValue, draftValue })
  }
}

export function buildInterviewConflictFields(server, draft) {
  const fields = []
  addField(fields, 'candidateName', 'Candidate name', server.candidateName, draft.candidateName)
  addField(fields, 'interviewerName', 'Interviewer', server.interviewerName, draft.interviewerName)
  addField(fields, 'activeItemId', 'Active question', server.activeItemId, draft.activeItemId)

  const itemIds = new Set([...Object.keys(server.answers), ...Object.keys(draft.answers)])
  for (const itemId of [...itemIds].sort()) {
    addField(
      fields,
      `answer:${itemId}:notes`,
      `${itemId} — notes`,
      answerValue(server.answers, itemId, 'notes'),
      answerValue(draft.answers, itemId, 'notes'),
    )
    addField(
      fields,
      `answer:${itemId}:score`,
      `${itemId} — score`,
      answerValue(server.answers, itemId, 'score'),
      answerValue(draft.answers, itemId, 'score'),
    )
  }

  return fields
}

export function resolveInterviewConflict(server, draft, choices) {
  const answers = { ...server.answers }
  const resolved = {
    ...draft,
    revision: server.revision,
    candidateName: server.candidateName,
    interviewerName: server.interviewerName,
    activeItemId: server.activeItemId,
    answers,
  }

  for (const field of buildInterviewConflictFields(server, draft)) {
    const choice = choices[field.key]
    if (choice !== 'server' && choice !== 'draft') {
      throw new Error(`An explicit choice is required for ${field.label}.`)
    }

    const value = choice === 'server' ? field.serverValue : field.draftValue
    if (field.key === 'candidateName' || field.key === 'interviewerName' || field.key === 'activeItemId') {
      resolved[field.key] = value
      continue
    }

    const [, itemId, answerField] = field.key.split(':')
    const current = answers[itemId] ?? { notes: '', score: null }
    answers[itemId] = { ...current, [answerField]: value }
  }

  return resolved
}
