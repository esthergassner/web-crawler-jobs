import { useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { listJobs, type JobList } from '../api'
import { JobStatusLabel } from '../components/JobStatusLabel'
import { formatTime } from '../formatTime'

const PAGE_SIZE = 20

export function HistoryPage() {
  // Keeping the page number in the address makes the browser's back button and bookmarks work.
  const [searchParams] = useSearchParams()
  const page = Math.max(1, Math.trunc(Number(searchParams.get('page'))) || 1)
  const { jobs, error, isLoading, reload } = useJobs(page)

  return (
    <>
      <h1>History</h1>
      <button onClick={reload} disabled={isLoading}>
        {isLoading ? 'Loading…' : 'Refresh'}
      </button>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
      {jobs && <JobTable jobs={jobs} />}
    </>
  )
}

function useJobs(page: number) {
  const [jobs, setJobs] = useState<JobList>()
  const [error, setError] = useState<string>()
  const [isLoading, setIsLoading] = useState(true)
  const [attempt, setAttempt] = useState(1)

  useEffect(() => {
    let isClosed = false

    async function load() {
      setIsLoading(true)
      setError(undefined)
      try {
        const latest = await listJobs(page, PAGE_SIZE)
        if (!isClosed) setJobs(latest)
      } catch (error) {
        if (!isClosed) setError((error as Error).message)
      } finally {
        if (!isClosed) setIsLoading(false)
      }
    }

    load()
    return () => {
      isClosed = true
    }
  }, [page, attempt])

  return { jobs, error, isLoading, reload: () => setAttempt(attempt + 1) }
}

function JobTable({ jobs }: { jobs: JobList }) {
  if (jobs.totalCount === 0) {
    return (
      <p>
        No crawls yet. <Link to="/">Start the first one</Link>
      </p>
    )
  }

  return (
    <>
      <div className="table-container">
        <table>
          <thead>
            <tr>
              <th>Address</th>
              <th>Status</th>
              <th>Created</th>
              <th>Started</th>
              <th>Completed</th>
            </tr>
          </thead>
          <tbody>
            {jobs.items.map((job) => (
              <tr key={job.jobId}>
                <td>
                  <Link to={`/jobs/${job.jobId}`}>{job.url}</Link>
                </td>
                <td>
                  <JobStatusLabel status={job.status} />
                </td>
                <td>{formatTime(job.createdAt)}</td>
                <td>{formatTime(job.startedAt)}</td>
                <td>{formatTime(job.completedAt)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <PageLinks page={jobs.page} pageCount={Math.ceil(jobs.totalCount / jobs.pageSize)} />
    </>
  )
}

function PageLinks({ page, pageCount }: { page: number; pageCount: number }) {
  return (
    <p className="page-links">
      {page > 1 && <Link to={`?page=${Math.min(page - 1, pageCount)}`}>← Newer</Link>}
      <span>
        Page {page} of {pageCount}
      </span>
      {page < pageCount && <Link to={`?page=${page + 1}`}>Older →</Link>}
    </p>
  )
}
