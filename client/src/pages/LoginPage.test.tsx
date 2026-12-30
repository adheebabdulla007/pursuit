import { describe, it, expect, vi, beforeEach } from 'vitest'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Routes, Route } from 'react-router-dom'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { AuthProvider } from '../context/AuthContext'
import LoginPage from './LoginPage'

function renderLoginPage(path = '/login') {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <QueryClientProvider client={new QueryClient()}><AuthProvider>
        <Routes>
          <Route path="/login" element={<LoginPage />} />
          <Route path="/jobs" element={<div>Jobs Page Stub</div>} />
          <Route path="/jobs/:id" element={<div>Job Detail Stub</div>} />
        </Routes>
      </AuthProvider></QueryClientProvider>
    </MemoryRouter>
  )
}

function mockFetchSequence(handlers: Array<(url: string, init?: RequestInit) => Response | Promise<Response>>) {
  let call = 0
  vi.stubGlobal('fetch', vi.fn((url: string, init?: RequestInit) => {
    const handler = handlers[call]
    call += 1
    if (!handler) throw new Error(`Unexpected extra fetch call: ${url}`)
    return Promise.resolve(handler(url, init))
  }))
}

function jsonResponse(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  })
}

beforeEach(() => {
  vi.restoreAllMocks()
})

describe('LoginPage', () => {
  it('logs in successfully and navigates to the job seeker home', async () => {
  mockFetchSequence([
    // mount-time getMe() inside AuthProvider — not authenticated yet
    () => jsonResponse({ message: 'Not authenticated' }, 401),
    () => jsonResponse({ token: 'csrf-test' }),
    // mount-triggered refresh attempt from apiFetch — no valid session, fails
    () => jsonResponse({}, 401),
    () => jsonResponse({ token: 'csrf-test' }),
    // POST /api/auth/login — body unused by login(), only .ok is checked
    () => jsonResponse({}, 200),
    // post-login getMe() — returns the real user
    () => jsonResponse({ id: '1', email: 'user@test.com', role: 'JobSeeker', tenantId: null }, 200),
  ])

  renderLoginPage()
  const user = userEvent.setup()

  await user.type(await screen.findByLabelText('Email'), 'user@test.com')
  await user.type(screen.getByLabelText('Password'), 'password123')
  await user.click(screen.getByRole('button', { name: /log in/i }))

  expect(await screen.findByText('Jobs Page Stub')).toBeInTheDocument()
})

it('shows an error message and does not navigate on invalid credentials', async () => {
  mockFetchSequence([
    () => jsonResponse({ message: 'Not authenticated' }, 401),
    () => jsonResponse({ token: 'csrf-test' }),
    () => jsonResponse({}, 401),
    () => jsonResponse({ token: 'csrf-test' }),
    () => jsonResponse({ message: 'Invalid email or password' }, 401),
  ])

  renderLoginPage()
  const user = userEvent.setup()

  await user.type(await screen.findByLabelText('Email'), 'user@test.com')
  await user.type(screen.getByLabelText('Password'), 'wrongpass')
  await user.click(screen.getByRole('button', { name: /log in/i }))

  expect(await screen.findByText('Invalid email or password')).toBeInTheDocument()
  expect(screen.queryByText('Jobs Page Stub')).not.toBeInTheDocument()
})

it('returns to the job that sent the visitor to log in', async () => {
  mockFetchSequence([
    () => jsonResponse({ message: 'Not authenticated' }, 401),
    () => jsonResponse({ token: 'csrf-test' }),
    () => jsonResponse({}, 401),
    () => jsonResponse({ token: 'csrf-test' }),
    () => jsonResponse({}, 200),
    () => jsonResponse({ id: '1', email: 'user@test.com', role: 'JobSeeker', tenantId: null }, 200),
  ])

  renderLoginPage('/login?returnTo=%2Fjobs%2Fjob-1')
  const user = userEvent.setup()
  expect(screen.getByRole('link', { name: 'Register' })).toHaveAttribute('href', '/register?returnTo=%2Fjobs%2Fjob-1')

  await user.type(await screen.findByLabelText('Email'), 'user@test.com')
  await user.type(screen.getByLabelText('Password'), 'password123')
  await user.click(screen.getByRole('button', { name: /log in/i }))

  expect(await screen.findByText('Job Detail Stub')).toBeInTheDocument()
})
})
