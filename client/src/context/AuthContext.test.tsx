import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, expect, it, vi } from 'vitest'
import { AuthProvider } from './AuthContext'
import { useAuth } from './useAuth'

const api = vi.hoisted(() => ({ getMe: vi.fn(), login: vi.fn(), logout: vi.fn(), register: vi.fn() }))
vi.mock('../api/auth', () => api)

const seeker = { email: 'first@test.com', role: 'JobSeeker', tenantId: null }

function Session() {
  const { user, login, logout } = useAuth()
  return (
    <>
      <p>{user?.email ?? 'anonymous'}</p>
      <button onClick={() => void logout()}>Log out</button>
      <button onClick={() => void login({ email: 'second@test.com', password: 'x' })}>Log in</button>
    </>
  )
}

beforeEach(() => {
  vi.clearAllMocks()
  api.getMe.mockResolvedValue(seeker)
  api.logout.mockResolvedValue(undefined)
  api.login.mockResolvedValue({ ...seeker, email: 'second@test.com' })
})

it.each([
  ['Log out', 'anonymous'],
  ['Log in', 'second@test.com'],
])('drops the previous account cache on %s', async (action, expected) => {
  const queryClient = new QueryClient()
  render(<QueryClientProvider client={queryClient}><AuthProvider><Session /></AuthProvider></QueryClientProvider>)
  await screen.findByText('first@test.com')
  queryClient.setQueryData(['my-applications', 1], { items: [{ id: 'private' }] })

  await userEvent.click(screen.getByRole('button', { name: action }))

  await screen.findByText(expected)
  expect(queryClient.getQueryData(['my-applications', 1])).toBeUndefined()
})
