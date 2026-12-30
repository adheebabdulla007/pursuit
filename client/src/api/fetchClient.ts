import { API_BASE_URL } from '../config/env'
import { csrfFetch } from './csrfFetch'

const REFRESH_LOCK = 'pursuit:auth-refresh'
const LAST_REFRESH_KEY = 'pursuit:last-auth-refresh'

let refreshPromise: Promise<boolean> | null = null

function readLastRefresh(): number {
  try {
    return Number(localStorage.getItem(LAST_REFRESH_KEY)) || 0
  } catch {
    return 0
  }
}

function recordRefresh() {
  try {
    localStorage.setItem(LAST_REFRESH_KEY, String(Date.now()))
  } catch {
    // Without storage, tabs still take turns but cannot skip a repeated refresh.
  }
}

/**
 * All tabs share one refresh cookie, and the API treats a second use of a rotated token as theft.
 * The lock makes tabs take turns; the timestamp tells a waiting tab that its 401 is already resolved.
 */
async function performRefresh(requestStartedAt: number): Promise<boolean> {
  async function refreshOnce() {
    if (readLastRefresh() >= requestStartedAt) return true

    const response = await csrfFetch(`${API_BASE_URL}/api/auth/refresh`, {
      method: 'POST',
      credentials: 'include',
    })
    if (response.ok) recordRefresh()
    return response.ok
  }

  // Web Locks exist only in secure contexts (HTTPS or localhost).
  return navigator.locks ? navigator.locks.request(REFRESH_LOCK, refreshOnce) : refreshOnce()
}

export async function apiFetch(
  input: string,
  init?: RequestInit,
  options?: { redirectOnFailure?: boolean }
): Promise<Response> {
  const redirectOnFailure = options?.redirectOnFailure ?? true
  const requestStartedAt = Date.now()
  const response = await csrfFetch(input, init)

  if (response.status !== 401) {
    return response
  }

  if (!refreshPromise) {
    refreshPromise = performRefresh(requestStartedAt).finally(() => {
      refreshPromise = null
    })
  }

  const refreshed = await refreshPromise

  if (!refreshed) {
    if (redirectOnFailure) window.location.href = '/login'
    return response
  }

  const retryResponse = await csrfFetch(input, init)

  if (retryResponse.status === 401 && redirectOnFailure) {
    window.location.href = '/login'
  }

  return retryResponse
}
