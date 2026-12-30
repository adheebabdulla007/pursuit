import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

type Server = { validAccess: boolean; refreshToken: number; refreshCalls: number; replayed: boolean }

/** Mirrors the API contract: one refresh cookie shared by every tab, and replay is treated as theft. */
function stubServer(server: Server) {
  vi.stubGlobal('fetch', vi.fn(async (url: string) => {
    if (url.includes('/csrf')) return new Response(JSON.stringify({ token: 't' }), { status: 200 })
    if (url.includes('/refresh')) {
      server.refreshCalls += 1
      const presented = server.refreshToken
      await new Promise((resolve) => setTimeout(resolve, 20))
      if (presented !== server.refreshToken) {
        server.replayed = true
        return new Response('{}', { status: 401 })
      }
      server.refreshToken += 1
      server.validAccess = true
      return new Response('{}', { status: 200 })
    }
    return new Response('{}', { status: server.validAccess ? 200 : 401 })
  }))
}

/** A queue per lock name, shared across tabs like the browser's LockManager. */
function stubLocks() {
  let tail: Promise<unknown> = Promise.resolve()
  vi.stubGlobal('navigator', {
    locks: {
      request: (_name: string, callback: () => Promise<unknown>) => {
        const result = tail.then(callback)
        tail = result.catch(() => undefined)
        return result
      },
    },
  })
}

async function openTab() {
  vi.resetModules()
  return (await import('./fetchClient')).apiFetch
}

beforeEach(() => localStorage.clear())
afterEach(() => vi.unstubAllGlobals())

describe('apiFetch session refresh', () => {
  it('refreshes once when two tabs find the access token expired together', async () => {
    const server: Server = { validAccess: false, refreshToken: 1, refreshCalls: 0, replayed: false }
    stubServer(server)
    stubLocks()
    const firstTab = await openTab()
    const secondTab = await openTab()

    const responses = await Promise.all([firstTab('/api/a'), secondTab('/api/b')])

    expect(responses.map((response) => response.status)).toEqual([200, 200])
    expect(server).toMatchObject({ refreshCalls: 1, replayed: false })
  })

  it('refreshes again when the token expires after an earlier refresh', async () => {
    const server: Server = { validAccess: false, refreshToken: 1, refreshCalls: 0, replayed: false }
    stubServer(server)
    stubLocks()
    const tab = await openTab()
    await tab('/api/a')
    await new Promise((resolve) => setTimeout(resolve, 5))
    server.validAccess = false

    expect((await tab('/api/a')).status).toBe(200)
    expect(server.refreshCalls).toBe(2)
  })

  it('still refreshes when the browser has no Web Locks', async () => {
    const server: Server = { validAccess: false, refreshToken: 1, refreshCalls: 0, replayed: false }
    stubServer(server)
    const tab = await openTab()

    expect((await tab('/api/a')).status).toBe(200)
    expect(server.refreshCalls).toBe(1)
  })
})
