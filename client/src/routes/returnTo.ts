const PLACEHOLDER_ORIGIN = 'https://pursuit.invalid'

/**
 * Reads the post-login destination from the query string.
 * Only same-origin paths are accepted; anything else would be an open redirect.
 */
export function readReturnTo(search: string): string | null {
  const value = new URLSearchParams(search).get('returnTo')
  if (!value || !value.startsWith('/')) return null

  try {
    // The URL parser applies the browser's own rules, so "//host" and "/\host" resolve to another origin here.
    const url = new URL(value, PLACEHOLDER_ORIGIN)
    if (url.origin !== PLACEHOLDER_ORIGIN) return null
    const path = url.pathname + url.search + url.hash
    return path.startsWith('//') ? null : path
  } catch {
    return null
  }
}
