export type CreateJobResponse = { jobId: string }

type ProblemDetails = { detail?: string; errors?: Record<string, string[]> }

export function createJob(url: string, maxDepth: number): Promise<CreateJobResponse> {
  return request('/api/jobs', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ url, maxDepth }),
  })
}

/** Returns the response's JSON, or throws an Error with a message that can be shown to the user. */
async function request<T>(path: string, options?: RequestInit): Promise<T> {
  let response: Response
  try {
    response = await fetch(path, options)
  } catch {
    throw new Error('Could not reach the server. Check your connection and try again.')
  }

  if (!response.ok) {
    throw new Error(await readErrorMessage(response))
  }

  return response.json()
}

async function readErrorMessage(response: Response): Promise<string> {
  const problem: ProblemDetails = await response.json().catch(() => ({}))
  const validationErrors = Object.values(problem.errors ?? {}).flat()
  return validationErrors[0] ?? problem.detail ?? 'Something went wrong. Please try again.'
}
