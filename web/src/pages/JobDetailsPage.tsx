import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { cancelJob, getJob, getTree, isFinished, NotFoundError, openJobEvents, type Job, type PageNode } from '../api'
import { JobStatusLabel } from '../components/JobStatusLabel'
import { PageTree } from '../components/PageTree'
import { formatTime } from '../formatTime'

const RETRY_MILLISECONDS = 2000

export function JobDetailsPage() {
  const { jobId } = useParams()

  // The key gives each job a fresh component, so one job's data never shows on another's page.
  return <JobDetails key={jobId} jobId={jobId!} />
}

function JobDetails({ jobId }: { jobId: string }) {
  const { job, error, notFound } = useJob(jobId)

  if (notFound) {
    return (
      <p>
        This crawl job doesn't exist. <Link to="/">Start a crawl</Link>
      </p>
    )
  }

  return (
    <>
      <h1>Crawl job</h1>
      {error && (
        <p className="error" role="alert">
          {error} Trying again…
        </p>
      )}
      {!job && !error && <p>Loading…</p>}
      {job && <JobSummary job={job} />}
      {job && !isFinished(job) && <Progress job={job} />}
      {job && isFinished(job) && <Results job={job} />}
    </>
  )
}

/**
 * Loads the job, then receives live updates until it has finished.
 * If the connection drops, it starts again after 2 seconds. Loading the job first tells us why:
 * EventSource itself doesn't say whether the job is unknown or the server can't be reached.
 */
function useJob(jobId: string) {
  const [job, setJob] = useState<Job>()
  const [error, setError] = useState<string>()
  const [notFound, setNotFound] = useState(false)

  useEffect(() => {
    let isClosed = false
    let timer: number
    let events: EventSource | undefined

    async function connect() {
      try {
        const latest = await getJob(jobId)
        if (isClosed) return
        setJob(latest)
        setError(undefined)
        if (!isFinished(latest)) listen()
      } catch (error) {
        if (isClosed) return
        if (error instanceof NotFoundError) {
          setNotFound(true)
        } else {
          setError((error as Error).message)
          retryLater()
        }
      }
    }

    function listen() {
      const source = openJobEvents(jobId)
      events = source
      source.onmessage = (event) => {
        const latest: Job = JSON.parse(event.data)
        setJob(latest)
        // Without this, the browser would reconnect after the server ends the stream.
        if (isFinished(latest)) source.close()
      }
      source.onerror = () => {
        // The browser's own reconnecting gives up on some errors, such as a 502 from nginx.
        source.close()
        setError('Lost the connection to the server.')
        retryLater()
      }
    }

    function retryLater() {
      timer = window.setTimeout(connect, RETRY_MILLISECONDS)
    }

    connect()
    return () => {
      isClosed = true
      window.clearTimeout(timer)
      events?.close()
    }
  }, [jobId])

  return { job, error, notFound }
}

function JobSummary({ job }: { job: Job }) {
  return (
    <dl>
      <dt>Status</dt>
      <dd>
        <JobStatusLabel status={job.status} />
      </dd>
      {job.failureReason && (
        <>
          <dt>Reason</dt>
          <dd>{job.failureReason}</dd>
        </>
      )}
      <dt>Address</dt>
      <dd>{job.url}</dd>
      <dt>Depth</dt>
      <dd>{job.maxDepth}</dd>
      <dt>Created</dt>
      <dd>{formatTime(job.createdAt)}</dd>
      <dt>Started</dt>
      <dd>{formatTime(job.startedAt)}</dd>
      <dt>Completed</dt>
      <dd>{formatTime(job.completedAt)}</dd>
      <dt>Job ID</dt>
      <dd>{job.jobId}</dd>
    </dl>
  )
}

function Progress({ job }: { job: Job }) {
  const visited = job.pagesCrawled + job.pagesFailed + job.pagesSkipped
  const message = job.status === 'Pending' ? 'Waiting for a worker…' : `Crawling… Pages visited so far: ${visited}`

  // The total isn't known until the crawl ends, so the bar only shows that work is going on.
  return (
    <div role="status">
      <progress aria-label="Crawl progress" />
      <p>{message}</p>
      <CancelButton jobId={job.jobId} />
    </div>
  )
}

function CancelButton({ jobId }: { jobId: string }) {
  const [isCanceling, setIsCanceling] = useState(false)
  const [error, setError] = useState<string>()

  async function cancel() {
    setIsCanceling(true)
    setError(undefined)
    try {
      // The next live update shows the new status and removes this button.
      await cancelJob(jobId)
    } catch (error) {
      setError((error as Error).message)
      setIsCanceling(false)
    }
  }

  return (
    <>
      <button onClick={cancel} disabled={isCanceling}>
        {isCanceling ? 'Canceling…' : 'Cancel'}
      </button>
      {error && (
        <p className="error" role="alert">
          {error}
        </p>
      )}
    </>
  )
}

function Results({ job }: { job: Job }) {
  const { root, error, isLoading, reload } = useTree(job.jobId)

  return (
    <section>
      <h2>Pages</h2>
      <p>
        {job.pagesCrawled} crawled, {job.pagesFailed} failed, {job.pagesSkipped} skipped (not HTML, or a redirect
        elsewhere).
      </p>
      {job.pageLimitReached && (
        <p className="notice">The crawl stopped at the page limit, so some pages were not visited.</p>
      )}
      {job.status !== 'Completed' && root && (
        <p className="notice">The crawl didn't finish. These are the pages found before it stopped.</p>
      )}
      {isLoading && <p>Loading pages…</p>}
      {error && (
        <p className="error" role="alert">
          {error} <button onClick={reload}>Try again</button>
        </p>
      )}
      {root && <PageTree root={root} />}
    </section>
  )
}

function useTree(jobId: string) {
  const [root, setRoot] = useState<PageNode | null>()
  const [error, setError] = useState<string>()
  const [attempt, setAttempt] = useState(1)

  useEffect(() => {
    let isClosed = false
    getTree(jobId)
      .then((tree) => !isClosed && setRoot(tree.root))
      .catch((error: Error) => !isClosed && setError(error.message))
    return () => {
      isClosed = true
    }
  }, [jobId, attempt])

  function reload() {
    setError(undefined)
    setAttempt(attempt + 1)
  }

  return { root, error, isLoading: root === undefined && !error, reload }
}
