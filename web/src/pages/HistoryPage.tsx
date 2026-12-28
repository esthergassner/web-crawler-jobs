import { useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { isFinished, listJobs, type JobList } from '../api'
import { JobStatusLabel } from '../components/JobStatusLabel'
import { formatTime } from '../formatTime'

const PAGE_SIZE = 20
const REFRESH_MILLISECONDS = 2000

export function HistoryPage() {
  // Keeping the page number in the address makes the browser's back button and bookmarks work.
  const [searchParams] = useSearchParams()
  const page = Math.max(1, Math.trunc(Number(searchParams.get('page'))) || 1)
  const { jobs, error } = useJobs(page)

  return (
    <>
      <h1>History</h1>
      {error && (
        <p className="error" role="alert">
          {error} Trying again…
        </p>
      )}
      {!jobs && !error && <p>Loading…</p>}
      {jobs && <JobTable jobs={jobs} />}
    </>
  )
}

/** Loads one page of jobs, and loads it again every 2 seconds while any of them is unfinished. */
function useJobs(page: number) {
  const [jobs, setJobs] = useState<JobList>()
  const [error, setError] = useState<string>()

  useEffect(() => {
    let isClosed = false
    let timer: number

    async function refresh() {
      let shouldContinue = true
      try {
        const latest = await listJobs(page, PAGE_SIZE)
        if (isClosed) return
        setJobs(latest)
        setError(undefined)
        shouldContinue = !latest.items.every(isFinished)
      } catch (error) {
        if (isClosed) return
        setError((error as Error).message)
      }

      if (shouldContinue) {
        timer = window.setTimeout(refresh, REFRESH_MILLISECONDS)
      }
    }

    refresh()
    return () => {
      isClosed = true
      window.clearTimeout(timer)
    }
  }, [page])

  return { jobs, error }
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
              <th>Details</th>
            </tr>
          </thead>
          <tbody>
            {jobs.items.map((job) => (
              <tr key={job.jobId}>
                <td>{job.url}</td>
                <td>
                  <JobStatusLabel status={job.status} />
                </td>
                <td>{formatTime(job.createdAt)}</td>
                <td>{formatTime(job.startedAt)}</td>
                <td>{formatTime(job.completedAt)}</td>
                <td>
                  <Link to={`/jobs/${job.jobId}`} aria-label={`View the crawl of ${job.url}`}>
                    View
                  </Link>
                </td>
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
