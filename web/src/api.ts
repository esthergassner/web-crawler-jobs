export type JobStatus = 'Pending' | 'Running' | 'Completed' | 'Failed' | 'Canceled'

export type CreateJobResponse = { jobId: string }

export type Job = {
  jobId: string
  url: string
  maxDepth: number
  status: JobStatus
  createdAt: string
  startedAt: string | null
  completedAt: string | null
  failureReason: string | null
  pageLimitReached: boolean
  pagesCrawled: number
  pagesFailed: number
  pagesSkipped: number
}

export type JobListItem = Pick<Job, 'jobId' | 'url' | 'status' | 'createdAt' | 'startedAt' | 'completedAt'>

export type JobList = { items: JobListItem[]; page: number; pageSize: number; totalCount: number }

export type PageNode = {
  url: string
  depth: number
  status: 'Crawled' | 'Failed'
  statusReason: string | null
  internalLinkCount: number
  totalLinkCount: number
  domainLinkRatio: number
  children: PageNode[]
}

export type JobTree = { jobId: string; root: PageNode | null }

type ProblemDetails = { detail?: string; errors?: Record<string, string[]> }

export class NotFoundError extends Error {}

export function isFinished(job: Pick<Job, 'status'>) {
  return job.status !== 'Pending' && job.status !== 'Running'
}

export function getJob(jobId: string): Promise<Job> {
  return request(`/api/jobs/${encodeURIComponent(jobId)}`)
}

/** Opens a connection on which the server sends the job each time it changes. The caller must close it. */
export function openJobEvents(jobId: string): EventSource {
  return new EventSource(`/api/jobs/${encodeURIComponent(jobId)}/events`)
}

export function listJobs(page: number, pageSize: number): Promise<JobList> {
  return request(`/api/jobs?page=${page}&pageSize=${pageSize}`)
}

export function cancelJob(jobId: string): Promise<void> {
  return request(`/api/jobs/${encodeURIComponent(jobId)}/cancel`, { method: 'POST' })
}

export function getTree(jobId: string): Promise<JobTree> {
  return request(`/api/jobs/${encodeURIComponent(jobId)}/tree`)
}

export function createJob(url: string, maxDepth: number): Promise<CreateJobResponse> {
  return request('/api/jobs', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ url, maxDepth }),
  })
}

/** Returns the response's JSON, if it has any, or throws an Error with a message that can be shown to the user. */
async function request<T>(path: string, options?: RequestInit): Promise<T> {
  let response: Response
  try {
    response = await fetch(path, options)
  } catch {
    throw new Error('Could not reach the server.')
  }

  if (response.status === 404) {
    throw new NotFoundError('Not found.')
  }

  if (!response.ok) {
    throw new Error(await readErrorMessage(response))
  }

  const hasNoContent = response.status === 204
  return hasNoContent ? (undefined as T) : response.json()
}

async function readErrorMessage(response: Response): Promise<string> {
  const problem: ProblemDetails = await response.json().catch(() => ({}))
  const validationErrors = Object.values(problem.errors ?? {}).flat()
  return validationErrors[0] ?? problem.detail ?? 'Something went wrong on the server.'
}
