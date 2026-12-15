import { build } from 'vite'
import { writeFile } from 'node:fs/promises'
import { runInNewContext } from 'node:vm'

const version = process.argv[2]
if (!/^v[1-9]\d*$/.test(version ?? '')) {
  throw new Error('Pass a new template version such as "v1" or "v2".')
}

const output = await build({
  configFile: false,
  logLevel: 'silent',
  build: {
    write: false,
    minify: false,
    lib: {
      entry: 'src/interviewData.ts',
      name: 'InterviewData',
      formats: ['iife'],
    },
  },
})

const code = output[0].output.find((file) => file.type === 'chunk')?.code
if (!code) throw new Error('Could not compile the interview catalog.')

const context = {}
runInNewContext(code, context)
const { interviewSections, scoreLabels } = context.InterviewData
if (!interviewSections || !scoreLabels) {
  throw new Error('The compiled interview catalog is missing required exports.')
}

const snapshot = {
  version,
  scoreLabels,
  sections: interviewSections,
}

await writeFile(
  `server/InterviewKit.Bff/catalog-${version}.json`,
  `${JSON.stringify(snapshot, null, 2)}\n`,
)
