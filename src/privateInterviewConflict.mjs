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
    const serverAnswer = server.answers[itemId]
    const draftAnswer = draft.answers[itemId]
    addField(
      fields,
      `answer:${itemId}:notes`,
      `${itemId} — notes`,
      serverAnswer?.notes ?? '',
      draftAnswer?.notes ?? '',
    )
    addField(
      fields,
      `answer:${itemId}:score`,
      `${itemId} — score`,
      serverAnswer?.score ?? null,
      draftAnswer?.score ?? null,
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
    const currentAnswer = answers[itemId] ?? { notes: '', score: null }
    answers[itemId] = { ...currentAnswer, [answerField]: value }
  }

  return resolved
}
