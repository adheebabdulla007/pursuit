import { describe, expect, it } from 'vitest'
import { readReturnTo } from './returnTo'

const read = (value: string) => readReturnTo(`?returnTo=${encodeURIComponent(value)}`)

describe('readReturnTo', () => {
  it('accepts an in-app path with its query string', () => {
    expect(read('/jobs/job-1?keyword=c%23&page=2')).toBe('/jobs/job-1?keyword=c%23&page=2')
  })

  it.each([
    'https://evil.test', '//evil.test', '/\\evil.test', '/\t/evil.test', '/.//evil.test',
    'javascript:alert(1)', 'jobs', '',
  ])('rejects %j', (value) => {
    expect(read(value)).toBeNull()
  })

  it('returns null when the parameter is missing', () => {
    expect(readReturnTo('')).toBeNull()
  })
})
