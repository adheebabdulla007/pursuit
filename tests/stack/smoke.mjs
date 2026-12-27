// Drives the Docker Compose stack from the host, the way a browser reaches it.
// Usage, from the repository root with the stack running: node tests/stack/smoke.mjs
import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { readFileSync } from 'node:fs'

const API = 'http://localhost:5000'
const CLIENT = 'http://localhost:5173'
const PASSWORD = 'StackSmoke123!'
const marker = `smoke-${Date.now()}`
const env = Object.fromEntries(readFileSync('.env', 'utf8').split(/\r?\n/)
  .filter((line) => line.includes('=') && !line.startsWith('#'))
  .map((line) => [line.slice(0, line.indexOf('=')), line.slice(line.indexOf('=') + 1)]))

class Browser {
  cookies = new Map()

  async request(method, path, { json, form, csrf = true, origin = CLIENT } = {}) {
    const headers = { origin }
    if (method !== 'GET' && csrf) headers['x-csrf-token'] = (await (await this.request('GET', '/api/auth/csrf')).json()).token
    if (json) headers['content-type'] = 'application/json'
    const sent = [...this.cookies.values()].filter((cookie) => path.startsWith(cookie.path))
    if (sent.length) headers.cookie = sent.map((cookie) => `${cookie.name}=${cookie.value}`).join('; ')
    const response = await fetch(API + path, { method, headers, body: json ? JSON.stringify(json) : form, redirect: 'manual' })
    for (const header of response.headers.getSetCookie()) {
      const [pair, ...attributes] = header.split('; ')
      const name = pair.slice(0, pair.indexOf('='))
      const value = pair.slice(pair.indexOf('=') + 1)
      const cookiePath = attributes.find((item) => /^path=/i.test(item))?.slice(5) ?? '/'
      if (value) this.cookies.set(name, { name, value, path: cookiePath })
      else this.cookies.delete(name)
    }
    return response
  }

  async expect(status, method, path, options) {
    const response = await this.request(method, path, options)
    const text = await response.text()
    assert.equal(response.status, status, `${method} ${path} -> ${response.status}: ${text.slice(0, 300)}`)
    return text ? JSON.parse(text) : null
  }

  static async register(role, name) {
    const browser = new Browser()
    browser.email = `${name}-${marker}@example.com`
    await browser.expect(200, 'POST', '/api/auth/register', { json: {
      firstName: name, lastName: 'Smoke', email: browser.email, password: PASSWORD, role,
      tenantName: role === 'Employer' ? `${name} ${marker}` : undefined,
    } })
    return browser
  }

  login(email, password, status = 200) {
    return this.expect(status, 'POST', '/api/auth/login', { json: { email, password } })
  }

  apply(jobId, status, bytes = pdf, type = 'application/pdf', name = 'resume.pdf') {
    const form = new FormData()
    form.set('jobId', jobId)
    form.set('resume', new Blob([bytes], { type }), name)
    return this.expect(status, 'POST', '/api/applications', { form })
  }
}

const pdf = Buffer.from(`%PDF-1.4\n${marker}`)
const newJob = (title, extra) => ({
  title, description: 'Stack smoke test role.', location: 'Dubai',
  salaryMin: 0, salaryMax: 2000, jobType: 'FullTime', ...extra,
})
const compose = (...args) => execFileSync('docker', ['compose', ...args], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] })
const visitor = new Browser()
const search = async (text) => (await visitor.expect(200, 'GET', `/api/jobs?keyword=${encodeURIComponent(text)}`)).totalCount

async function eventually(description, check, seconds = 60) {
  for (let attempt = 0; attempt < seconds; attempt += 1) {
    if (await check().catch(() => false)) return
    await new Promise((resolve) => setTimeout(resolve, 1000))
  }
  assert.fail(`Timed out waiting for: ${description}`)
}
async function queuedMessages() {
  const output = compose('exec', '-T', 'rabbitmq', 'rabbitmqctl', '-q', 'list_queues', 'name', 'messages')
  return Number(/application\.submitted\s+(\d+)/.exec(output)?.[1] ?? 0)
}
async function step(name, run) {
  await run()
  console.log(`ok - ${name}`)
}

let employer, seeker, rival, admin, job, applicationId

await step('client and API answer', async () => {
  assert.equal((await fetch(`${CLIENT}/jobs/deep-link`)).status, 200)
  assert.equal((await fetch(`${API}/health`)).status, 200)
})

await step('unauthenticated and forged requests are refused', async () => {
  await visitor.expect(401, 'GET', '/api/auth/me').catch((error) => { if (!(error instanceof SyntaxError)) throw error })
  const login = { json: { email: 'a@example.com', password: 'x' } }
  await visitor.expect(400, 'POST', '/api/auth/login', { ...login, csrf: false })
  await visitor.expect(403, 'POST', '/api/auth/login', { ...login, origin: 'https://evil.example' })
})

await step('employer posts a job and visitors find it', async () => {
  employer = await Browser.register('Employer', 'employer')
  rival = await Browser.register('Employer', 'rival')
  seeker = await Browser.register('JobSeeker', 'seeker')
  assert.equal(await search(marker), 0)
  job = await employer.expect(201, 'POST', '/api/jobs', { json: newJob(`Engineer ${marker}`) })
  assert.equal(await search(marker), 1, 'the cached empty result must not be served')
})

await step('resume uploads are checked, stored once, and downloadable from the host', async () => {
  await seeker.apply(job.id, 400, Buffer.from('MZ executable'))
  await seeker.apply(job.id, 400, Buffer.from('PK'), 'application/vnd.openxmlformats-officedocument.wordprocessingml.document', 'cv.docx')
  await seeker.apply(job.id, 400, Buffer.concat([pdf, Buffer.alloc(5 * 1024 * 1024)]))
  await seeker.apply(job.id, 400, Buffer.concat([pdf, Buffer.alloc(8 * 1024 * 1024)]))
  applicationId = (await seeker.apply(job.id, 201)).id
  await seeker.apply(job.id, 400)

  const { downloadUrl } = await employer.expect(200, 'GET', `/api/applications/${applicationId}/resume`)
  const download = await fetch(downloadUrl)
  assert.equal(download.status, 200)
  assert.match(download.headers.get('content-disposition'), /^attachment/)
  assert.deepEqual(Buffer.from(await download.arrayBuffer()), pdf)
  assert.equal((await fetch(downloadUrl.split('?')[0])).ok, false, 'an unsigned link must not work')
})

await step('another company cannot read or change anything', async () => {
  await rival.expect(404, 'GET', `/api/applications/${applicationId}`)
  await rival.expect(404, 'GET', `/api/applications/${applicationId}/resume`)
  await rival.expect(404, 'PATCH', `/api/applications/${applicationId}/status`, { json: { status: 'Hired' } })
  await rival.expect(403, 'PUT', `/api/jobs/${job.id}`, { json: newJob('Taken over', { isActive: true, version: job.version }) })
  await rival.expect(403, 'DELETE', `/api/jobs/${job.id}`)
  assert.equal((await rival.expect(200, 'GET', `/api/applications/job/${job.id}`)).totalCount, 0)
})

await step('conflicting edits are refused', async () => {
  await employer.expect(200, 'PUT', `/api/jobs/${job.id}`, { json: newJob(`Renamed ${marker}`, { isActive: true, version: job.version }) })
  await employer.expect(409, 'PUT', `/api/jobs/${job.id}`, { json: newJob('Stale', { isActive: true, version: job.version }) })
  await employer.expect(400, 'PUT', `/api/jobs/${job.id}`, { json: newJob('No flag', { version: job.version }) })
})

await step('deactivating an employer hides their jobs and ends their session', async () => {
  admin = new Browser()
  await admin.login(env.ADMIN_EMAIL, env.ADMIN_PASSWORD)
  const { totalCount } = await admin.expect(200, 'GET', '/api/admin/users?page=1&pageSize=1')
  let account
  for (let page = 1; !account && page <= Math.ceil(totalCount / 50); page += 1)
    account = (await admin.expect(200, 'GET', `/api/admin/users?page=${page}&pageSize=50`)).items.find((user) => user.email === employer.email)
  await admin.expect(204, 'PATCH', `/api/admin/users/${account.id}/status`, { json: { isActive: false } })
  assert.equal(await search(marker), 0)
  assert.equal((await employer.request('GET', '/api/jobs/mine')).status, 401)
  await admin.expect(204, 'PATCH', `/api/admin/users/${account.id}/status`, { json: { isActive: true } })
  assert.equal(await search(marker), 1)
  await employer.login(employer.email, PASSWORD)
})

await step('a replayed refresh token ends the session', async () => {
  const session = new Browser()
  await session.login(seeker.email, PASSWORD)
  const old = session.cookies.get('pursuit_refresh_token')
  assert.equal((await session.request('POST', '/api/auth/refresh')).status, 200)
  const current = session.cookies.get('pursuit_refresh_token')
  session.cookies.set(old.name, old)
  assert.equal((await session.request('POST', '/api/auth/refresh')).status, 401)
  session.cookies.set(current.name, current)
  assert.equal((await session.request('POST', '/api/auth/refresh')).status, 401)
  await seeker.login(seeker.email, PASSWORD)
})

await step('applications survive a RabbitMQ outage and are published afterwards', async () => {
  await eventually('the first event to be queued', async () => (await queuedMessages()) > 0)
  const second = await employer.expect(201, 'POST', '/api/jobs', { json: newJob(`Second ${marker}`) })
  const before = await queuedMessages()
  compose('stop', 'rabbitmq')
  try {
    await seeker.apply(second.id, 201)
  } finally {
    compose('start', 'rabbitmq')
  }
  await eventually('the delayed event to be queued', async () => (await queuedMessages()) > before, 120)
})

await step('search works without Redis, and login fails closed until it returns', async () => {
  compose('stop', 'redis')
  try {
    assert.equal(await search(marker), 2)
    await new Browser().login(seeker.email, PASSWORD, 503)
  } finally {
    compose('start', 'redis')
  }
  await eventually('login to recover', async () => { await new Browser().login(seeker.email, PASSWORD); return true })
  const third = await employer.expect(201, 'POST', '/api/jobs', { json: newJob(`Third ${marker}`) })
  assert.ok(third.id)
  assert.equal(await search(marker), 3)
})

console.log('Stack smoke test passed.')
