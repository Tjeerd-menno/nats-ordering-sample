const FALLBACK: Record<number, string> = {
  401: 'Your session has ended. Sign in again.',
  403: 'You do not have permission to do this.',
  404: 'This could not be found.',
  409: 'This changed in the meantime. Check the latest status and try again.',
}

/** A failed API call, described by its RFC 9457 problem details when the API sent them. */
export class ApiError extends Error {
  readonly status: number
  /** Validation messages by request field, from the `errors` dictionary. */
  readonly errors: Record<string, string[]>

  constructor(status: number, message?: string, errors: Record<string, string[]> = {}) {
    super(message || FALLBACK[status] || 'The service did not respond as expected. Try again in a moment.')
    this.name = 'ApiError'
    this.status = status
    this.errors = errors
  }

  static async from(response: Response): Promise<ApiError> {
    if (!response.headers.get('content-type')?.includes('json')) return new ApiError(response.status)
    const body: unknown = await response.json().catch(() => null)
    if (typeof body !== 'object' || body === null) return new ApiError(response.status)
    const { detail, title, errors } = body as { detail?: unknown; title?: unknown; errors?: unknown }
    const fields = toErrors(errors)
    const message = [detail, Object.values(fields).flat().join(' '), title].find(
      (text): text is string => typeof text === 'string' && text.length > 0,
    )
    return new ApiError(response.status, message, fields)
  }
}

function toErrors(value: unknown): Record<string, string[]> {
  if (typeof value !== 'object' || value === null) return {}
  return Object.fromEntries(
    Object.entries(value).map(([field, messages]) => [field, Array.isArray(messages) ? messages.map(String) : []]),
  )
}

export function errorMessage(error: unknown): string {
  if (error instanceof ApiError) return error.message
  return 'Could not reach the service. Check your connection and try again.'
}
